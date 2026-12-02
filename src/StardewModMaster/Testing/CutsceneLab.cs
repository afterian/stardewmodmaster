using System;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewModMaster.Core.Story;
using StardewValley;
using StardewValley.Menus;

namespace StardewModMaster.Testing;

/// <summary>
/// The cutscene lab (test API v4's layer 3): <c>mm_cutscene &lt;file&gt; [from] [speed]</c> plays an event script from a
/// text file in the open game and plays it again every time the file is saved; <c>mm_cutscene record &lt;file&gt;</c>
/// writes a flipbook; <c>mm_cutscene stop</c> ends it. Also <c>mm_export_map &lt;location&gt;</c>. A lab play is never
/// saved as seen.
/// </summary>
internal sealed class CutsceneLab
{
    private readonly IModHelper helper;
    private readonly IMonitor monitor;
    private readonly Func<bool> playTestRunning;
    private Screenshots? shots;

    private string? file;
    private CutsceneScript? script;
    private int from;
    private int speed = 1;
    private bool record;
    private FileSystemWatcher? watcher;
    private DateTime changedAt = DateTime.MaxValue;
    private Event? playing;
    private string playingId = "";
    private int count;
    private bool restartPending;
    private bool ownsWatch;
    private AnswerQueue answers = AnswerQueue.Parse("");
    private int errorsShown;

    public CutsceneLab(IModHelper helper, IMonitor monitor, Func<bool> playTestRunning)
    {
        this.helper = helper;
        this.monitor = monitor;
        this.playTestRunning = playTestRunning;
    }

    /// <summary>Set by the cutscene-lab scenario, so the lab can be tried from inside a play-test.</summary>
    public static bool AllowDuringPlayTest { get; set; }

    /// <summary>The running lab (for the scenario's checks).</summary>
    public static CutsceneLab? Instance { get; private set; }

    /// <summary>How many times the file has been played since mm_cutscene started.</summary>
    public int Plays { get; private set; }

    public bool Open => file != null;

    public string LastFlipbook { get; private set; } = "";

    public string Folder => Path.Combine(helper.DirectoryPath, "exports", "cutscenes");

    public void Register()
    {
        Instance = this;
        helper.ConsoleCommands.Add("mm_cutscene",
            "Plays an event script from a text file in the open game, and plays it again each time you save the file.\n"
            + "Usage: mm_cutscene <file> [from] [speed]   (from: start at command number 'from'; speed: 1, 2 or 4)\n"
            + "       mm_cutscene record <file>   (play once and write a flipbook into exports/cutscenes/)\n"
            + "       mm_cutscene stop\n"
            + "The file holds one command per line, or the usual slash-separated line. '# location: BusStop' warps there first; '# answers: 2,~fur' answers questions. Never saved as seen.",
            OnCommand);
        helper.ConsoleCommands.Add("mm_export_map",
            "Exports a location's walkable grid, warps and doors (JSON) and its map picture (PNG) into Mod Master's exports/maps/ folder, for cutscene previews. The picture is game art: it stays on this PC.\n"
            + "Usage: mm_export_map <location name>   (e.g. mm_export_map BusStop; no name: where you are)",
            OnExportMap);
        helper.Events.GameLoop.UpdateTicked += OnUpdateTicked;
        helper.Events.GameLoop.ReturnedToTitle += (_, _) => Stop("returned to the title screen", quiet: true);
    }

    private void Say(string message, bool error = false)
    {
        monitor.Log("Cutscene lab: " + message, error ? LogLevel.Error : LogLevel.Info);
        if (Context.IsWorldReady)
            Game1.addHUDMessage(new HUDMessage(message.Length > 120 ? message[..120] + "..." : message, error ? HUDMessage.error_type : HUDMessage.newQuest_type));
    }

    private void OnCommand(string command, string[] args)
    {
        if (args.Length == 0)
        {
            monitor.Log("Usage: mm_cutscene <file> [from] [speed] | mm_cutscene record <file> | mm_cutscene stop", LogLevel.Info);
            return;
        }
        if (args[0] == "stop")
        {
            Stop("stopped", quiet: false);
            return;
        }
        bool rec = args[0] == "record";
        var rest = rec ? args.Skip(1).ToArray() : args;
        if (rest.Length == 0)
        {
            monitor.Log("mm_cutscene record <file>: name the script file.", LogLevel.Warn);
            return;
        }
        int fromArg = rest.Length > 1 && int.TryParse(rest[1], out int f) ? Math.Max(0, f) : 0;
        int speedArg = rest.Length > 2 && int.TryParse(rest[2], out int s) ? s : 1;
        if (speedArg is not (1 or 2 or 4))
        {
            monitor.Log($"speed {rest[2]}: use 1, 2 or 4.", LogLevel.Warn);
            return;
        }
        Start(rest[0], fromArg, speedArg, rec);
    }

    /// <summary>Starts the lab on a file. Returns why it couldn't, or null.</summary>
    public string? Start(string path, int fromCommand = 0, int playSpeed = 1, bool recordIt = false)
    {
        string? refused = !Context.IsWorldReady ? "load a save first"
            : playTestRunning() && !AllowDuringPlayTest ? "a play-test is running"
            : Game1.isFestival() ? "a festival is on"
            : Game1.eventUp && Game1.CurrentEvent != playing ? "another event is playing"
            : null;
        string full = Resolve(helper, path);
        if (refused == null && !File.Exists(full))
            refused = $"no file at {full}";
        if (refused != null)
        {
            Say($"can't start: {refused}.", error: true);
            return refused;
        }
        Stop("", quiet: true);
        file = full;
        from = fromCommand;
        speed = playSpeed;
        record = recordIt;
        Plays = 0;
        if (EventWatch.Watch == null)
        {
            EventWatch.Watch = new StoryWatch();
            ownsWatch = true;
        }
        shots ??= new Screenshots(helper, monitor);
        if (!record)
        {
            watcher = new FileSystemWatcher(Path.GetDirectoryName(full)!, Path.GetFileName(full)) { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName };
            watcher.Changed += (_, _) => changedAt = DateTime.UtcNow;
            watcher.Created += (_, _) => changedAt = DateTime.UtcNow;
            watcher.Renamed += (_, _) => changedAt = DateTime.UtcNow;
            watcher.EnableRaisingEvents = true;
        }
        Say(record ? $"recording {Path.GetFileName(full)}" : $"playing {Path.GetFileName(full)}{(from > 0 ? $" from command {from}" : "")}{(speed > 1 ? $" at {speed}x" : "")}; save the file to play it again, 'mm_cutscene stop' to end");
        return PlayFile() ? null : "the script can't be played";
    }

    /// <summary>A script path: full, or relative to the Mods folder (StardewAlchemy/cutscenes/intro.txt), Mod Master's folder or the game folder.</summary>
    public static string Resolve(IModHelper helper, string path)
    {
        if (Path.IsPathRooted(path))
            return Path.GetFullPath(path);
        string mods = Path.GetDirectoryName(helper.DirectoryPath) ?? helper.DirectoryPath;
        foreach (string root in new[] { mods, helper.DirectoryPath, Constants.GamePath })
        {
            string candidate = Path.GetFullPath(Path.Combine(root, path));
            if (File.Exists(candidate))
                return candidate;
        }
        return Path.GetFullPath(Path.Combine(mods, path));
    }

    /// <summary>Reads the file and starts it. False (and a message) if it can't be read or started.</summary>
    private bool PlayFile()
    {
        if (file == null)
            return false;
        try
        {
            script = CutsceneScript.Parse(File.ReadAllText(file));
            answers = AnswerQueue.Parse(script.Answers);
        }
        catch (Exception e) when (e is FormatException or IOException)
        {
            Say($"{Path.GetFileName(file)}: {e.Message}", error: true);
            return false;
        }
        if (script.Location is { } name && !string.Equals(Game1.currentLocation?.Name, name, StringComparison.OrdinalIgnoreCase))
        {
            var target = Game1.getLocationFromName(name);
            if (target == null)
            {
                Say($"no location named '{name}'", error: true);
                return false;
            }
            var p = FarmerStart(script) ?? new Point(target.Map.Layers[0].LayerWidth / 2, target.Map.Layers[0].LayerHeight / 2);
            Game1.warpFarmer(Game1.getLocationRequest(target.NameOrUniqueName, target.isStructure.Value), p.X, p.Y, Game1.player.FacingDirection);
            restartPending = true; // starts once the warp has landed
            return true;
        }
        playingId = $"mm_cutscene_{++count}";
        var ev = new Event(script.Script, null, playingId) { markEventSeen = false };
        if (script.Options.TryGetValue("offset", out string? offset) && offset.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: 2 } xy
            && int.TryParse(xy[0], out int ox) && int.TryParse(xy[1], out int oy))
            ev.eventPositionTileOffset = new Vector2(ox, oy);
        errorsShown = EventWatch.Watch?.Entries.Sum(e => e.Errors.Count) ?? 0;
        Game1.currentLocation.startEvent(ev);
        if (Game1.CurrentEvent != ev)
        {
            Say("the game didn't start the event (is another one on?)", error: true);
            return false;
        }
        playing = ev;
        Plays++;
        monitor.Log($"Cutscene lab: play {Plays} of {Path.GetFileName(file)} as {playingId}", LogLevel.Info);
        if (record)
        {
            EventWatch.Recorder?.Stop("a new recording started");
            EventWatch.Recorder = new EventRecorder(Path.GetFileNameWithoutExtension(file), 6, 0, 0, Folder, shots!, EventWatch.Watch, monitor, r =>
            {
                LastFlipbook = r.HtmlPath;
                Say(r.HtmlPath.Length > 0 ? $"flipbook written: {r.HtmlPath} ({r.Frames} frames)" : $"no flipbook: {r.Why}", error: r.HtmlPath.Length == 0);
            });
        }
        return true;
    }

    /// <summary>Where the script puts the farmer ("farmer 10 12 0" in its actors field), to warp there first.</summary>
    private static Point? FarmerStart(CutsceneScript s)
    {
        var words = s.Commands[2].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i + 2 < words.Length; i++)
            if (words[i] == "farmer" && int.TryParse(words[i + 1], out int x) && int.TryParse(words[i + 2], out int y))
                return new Point(x, y);
        return null;
    }

    private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
    {
        if (file == null || !Context.IsWorldReady)
            return;
        if (playTestRunning() && !AllowDuringPlayTest)
        {
            Stop("a play-test started", quiet: false);
            return;
        }

        bool ours = playing != null && Game1.CurrentEvent == playing;
        if (ours)
        {
            ShowNewErrors();
            for (int i = 1; i < (playing!.CurrentCommand < from ? 16 : speed); i++)
            {
                playing.Update(Game1.currentLocation, Game1.currentGameTime);
                if (Game1.activeClickableMenu is DialogueBox fast)
                    fast.update(Game1.currentGameTime);
            }
            HandleDialogue(fastForward: playing.CurrentCommand < from);
        }
        else if (playing != null)
            Ended();

        // Saved: end the play and start again, debounced 300 ms.
        if (changedAt != DateTime.MaxValue && (DateTime.UtcNow - changedAt).TotalMilliseconds > 300)
        {
            changedAt = DateTime.MaxValue;
            monitor.Log("Cutscene lab: the file changed; playing it again", LogLevel.Info);
            restartPending = true;
            if (ours)
                playing!.exitEvent();
        }
        if (restartPending && !Game1.eventUp && Game1.CurrentEvent == null && !Game1.isWarping && !Game1.globalFade && Game1.locationRequest == null && Context.IsPlayerFree)
        {
            restartPending = false;
            PlayFile();
        }
    }

    /// <summary>Answers questions from "# answers:" and, while fast-forwarding to 'from', clicks dialogue through.</summary>
    private void HandleDialogue(bool fastForward)
    {
        if (Game1.activeClickableMenu is not DialogueBox box || box.transitioning)
            return;
        string text = box.getCurrentString() ?? "";
        if (box.characterIndexInDialogue < text.Length - 1)
        {
            if (fastForward)
                box.characterIndexInDialogue = text.Length - 1;
            return;
        }
        if (box.isQuestion && (answers.Remaining > 0 || fastForward) && box.safetyTimer <= 0)
        {
            var choices = box.responses.Select(r => (r.responseKey ?? "", r.responseText ?? "")).ToList();
            int pick = answers.Next()?.Pick(choices) ?? 0;
            box.selectedResponse = Math.Max(0, pick);
            var at = box.responseCC != null && box.selectedResponse < box.responseCC.Count ? box.responseCC[box.selectedResponse].bounds.Center : Point.Zero;
            box.receiveLeftClick(at.X, at.Y);
        }
        else if (fastForward && !box.isQuestion)
        {
            box.safetyTimer = 0;
            box.receiveLeftClick(box.xPositionOnScreen + box.width / 2, box.yPositionOnScreen + box.height / 2);
        }
    }

    private void ShowNewErrors()
    {
        var all = EventWatch.Watch?.Entries.SelectMany(e => e.Errors).ToList();
        if (all == null || all.Count <= errorsShown)
            return;
        foreach (var err in all.Skip(errorsShown))
            Say($"command {err.CommandIndex} ({err.CommandText}): {err.Message}", error: true);
        errorsShown = all.Count;
    }

    private void Ended()
    {
        ShowNewErrors();
        Forget(playingId);
        playing = null;
        if (record && !restartPending)
            Stop("", quiet: true);
    }

    private static void Forget(string id)
    {
        if (id.Length > 0)
        {
            Game1.player?.eventsSeen.Remove(id);
            Game1.eventsSeenSinceLastLocationChange.Remove(id);
        }
    }

    /// <summary>Ends the lab: the playing event ends, the file isn't watched, nothing is left in eventsSeen.</summary>
    public void Stop(string why, bool quiet)
    {
        bool wasOpen = file != null;
        watcher?.Dispose();
        watcher = null;
        changedAt = DateTime.MaxValue;
        restartPending = false;
        if (playing != null && Game1.CurrentEvent == playing)
        {
            try
            {
                playing.skipEvent();
            }
            catch (Exception e)
            {
                monitor.Log($"Cutscene lab: couldn't end the event: {e.Message}", LogLevel.Warn);
            }
        }
        Forget(playingId);
        playing = null;
        if (EventWatch.Recorder != null && record)
            EventWatch.Recorder.Stop(why);
        if (ownsWatch)
        {
            EventWatch.Watch = null;
            ownsWatch = false;
        }
        file = null;
        if (wasOpen && !quiet)
            Say(why.Length > 0 ? $"{why}." : "stopped.");
    }

    private void OnExportMap(string command, string[] args)
    {
        if (!Context.IsWorldReady)
        {
            monitor.Log("Load a save first.", LogLevel.Warn);
            return;
        }
        var location = args.Length == 0 ? Game1.currentLocation : Game1.getLocationFromName(string.Join(" ", args));
        if (location == null)
        {
            monitor.Log($"No location named '{string.Join(" ", args)}'.", LogLevel.Warn);
            return;
        }
        string dir = Path.Combine(helper.DirectoryPath, "exports", "maps");
        try
        {
            var r = MapExport.Write(location, location.NameOrUniqueName, dir, dir);
            monitor.Log($"Exported {location.NameOrUniqueName} ({r.Width}x{r.Height} tiles): {r.JsonPath}; picture: {(r.PicturePath.Length > 0 ? r.PicturePath : "not drawn, " + r.PictureError)}. The picture is game art: keep it on this PC.", LogLevel.Info);
        }
        catch (Exception e)
        {
            monitor.Log($"Couldn't export {location.NameOrUniqueName}: {e}", LogLevel.Error);
        }
    }
}
