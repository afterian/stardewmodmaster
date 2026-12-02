using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewModMaster.Core;
using StardewValley;
using StardewValley.Menus;

namespace StardewModMaster.Testing;

/// <summary>
/// The in-game play-tester (ported from Stardew Energistics). <c>smm_selftest</c> in the SMAPI console runs
/// every scenario (or the ones named) in a scratch location, through the real game and mod code paths, and
/// writes a pass/fail report. Launched with the environment variable <c>SMM_SELFTEST=1</c> (see
/// deploy/pc/selftest.ps1) it loads a save by itself, runs everything, writes the report and quits the game,
/// never saving.
/// </summary>
internal sealed class TestRunner
{
    public const string Marker = "SMM-SELFTEST";

    private readonly IModHelper helper;
    private readonly IMonitor monitor;
    private readonly TestServices services;

    /// <summary>Launched for the self-test: load a save, run, quit (SMM_SELFTEST=1).</summary>
    private readonly bool auto = Environment.GetEnvironmentVariable("SMM_SELFTEST") == "1";

    /// <summary>Launched mode with SMM_SELFTEST_HOLD=1: leave the game open on the built base afterwards (still never saved).</summary>
    private readonly bool hold = Environment.GetEnvironmentVariable("SMM_SELFTEST_HOLD") == "1";

    private readonly Screenshots shots;
    private Run? run;
    private Action<string>? runDone;
    private bool runShowsOnScreen;
    private bool loadRequested;
    private int readyTicks;
    private int titleTicks;

    public TestRunner(IModHelper helper, IMonitor monitor, TestServices services)
    {
        this.helper = helper;
        this.monitor = monitor;
        this.services = services;
        shots = new Screenshots(helper, monitor);
    }

    /// <summary>True while a run is going.</summary>
    public bool Running => run != null;

    /// <summary>The last finished run's result as JSON ("" before the first).</summary>
    public string LastResultJson { get; private set; } = "";

    private ScenarioRegistry Registry => services.Registry;

    public void Register()
    {
        helper.ConsoleCommands.Add("smm_selftest",
            "Run the in-game self-test in a scratch location and write a pass/fail report.\n"
            + "Usage: smm_selftest [scenario ...] | smm_selftest list\n"
            + "Scenarios other mods added run as <mod>:<id>; 'meow:*' runs all of one mod's.\n"
            + "Never saves; your backpack and position are put back afterwards. Scenarios that change the whole farm only run in a session launched by deploy/pc/selftest.ps1.",
            OnCommand);
        helper.Events.GameLoop.UpdateTicked += OnUpdateTicked;
        helper.Events.GameLoop.Saving += (_, _) =>
        {
            // A launched session must never write the save: close the game instead (e.g. the player slept).
            if (auto)
            {
                monitor.Log($"{Marker}: the game is about to save; closing instead so your save stays as it was.", LogLevel.Warn);
                Environment.Exit(0);
            }
            if (run != null)
                monitor.Log("The game is saving while the self-test runs; the scratch location is removed before the next save.", LogLevel.Warn);
        };
        if (auto)
            monitor.Log($"{Marker}: launched for the self-test; a save will load by itself.", LogLevel.Info);
    }

    private void OnCommand(string command, string[] args)
    {
        if (args.FirstOrDefault() == "list")
        {
            foreach (var s in Registry.All)
                monitor.Log($"  {s.Id,-20} {s.Title}{(s.ThrowawayOnly ? " (launched sessions only)" : "")}{(s.OnlyWhenNamed ? " (only when named)" : "")}{(s.Mod.Length > 0 ? " [" + s.Mod + "]" : "")}", LogLevel.Info);
            return;
        }
        if (!Context.IsWorldReady)
        {
            monitor.Log("Load a save first.", LogLevel.Warn);
            return;
        }
        if (run != null)
        {
            monitor.Log("The self-test is already running.", LogLevel.Warn);
            return;
        }
        var selector = ScenarioSelector.From(args);
        var unknown = selector.Unmatched(Registry.All.Select(s => s.Id));
        if (unknown.Count > 0)
        {
            monitor.Log($"Unknown scenario(s): {string.Join(", ", unknown)}. Try smm_selftest list.", LogLevel.Warn);
            return;
        }
        Start(selector, ArgsFromEnvironment(), null, null, showOnScreen: true);
    }

    /// <summary>
    /// Starts a run for another mod (the test API's Run). Returns why it couldn't start, or null when it started.
    /// </summary>
    public string? StartFor(string who, ScenarioSelector selector, PlayTestArgs args, Action<string>? onDone, Action<string>? onEvent)
    {
        if (!Context.IsWorldReady)
            return "load a save first";
        if (run != null)
            return "a play-test is already running";
        var unknown = selector.Unmatched(Registry.All.Select(s => s.Id));
        if (unknown.Count > 0)
            return $"no scenario matches {string.Join(", ", unknown.Select(u => "'" + u + "'"))} (known: {string.Join(", ", Registry.All.Select(s => s.Id))})";
        if (Registry.Pick(selector).Count == 0)
            return "every scenario named only runs when named exactly";
        monitor.Log($"{Marker}: {who} started a play-test: {string.Join(",", selector.Patterns)}", LogLevel.Info);
        Start(selector, args, onDone, onEvent, showOnScreen: false);
        return null;
    }

    /// <summary>Starts a run now (the settings menu's Debug button). False if one is running or no save is loaded.</summary>
    public bool StartNow(params string[] only)
    {
        if (run != null || !Context.IsWorldReady)
            return false;
        Start(ScenarioSelector.From(only), ArgsFromEnvironment(), null, null, showOnScreen: true);
        return true;
    }

    private static PlayTestArgs ArgsFromEnvironment() => PlayTestArgs.Parse(Environment.GetEnvironmentVariable("SMM_SELFTEST_ARGS"));

    private void Start(ScenarioSelector selector, PlayTestArgs args, Action<string>? onDone, Action<string>? onEvent, bool showOnScreen)
    {
        var chosen = Registry.Pick(selector);
        runDone = onDone;
        runShowsOnScreen = showOnScreen;
        run = new Run(helper, monitor, services, chosen, throwaway: auto, shots, ReportPath(), args, onEvent);
        monitor.Log($"{Marker}: starting {chosen.Count} scenarios.", LogLevel.Info);
    }

    private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
    {
        if (run != null)
        {
            if (run.Tick())
            {
                bool keep = auto && hold;
                var report = run.Finish(keep);
                run = null;
                WriteReport(report);
                LastResultJson = report.ToJson();
                var done = runDone;
                runDone = null;
                if (done != null)
                {
                    try
                    {
                        done(LastResultJson);
                    }
                    catch (Exception ex)
                    {
                        monitor.Log($"[self-test] the mod that started this play-test threw when given the result: {ex}", LogLevel.Error);
                    }
                }
                if (keep)
                {
                    monitor.Log($"{Marker}: finished; the game stays open on the built base. Nothing will be saved: sleeping or saving closes the game.", LogLevel.Info);
                    Game1.addHUDMessage(new HUDMessage("Play-test done. This session is never saved.", HUDMessage.newQuest_type));
                }
                else if (!auto && runShowsOnScreen)
                    ShowOnScreen(report);
                else if (auto)
                    Quit(report.Failed == 0 && report.Crashed == 0 ? 0 : 1);
            }
            return;
        }

        if (!auto || loadRequested && Context.IsWorldReady && readyTicks < 0)
            return;
        AutoStep();
    }

    /// <summary>Launched mode: load a save from the title screen, then start once the player is free.</summary>
    private void AutoStep()
    {
        if (!Context.IsWorldReady)
        {
            if (loadRequested || Game1.activeClickableMenu is not TitleMenu || TitleMenu.subMenu != null)
                return;
            if (++titleTicks < 60)
                return;
            string? save = PickSave();
            if (save == null)
            {
                monitor.Log($"{Marker}: no save to load. Start a farm once, or set SMM_SELFTEST_SAVE to a save folder name.", LogLevel.Error);
                WriteReport(Report.NoSave());
                Quit(2);
                return;
            }
            monitor.Log($"{Marker}: loading save {save} (it will not be saved).", LogLevel.Info);
            loadRequested = true;
            Game1.multiplayerMode = 0;
            SaveGame.Load(save);
            Game1.exitActiveMenu();
            return;
        }

        // Let the day start settle, close anything that opened, then go.
        if (Game1.CurrentEvent != null && Game1.eventUp)
        {
            Game1.CurrentEvent.skipEvent();
            return;
        }
        if (Game1.activeClickableMenu != null && readyTicks > 120)
        {
            Game1.exitActiveMenu();
            return;
        }
        if (++readyTicks < 180 || !Context.IsPlayerFree)
            return;
        readyTicks = -1;
        var selector = ScenarioSelector.Parse(Environment.GetEnvironmentVariable("SMM_SELFTEST_ONLY"));
        foreach (string missing in selector.Unmatched(Registry.All.Select(s => s.Id)))
            monitor.Log($"{Marker}: no scenario matches '{missing}' (is that mod in the Mods folder?).", LogLevel.Warn);
        Start(selector, ArgsFromEnvironment(), null, null, showOnScreen: false);
    }

    /// <summary>The save named by SMM_SELFTEST_SAVE, else the most recently played one.</summary>
    private static string? PickSave()
    {
        string? named = Environment.GetEnvironmentVariable("SMM_SELFTEST_SAVE");
        if (!Directory.Exists(Constants.SavesPath))
            return null;
        var saves = Directory.GetDirectories(Constants.SavesPath)
            .Where(d => File.Exists(Path.Combine(d, Path.GetFileName(d))))
            .OrderByDescending(d => File.GetLastWriteTimeUtc(Path.Combine(d, Path.GetFileName(d))))
            .Select(Path.GetFileName)
            .ToList();
        if (!string.IsNullOrWhiteSpace(named))
            return saves.FirstOrDefault(s => string.Equals(s, named, StringComparison.OrdinalIgnoreCase));
        return saves.FirstOrDefault();
    }

    /// <summary>
    /// After a run started in game (settings menu or console), shows the result in a dialogue box, with the failed
    /// checks and why, so it can be read on a Steam Deck without the console.
    /// </summary>
    private static void ShowOnScreen(Report report)
    {
        var lines = new List<string> { $"Play-test {report.Result}: {report.Passed} passed, {report.Failed + report.Crashed} failed, {report.Skipped} skipped." };
        foreach (var c in report.Checks.Where(c => !c.Passed).Take(4))
            lines.Add($"{c.Scenario}: {c.Name} ({c.Detail.Split(';')[0]})");
        if (report.Checks.All(c => c.Passed))
            lines.Add("Every check passed.");
        Game1.drawObjectDialogue(string.Join("^", lines));
    }

    private void Quit(int code)
    {
        monitor.Log($"{Marker}: closing the game (exit code {code}).", LogLevel.Info);
        Environment.Exit(code);
    }

    private string ReportPath() => Environment.GetEnvironmentVariable("SMM_SELFTEST_REPORT") is { Length: > 0 } p ? p : Path.Combine(helper.DirectoryPath, "selftest-report.txt");

    private void WriteReport(Report report)
    {
        string text = report.ToText();
        foreach (string line in text.Split('\n'))
            monitor.Log(line, line.StartsWith("[FAIL]") || line.StartsWith("[CRASH]") ? LogLevel.Error : LogLevel.Info);

        string path = ReportPath();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text, new UTF8Encoding(false));
            File.WriteAllText(Path.ChangeExtension(path, ".json"), report.ToJson(), new UTF8Encoding(false));
            monitor.Log($"Report written to {path}", LogLevel.Info);
        }
        catch (Exception e)
        {
            monitor.Log($"Couldn't write the report to {path}: {e.Message}", LogLevel.Error);
        }
    }

    // ---------------------------------------------------------------

    /// <summary>One run: sets up the scratch location, steps through scenarios tick by tick, then puts everything back.</summary>
    private sealed class Run
    {
        private readonly IModHelper helper;
        private readonly IMonitor monitor;
        private readonly TestServices services;
        private readonly List<Scenario> scenarios;
        private readonly bool throwaway;
        private readonly List<CheckResult> results = new();
        private readonly List<Outcome> outcomes = new();
        private readonly PlayTestArgs args;
        private readonly Action<string>? events;
        private readonly string filesDir;
        private DateTime scenarioStarted;
        private readonly DateTime started = DateTime.Now;

        // What to put back.
        private readonly GameLocation homeLocation;
        private readonly Vector2 homePosition;
        private readonly int homeFacing;
        private readonly List<Item?> homeItems;
        private readonly int homeToolIndex;
        private readonly float homeStamina;

        private GameLocation? scratch;
        private TestContext? ctx;
        private int index = -1;
        private IEnumerator<object?>? steps;
        private int waitTicks;
        private WaitUntil? waitUntil;
        private int waitUntilTicks;
        private int setupTicks;
        private bool warped;

        private readonly Screenshots shots;
        private readonly string crashPath;
        private ShotStep? pendingShot;
        private CaptureStep? pendingCapture;
        private Point? windowBefore;
        private bool resized;

        /// <summary>Sets the game window's size (windowed mode; in full screen the game keeps the screen's size).</summary>
        private void ResizeWindow(int width, int height)
        {
            try
            {
                Game1.game1.SetWindowSize(width, height);
                ctx?.Log($"window size {width}x{height}");
            }
            catch (Exception e)
            {
                ctx?.Log($"couldn't set the window to {width}x{height}: {e.Message}", LogLevel.Warn);
            }
        }

        public Run(IModHelper helper, IMonitor monitor, TestServices services, List<Scenario> scenarios, bool throwaway, Screenshots shots, string reportPath, PlayTestArgs args, Action<string>? events)
        {
            this.shots = shots;
            this.args = args;
            this.events = events;
            filesDir = Path.Combine(Path.GetDirectoryName(reportPath) ?? ".", "files");
            try { if (Directory.Exists(filesDir)) Directory.Delete(filesDir, recursive: true); } catch { }
            crashPath = Path.Combine(Path.GetDirectoryName(reportPath) ?? ".", "selftest-crash.txt");
            try { File.Delete(crashPath); } catch { }
            this.helper = helper;
            this.monitor = monitor;
            this.services = services;
            this.scenarios = scenarios;
            this.throwaway = throwaway;
            homeLocation = Game1.currentLocation;
            homePosition = Game1.player.Position;
            homeFacing = Game1.player.FacingDirection;
            homeItems = Game1.player.Items.ToList();
            homeToolIndex = Game1.player.CurrentToolIndex;
            homeStamina = Game1.player.Stamina;
        }

        /// <summary>Advances one tick. Returns true when the run is over.</summary>
        public bool Tick()
        {
            if (ctx == null)
                return Setup();

            if (shots.Busy)
            {
                // Let the screenshot be taken before anything changes. A capture the game never draws (5 seconds
                // with no frame) ends with a failed check rather than holding the run.
                if (pendingCapture != null && shots.CapturePending && ++pendingCapture.Waited > 300)
                {
                    shots.CancelCapture();
                    pendingCapture.Error = "the game drew no frame for 5 seconds";
                    ctx.FinishCapture(pendingCapture);
                    pendingCapture = null;
                }
                return false;
            }
            if (windowBefore is { } size && pendingShot == null)
            {
                // The sized shot is taken: put the window back and let it settle.
                windowBefore = null;
                ResizeWindow(size.X, size.Y);
                waitTicks = 20;
                return false;
            }
            if (waitTicks > 0)
            {
                waitTicks--;
                return false;
            }
            if (pendingShot != null)
            {
                if (pendingShot.Width > 0 && windowBefore == null && !resized)
                {
                    var now = Game1.game1.Window.ClientBounds;
                    if (now.Width != pendingShot.Width || now.Height != pendingShot.Height)
                    {
                        windowBefore = new Point(now.Width, now.Height);
                        ResizeWindow(pendingShot.Width, pendingShot.Height);
                        resized = true;
                        waitTicks = 30;
                        return false;
                    }
                }
                resized = false;
                shots.Request(pendingShot.Caption, pendingShot.Folder, pendingShot.FileName);
                waitTicks = pendingShot.PauseTicks;
                pendingShot = null;
                return false;
            }
            if (pendingCapture is { } capture)
            {
                if (capture.Error == null && capture.Taken < capture.Frames)
                {
                    // The first frame now; each next one EveryTicks later (the wait counts down after it's taken).
                    capture.Waited = 0;
                    var step = capture;
                    shots.RequestCapture(new CaptureRequest
                    {
                        Area = capture.Area,
                        Layer = capture.Layer,
                        Taken = (image, from) =>
                        {
                            step.Taken++;
                            ctx?.AddCaptured(step, image);
                            if (step.Taken == 1)
                                ctx?.Log($"capture '{step.Name}': {image.Width}x{image.Height}, {from}");
                        },
                        Failed = why => step.Error = why,
                    });
                    waitTicks = capture.Taken + 1 < capture.Frames ? capture.EveryTicks - 1 : 0;
                    return false;
                }
                ctx.FinishCapture(capture);
                pendingCapture = null;
            }
            if (waitUntil != null)
            {
                if (!waitUntil.Condition())
                {
                    if (++waitUntilTicks < waitUntil.TimeoutTicks)
                        return false;
                    ctx.Check($"timed out waiting: {waitUntil.What}", false);
                    EndScenario("fail", "timed out");
                    return NextScenario();
                }
                waitUntil = null;
            }

            if (steps == null)
                return NextScenario();

            try
            {
                if (!steps.MoveNext())
                {
                    EndScenario(null, "");
                    return NextScenario();
                }
                switch (steps.Current)
                {
                    case int n:
                        waitTicks = Math.Max(0, n - 1);
                        break;
                    case WaitUntil w:
                        waitUntil = w;
                        waitUntilTicks = 0;
                        break;
                    case ShotStep shot:
                        pendingShot = shot;
                        waitTicks = shot.SettleTicks;
                        break;
                    case CaptureStep frames:
                        pendingCapture = frames;
                        break;
                }
            }
            catch (ScenarioSkip e)
            {
                EndScenario("skip", e.Message);
                return NextScenario();
            }
            catch (ScenarioAbort e)
            {
                WriteCrash(e.Message, null);
                EndScenario("fail", e.Message);
                return NextScenario();
            }
            catch (Exception e)
            {
                ctx.Check("no exception", false, e.ToString());
                ctx.Emit($"CRASH {ctx.Scenario}: {e.GetBaseException().GetType().Name}: {e.GetBaseException().Message} at step '{ctx.LastStep}'\n{e}");
                WriteCrash(e.GetBaseException().Message, e);
                EndScenario("crash", e.GetBaseException().Message);
                return NextScenario();
            }
            return false;
        }

        /// <summary>Makes the scratch location and warps there. Returns true only if setup failed for good.</summary>
        private bool Setup()
        {
            if (scratch == null)
            {
                Game1.player.Items.OverwriteWith(new List<Item?>(new Item?[Game1.player.Items.Count]));
                scratch = new GameLocation("Maps\\Shed2", TestContext.LocationName);
                Game1.locations.Add(scratch);
                if (FindArea(scratch) is not { } origin)
                {
                    outcomes.Add(new("setup", "crash", "no free area in the scratch location"));
                    return true;
                }
                ctx = null;
                pendingOrigin = origin;
                Game1.warpFarmer(TestContext.LocationName, (int)origin.X, (int)origin.Y + 2, false);
                return false;
            }

            if (Game1.currentLocation != scratch || Game1.isWarping || Game1.globalFade || !Context.IsPlayerFree)
            {
                if (++setupTicks > 600)
                {
                    outcomes.Add(new("setup", "crash", "couldn't warp to the scratch location"));
                    return true;
                }
                return false;
            }
            warped = true;
            ctx = new TestContext(helper, monitor, services, scratch, pendingOrigin, throwaway, results) { Shots = shots, Args = args, FilesDir = filesDir, Events = events };
            return false;
        }

        private Vector2 pendingOrigin;

        /// <summary>Top-left of a free, walkable block of tiles big enough for every scenario.</summary>
        private static Vector2? FindArea(GameLocation loc) => FindArea(loc, floorOnly: true) ?? FindArea(loc, floorOnly: false);

        /// <param name="floorOnly">Only tiles with a floor type (not the wall band, which is walkable art in sheds).</param>
        private static Vector2? FindArea(GameLocation loc, bool floorOnly)
        {
            var map = loc.Map.Layers[0];
            for (int y = 1; y + TestContext.AreaHeight < map.LayerHeight; y++)
            {
                for (int x = 1; x + TestContext.AreaWidth < map.LayerWidth; x++)
                {
                    bool ok = true;
                    for (int dy = 0; dy < TestContext.AreaHeight && ok; dy++)
                        for (int dx = 0; dx < TestContext.AreaWidth && ok; dx++)
                        {
                            var t = new Vector2(x + dx, y + dy);
                            ok = loc.isTilePassable(t) && !loc.isWaterTile(x + dx, y + dy) && loc.getTileIndexAt(x + dx, y + dy, "Buildings") < 0
                                && (!floorOnly || loc.doesTileHaveProperty(x + dx, y + dy, "Type", "Back") != null);
                        }
                    if (ok)
                        return new Vector2(x, y);
                }
            }
            return null;
        }

        private bool NextScenario()
        {
            index++;
            steps = null;
            waitTicks = 0;
            waitUntil = null;
            if (index >= scenarios.Count)
                return true;

            var s = scenarios[index];
            ctx!.Scenario = s.Id;
            ctx.ScenarioMod = s.Mod;
            ctx.BeginScenario();
            pendingCapture = null;
            shots.CancelCapture();
            scenarioStarted = DateTime.Now;
            ctx.Emit($"START {s.Id}: {s.Title}");
            if (s.ThrowawayOnly && !throwaway)
            {
                EndScenario("skip", "runs only in a session launched for the self-test");
                return NextScenario();
            }
            monitor.Log($"[self-test] {s.Id}: {s.Title}", LogLevel.Debug);
            try
            {
                ctx.Reset();
                ctx.Slow = s.OnlyWhenNamed || Environment.GetEnvironmentVariable("SMM_SELFTEST_SLOW") == "1";
                steps = Prelude(ctx, s).GetEnumerator();
            }
            catch (Exception e)
            {
                ctx.Check("set up the scenario", false, e.ToString());
                EndScenario("crash", e.GetBaseException().Message);
                return NextScenario();
            }
            return false;
        }

        /// <summary>
        /// SMAPI reports the objects Reset removed on the next tick, and the mod drops their contents then:
        /// wait for that and sweep the ground again, so a scenario starts with nothing lying around.
        /// </summary>
        private static IEnumerable<object?> Prelude(TestContext c, Scenario s)
        {
            yield return Wait.Ticks(2);
            if (Game1.currentLocation != c.Scratch)
            {
                // The last scenario stopped somewhere else (a farm building, the island): come back first.
                foreach (object? step in c.GoHome())
                    yield return step;
                c.Reset();
            }
            c.Loc.debris.Clear();
            Game1.hudMessages.Clear();
            foreach (object? step in s.Run(c))
                yield return step;
        }

        /// <summary>
        /// Writes selftest-crash.txt beside the report: which scenario and step stopped, the exception with its
        /// stack trace, the player and menu state, and the scenario's recent log lines. Appends if several stop.
        /// </summary>
        private void WriteCrash(string why, Exception? e)
        {
            try
            {
                var sb = new StringBuilder();
                sb.Append($"=== {DateTime.Now:yyyy-MM-dd HH:mm:ss} scenario '{ctx?.Scenario}' stopped: {why}\n");
                sb.Append($"Last step: {ctx?.LastStep}\n");
                sb.Append($"State: {ctx?.State()}\n");
                if (e != null)
                    sb.Append($"Exception:\n{e}\n");
                sb.Append("Recent self-test log:\n");
                foreach (string line in ctx?.Trail ?? new Queue<string>())
                    sb.Append("  " + line + "\n");
                File.AppendAllText(crashPath, sb.ToString() + "\n");
                monitor.Log($"[self-test] {ctx?.Scenario} stopped at '{ctx?.LastStep}'. Details: {crashPath}", LogLevel.Error);
            }
            catch (Exception ex)
            {
                monitor.Log($"[self-test] couldn't write {crashPath}: {ex.Message}", LogLevel.Warn);
            }
        }

        private void EndScenario(string? status, string detail)
        {
            var s = scenarios[index];
            var mine = results.Where(r => r.Scenario == s.Id).ToList();
            status ??= mine.All(r => r.Passed) ? "pass" : "fail";
            if (status == "pass" && mine.Count == 0)
                status = "fail";
            double seconds = (DateTime.Now - scenarioStarted).TotalSeconds;
            ctx?.RestoreAfterScenario();
            outcomes.Add(new(s.Id, status, detail, seconds, s.Mod));
            ctx?.Emit($"END {s.Id} {status} {seconds:0.0}s{(detail.Length > 0 ? " - " + detail : "")}");
            steps?.Dispose();
            steps = null;
        }

        /// <summary>Puts the player, the backpack and the world back as they were, and builds the report.</summary>
        public Report Finish(bool keep = false)
        {
            ctx?.RestoreAfterScenario();
            if (windowBefore is { } size)
            {
                windowBefore = null;
                ResizeWindow(size.X, size.Y);
            }
            if (keep)
            {
                // Leave the game as the run left it for the player to look at; give the backpack back.
                try
                {
                    ctx?.CloseMenu();
                    Game1.player.Items.OverwriteWith(homeItems);
                    Game1.player.Stamina = homeStamina;
                    shots.WriteIndex();
                }
                catch (Exception e)
                {
                    outcomes.Add(new("cleanup", "crash", e.ToString()));
                }
                return new Report(started, DateTime.Now, results, outcomes, scenarios.Count, throwaway) { Metrics = ctx?.Metrics ?? new(), Files = ctx?.Files ?? new(), Args = args };
            }
            try
            {
                ctx?.CloseMenu();
                ctx?.Reset();
                if (scratch != null)
                {
                    if (warped && Game1.currentLocation == scratch)
                        Game1.warpFarmer(homeLocation.NameOrUniqueName, (int)(homePosition.X / 64), (int)(homePosition.Y / 64), homeFacing);
                    // Removed once the warp has left it (see RemoveScratch).
                    pendingRemoval = scratch;
                    helper.Events.GameLoop.UpdateTicked += RemoveScratch;
                }
                Game1.player.Items.OverwriteWith(homeItems);
                Game1.player.CurrentToolIndex = homeToolIndex;
                Game1.player.Stamina = homeStamina;
                shots.WriteIndex();
            }
            catch (Exception e)
            {
                outcomes.Add(new("cleanup", "crash", e.ToString()));
            }
            return new Report(started, DateTime.Now, results, outcomes, scenarios.Count, throwaway) { Metrics = ctx?.Metrics ?? new(), Files = ctx?.Files ?? new(), Args = args };
        }

        private GameLocation? pendingRemoval;

        private void RemoveScratch(object? sender, UpdateTickedEventArgs e)
        {
            if (pendingRemoval == null || Game1.currentLocation == pendingRemoval || Game1.isWarping)
                return;
            Game1.locations.Remove(pendingRemoval);
            pendingRemoval = null;
            helper.Events.GameLoop.UpdateTicked -= RemoveScratch;
        }
    }

    /// <summary>The run's results as text (for people and the SMAPI log) and JSON (for scripts).</summary>
    private sealed class Report
    {
        public Report(DateTime started, DateTime ended, List<CheckResult> checks, List<Outcome> outcomes, int scenarios, bool throwaway)
        {
            Started = started;
            Ended = ended;
            Checks = checks;
            Outcomes = outcomes;
            Scenarios = scenarios;
            Throwaway = throwaway;
        }

        public DateTime Started { get; }
        public DateTime Ended { get; }
        public List<CheckResult> Checks { get; }
        public List<Outcome> Outcomes { get; }
        public List<MetricResult> Metrics { get; init; } = new();
        public List<(string Scenario, string Path)> Files { get; init; } = new();
        public PlayTestArgs Args { get; init; } = PlayTestArgs.None;
        public int Scenarios { get; }
        public bool Throwaway { get; }
        public string? Error { get; init; }

        public int Failed => Outcomes.Count(o => o.Status == "fail");
        public int Crashed => Outcomes.Count(o => o.Status == "crash");
        public int Passed => Outcomes.Count(o => o.Status == "pass");
        public int Skipped => Outcomes.Count(o => o.Status == "skip");

        public static Report NoSave() => new(DateTime.Now, DateTime.Now, new(), new() { new Outcome("setup", "crash", "no save to load") }, 0, true) { Error = "no save to load" };

        /// <summary>PASS, FAIL, or SKIP when every scenario was skipped (PlayTestResult.Of).</summary>
        public string Result => PlayTestResult.Of(Passed, Failed, Crashed, Skipped);

        public string ToText()
        {
            var sb = new StringBuilder();
            string version = typeof(TestRunner).Assembly.GetName().Version?.ToString() ?? "?";
            sb.Append($"Stardew Mod Master play-test, {Started:yyyy-MM-dd HH:mm:ss}, {(Ended - Started).TotalSeconds:0.0}s, mod {version}, Stardew {Game1.version}, {(Throwaway ? "launched session" : "console run")}\n");
            foreach (var o in Outcomes)
            {
                string tag = o.Status.ToUpperInvariant();
                var checks = Checks.Where(c => c.Scenario == o.Id).ToList();
                sb.Append($"[{tag}] {o.Id}: {checks.Count(c => c.Passed)}/{checks.Count} checks, {o.Seconds:0.0}s{(o.Detail.Length > 0 ? " - " + o.Detail : "")}\n");
                foreach (var c in checks.Where(c => !c.Passed))
                    sb.Append($"    x {c.Name}{(c.Detail.Length > 0 ? ": " + c.Detail.Split('\n')[0] : "")}\n");
                foreach (var m in Metrics.Where(m => m.Scenario == o.Id))
                    sb.Append($"    = {m.Name}: {m.Value:0.###}{(m.Unit.Length > 0 ? " " + m.Unit : "")}\n");
            }
            sb.Append($"{Marker} RESULT: {Result} ({Passed} passed, {Failed} failed, {Crashed} crashed, {Skipped} skipped; {Checks.Count(c => c.Passed)}/{Checks.Count} checks)\n");
            return sb.ToString();
        }

        public string ToJson() => System.Text.Json.JsonSerializer.Serialize(new
        {
            schema = 2,
            result = Result,
            passed = Passed,
            failed = Failed,
            crashed = Crashed,
            skipped = Skipped,
            modMaster = typeof(TestRunner).Assembly.GetName().Version?.ToString(),
            game = Game1.version,
            args = Args.All,
            started = Started,
            seconds = (Ended - Started).TotalSeconds,
            launched = Throwaway,
            error = Error,
            scenarios = Outcomes.Select(o => new
            {
                id = o.Id,
                mod = o.Mod.Length > 0 ? o.Mod : "afterian.StardewModMaster",
                status = o.Status,
                detail = o.Detail,
                seconds = Math.Round(o.Seconds, 2),
                checks = Checks.Where(c => c.Scenario == o.Id).Select(c => new { name = c.Name, passed = c.Passed, detail = c.Detail }),
                metrics = Metrics.Where(m => m.Scenario == o.Id).Select(m => new { name = m.Name, value = m.Value, unit = m.Unit }),
                files = Files.Where(f => f.Scenario == o.Id).Select(f => f.Path),
            }),
        }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
    }
}

/// <summary>How one scenario ended: pass, fail, crash or skip, with why and how long it took.</summary>
internal sealed record Outcome(string Id, string Status, string Detail, double Seconds = 0, string Mod = "");
