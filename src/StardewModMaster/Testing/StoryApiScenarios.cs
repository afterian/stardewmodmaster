using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Xna.Framework;
using StardewModdingAPI.Events;
using StardewModMaster.Api;
using StardewModMaster.Core.Story;
using StardewValley;

namespace StardewModMaster.Testing;

/// <summary>
/// Mod Master's own play-tests for test API version 4 (story and cutscene testing), played the way another mod sees
/// the API (through <see cref="IPlayTest"/>). They use the test event in assets/test-event.txt.
/// </summary>
internal static class StoryApiScenarios
{
    public const string TestEventFile = "assets/test-event.txt";
    private const string Mod = TestContext.ModMasterId;

    public static IEnumerable<Scenario> All => new[]
    {
        new Scenario("test-api-v4-progress", "Test API v4: KeepProgress, ProgressChanges lists exactly what changed, ExpectProgress, MarkProgress", Progress),
        new Scenario("test-api-v4-progress-back", "Test API v4: the scenario before it had every progress change put back", ProgressBack),
        new Scenario("test-api-v4-event", "Test API v4: PlayEvent answers by number and by words and skips; StoryLog has the commands, line, question and ending", EventScenario),
        new Scenario("test-api-v4-event-errors", "Test API v4: a script error in an event lands in StoryLog's errors", EventErrors),
        new Scenario("test-api-v4-talk", "Test API v4: PlaceNpc puts Lewis in the scratch room, Talk talks to him, and he goes back to his day", Talk),
        new Scenario("test-api-v4-time", "Test API v4: SetDate, SetClock (every TimeChanged, darker at night), SetWeather, all put back", Time, ThrowawayOnly: true),
        new Scenario("test-api-v4-record", "Test API v4: RecordEvent writes a phone-sized flipbook and a contact sheet", Record),
        new Scenario("test-api-v4-export", "Test API v4: ExportLocation writes the bus stop's grid and warps; the map picture stays on this PC", Export),
        new Scenario("cutscene", "Plays an event script file (args script=, location=, answers=) and records a flipbook (launched, only when named)", Cutscene, ThrowawayOnly: true, OnlyWhenNamed: true),
        new Scenario("cutscene-lab", "Cutscene lab: mm_cutscene plays a file, plays it again when saved, and stop leaves nothing seen", Lab),
    };

    // ---- The test event

    /// <summary>The test event's script, read from Mod Master's folder.</summary>
    public static CutsceneScript TestEvent(TestContext c) => CutsceneScript.Parse(File.ReadAllText(Path.Combine(c.Helper.DirectoryPath, TestEventFile)));

    /// <summary>Starts a script as an event in the scratch room, its tiles offset to the free area. Never saved as seen.</summary>
    public static Event StartHere(TestContext c, string script, string id)
    {
        var ev = new Event(script, null, id) { markEventSeen = false, eventPositionTileOffset = c.ScratchOrigin };
        Game1.currentLocation.startEvent(ev);
        c.OnEnd($"event {id} not seen", () =>
        {
            Game1.player.eventsSeen.Remove(id);
            Game1.eventsSeenSinceLastLocationChange.Remove(id);
        });
        return ev;
    }

    private static JsonElement Log(IPlayTest t) => JsonDocument.Parse(t.StoryLog()).RootElement;

    // ---- Progress

    private static readonly string[] Keys = { Mod + "_V4Mail", Mod + "_V4Event", Mod + "_V4Tomorrow", Mod + "/v4" };
    private static int? lewisBefore;
    private static bool progressRan;

    private static IEnumerable<object?> Progress(TestContext c)
    {
        IPlayTest t = new PlayTestAdapter(c);
        var lewis = Game1.getCharacterFromName("Lewis");
        t.Require("Lewis is in the world", lewis != null);
        progressRan = false;
        lewisBefore = c.Player.friendshipData.TryGetValue("Lewis", out var f) ? f.Points : null;
        foreach (string k in Keys)
        {
            c.Player.mailReceived.Remove(k);
            c.Player.eventsSeen.Remove(k);
            c.Player.mailForTomorrow.Remove(k);
            c.Player.modData.Remove(k);
        }
        t.MarkProgress();
        t.KeepProgress();
        t.KeepProgress(); // a second call does nothing
        t.Step("add a mail flag, an event seen, tomorrow's mail, +100 friendship and a modData key");
        c.Player.mailReceived.Add(Keys[0]);
        c.Player.eventsSeen.Add(Keys[1]);
        c.Player.mailForTomorrow.Add(Keys[2]);
        t.SetFriendship(lewis!, (lewisBefore ?? 0) + 100);
        c.Player.modData[Keys[3]] = "on";
        yield return t.WaitTicks(2);

        var changes = JsonDocument.Parse(t.ProgressChanges()).RootElement.EnumerateArray().ToList();
        var kinds = changes.Select(ch => ch.GetProperty("kind").GetString()).OrderBy(k => k).ToList();
        t.Check("ProgressChanges lists exactly five changes with the right kinds", kinds.SequenceEqual(new[] { "event", "friendship", "mail", "mailTomorrow", "modData" }), t.ProgressChanges());
        t.Check("the friendship change is +100", changes.Any(ch => ch.GetProperty("kind").GetString() == "friendship" && ch.GetProperty("change").GetString() == "+100"));
        t.ExpectProgress("+mail {mod}_V4Mail, +event {mod}_V4Event, +mailTomorrow {mod}_V4Tomorrow, friendship Lewis +100, +modData {mod}/v4", "{mod}");
        t.ExpectProgress("+event {mod}_V4Event, +mail {mod}_V4Mail, +mailTomorrow {mod}_V4Tomorrow, +modData {mod}/v4, friendship Lewis >= +50", "{mod}");
        bool wrongFails = !new ProgressAdapterProbe(c).Expect("+mail {mod}_V4Mail", "{mod}");
        t.Check("ExpectProgress fails when a change is left out", wrongFails);
        t.MarkProgress();
        t.Check("after MarkProgress, ProgressChanges is []", t.ProgressChanges() == "[]", t.ProgressChanges());
        progressRan = true;
    }

    /// <summary>Runs an ExpectProgress without recording a check (to see that a wrong list fails).</summary>
    private sealed class ProgressAdapterProbe
    {
        private readonly TestContext c;

        public ProgressAdapterProbe(TestContext c) => this.c = c;

        public bool Expect(string expected, string prefix) => ProgressExpectation.Check(expected, prefix, c.ModId, c.Story.Progress.SinceBaseline).Passed;
    }

    private static IEnumerable<object?> ProgressBack(TestContext c)
    {
        IPlayTest t = new PlayTestAdapter(c);
        if (!progressRan)
            t.Skip("runs right after test-api-v4-progress");
        progressRan = false;
        t.Check("the mail flag is gone", !c.Player.mailReceived.Contains(Keys[0]));
        t.Check("the event seen is gone", !c.Player.eventsSeen.Contains(Keys[1]));
        t.Check("tomorrow's mail is gone", !c.Player.mailForTomorrow.Contains(Keys[2]));
        t.Check("the modData key is gone", !c.Player.modData.ContainsKey(Keys[3]));
        int? now = c.Player.friendshipData.TryGetValue("Lewis", out var f) ? f.Points : null;
        t.Check("Lewis's friendship is back", now == lewisBefore, $"before {lewisBefore?.ToString() ?? "none"}, now {now?.ToString() ?? "none"}");
        yield break;
    }

    // ---- Events

    private static IEnumerable<object?> EventScenario(TestContext c)
    {
        IPlayTest t = new PlayTestAdapter(c);
        string script = TestEvent(c).Script;
        c.Player.mailReceived.Remove("mm_test_A");
        c.Player.mailReceived.Remove("mm_test_B");

        t.Step("play the test event, answering 2");
        StartHere(c, script, "mm_test_event_1");
        foreach (object? s in t.PlayEvent("2"))
            yield return s;
        t.Check("answer 2 set mm_test_B", c.Player.mailReceived.Contains("mm_test_B"));
        t.Check("answer 2 didn't set mm_test_A", !c.Player.mailReceived.Contains("mm_test_A"));
        var first = Log(t).GetProperty("events").EnumerateArray().FirstOrDefault(e => e.GetProperty("id").GetString() == "mm_test_event_1");
        t.Require("StoryLog has the event", first.ValueKind == JsonValueKind.Object, t.StoryLog());
        var commands = first.GetProperty("commands").EnumerateArray().Select(x => (x.GetProperty("index").GetInt32(), x.GetProperty("text").GetString() ?? "")).ToList();
        t.Check("the commands are in order", commands.Count >= 5 && commands.Zip(commands.Skip(1)).All(p => p.First.Item1 < p.Second.Item1), string.Join(" | ", commands));
        t.Check("the commands include speak and quickQuestion", commands.Any(x => x.Item2.StartsWith("speak")) && commands.Any(x => x.Item2.StartsWith("quickQuestion")));
        var questions = first.GetProperty("questions").EnumerateArray().ToList();
        t.Check("one question, with the second choice picked", questions.Count == 1 && questions[0].GetProperty("picked").GetInt32() == 1 && questions[0].GetProperty("choices").GetArrayLength() == 2, first.GetProperty("questions").ToString());
        t.Check("the spoken line's text is logged", first.GetProperty("lines").EnumerateArray().Any(l => l.GetProperty("kind").GetString() == "speak" && (l.GetProperty("text").GetString() ?? "").Contains("test event")), first.GetProperty("lines").ToString());
        t.Check("it ended: finished", first.GetProperty("how").GetString() == "finished", first.GetProperty("how").GetString() ?? "");
        t.Check("no script errors", first.GetProperty("errors").GetArrayLength() == 0, first.GetProperty("errors").ToString());

        t.Step("play it again, answering by words");
        StartHere(c, script, "mm_test_event_2");
        foreach (object? s in t.PlayEvent("~fur"))
            yield return s;
        t.Check("~fur set mm_test_A", c.Player.mailReceived.Contains("mm_test_A"));

        t.Step("play it a third time and skip it");
        StartHere(c, script, "mm_test_event_3");
        foreach (object? s in t.PlayEvent(skip: true))
            yield return s;
        var third = Log(t).GetProperty("events").EnumerateArray().FirstOrDefault(e => e.GetProperty("id").GetString() == "mm_test_event_3");
        t.Check("a skipped event logs how: skipped", third.ValueKind == JsonValueKind.Object && third.GetProperty("how").GetString() == "skipped", third.ValueKind == JsonValueKind.Object ? third.GetProperty("how").GetString() ?? "" : "not logged");
        t.Check("the test event was never saved as seen", !c.Player.eventsSeen.Contains("mm_test_event_1") && !c.Player.eventsSeen.Contains("mm_test_event_3"));
    }

    private static IEnumerable<object?> EventErrors(TestContext c)
    {
        IPlayTest t = new PlayTestAdapter(c);
        var test = TestEvent(c);
        string script = string.Join("/", test.Commands.Take(3).Concat(new[] { "mmNoSuchCommand 1 2", "pause 100", "end" }));
        t.Step("start a copy of the test event with an unknown command, without PlayEvent");
        StartHere(c, script, "mm_test_event_errors");
        yield return t.WaitUntil(() => !Game1.eventUp && Game1.CurrentEvent == null && !Game1.globalFade, "the event ends by itself", 600);
        yield return t.WaitTicks(2);
        var ev = Log(t).GetProperty("events").EnumerateArray().FirstOrDefault(e => e.GetProperty("id").GetString() == "mm_test_event_errors");
        t.Require("StoryLog has the event", ev.ValueKind == JsonValueKind.Object, t.StoryLog());
        var errors = ev.GetProperty("errors").EnumerateArray().ToList();
        t.Check("one error, naming the unknown command", errors.Count == 1 && (errors[0].GetProperty("error").GetString() ?? "").Contains("mmNoSuchCommand"), ev.GetProperty("errors").ToString());
    }

    // ---- Villagers

    private static IEnumerable<object?> Talk(TestContext c)
    {
        IPlayTest t = new PlayTestAdapter(c);
        var lewis = Game1.getCharacterFromName("Lewis");
        t.Require("Lewis is in the world", lewis != null);
        var home = lewis!.currentLocation;
        var tile = lewis.Tile;
        bool follows = lewis.followSchedule;
        t.PlaceNpc(lewis, t.Location, t.Tile(6, 1), Game1.down);
        t.Check("PlaceNpc puts Lewis in the scratch room", lewis.currentLocation == t.Location && lewis.Tile == t.Tile(6, 1), $"{lewis.currentLocation?.NameOrUniqueName} {lewis.Tile}");
        t.Check("his schedule is paused", !lewis.followSchedule);
        yield return t.WaitTicks(5);
        foreach (object? s in t.Talk(lewis))
            yield return s;
        var talks = Log(t).GetProperty("talks").EnumerateArray().ToList();
        t.Check("StoryLog.talks has one conversation with at least one line", talks.Count == 1 && talks[0].GetProperty("lines").GetArrayLength() >= 1, Log(t).GetProperty("talks").ToString());

        t.Step("end the scenario's changes and see Lewis go back");
        c.RestoreAfterScenario();
        yield return t.WaitTicks(2);
        t.Check("Lewis is back where he was", lewis.currentLocation == home && lewis.Tile == tile, $"{lewis.currentLocation?.NameOrUniqueName} {lewis.Tile}, was {home?.NameOrUniqueName} {tile}");
        t.Check("his schedule is on again", lewis.followSchedule == follows);
    }

    // ---- Date, clock, weather

    private static IEnumerable<object?> Time(TestContext c)
    {
        IPlayTest t = new PlayTestAdapter(c);
        var season = Game1.season;
        int day = Game1.dayOfMonth, year = Game1.year, clock = Game1.timeOfDay;
        bool raining = Game1.isRaining;

        t.SetDate("spring", 14, 1);
        t.Check("SetDate reads back as spring 14, year 1", Game1.season == Season.Spring && Game1.dayOfMonth == 14 && Game1.year == 1 && Game1.stats.DaysPlayed == 14, $"{Game1.season} {Game1.dayOfMonth}, year {Game1.year}, days {Game1.stats.DaysPlayed}");
        bool threw = false;
        try { t.SetDate("autumn", 1, 1); }
        catch (ArgumentException e) { threw = e.Message.Contains("spring, summer, fall, winter"); }
        t.Check("a wrong season is an ArgumentException listing the seasons", threw);

        var busStop = Game1.getLocationFromName("BusStop");
        var arrive = Game1.getFarm().warps.FirstOrDefault(w => w.TargetName == "BusStop");
        t.Require("the bus stop is reachable from the farm", busStop != null && arrive != null);
        foreach (object? s in t.Visit(busStop!, new Vector2(arrive!.TargetX, arrive.TargetY - 1)))
            yield return s;
        foreach (object? s in t.SetClock(1200))
            yield return s;
        yield return t.Capture("noon", layer: "world");
        int changed = 0;
        void OnTime(object? sender, TimeChangedEventArgs e) => changed++;
        c.Helper.Events.GameLoop.TimeChanged += OnTime;
        try
        {
            foreach (object? s in t.SetClock(2000))
                yield return s;
            yield return t.WaitTicks(2);
        }
        finally
        {
            c.Helper.Events.GameLoop.TimeChanged -= OnTime;
        }
        t.Check("SetClock(2000) from 1200 raised TimeChanged 48 times", changed == 48, $"{changed} times");
        t.Check("the clock is at 2000", Game1.timeOfDay == 2000, Game1.timeOfDay.ToString());
        yield return t.WaitTicks(30);
        yield return t.Capture("night", layer: "world");
        var noon = t.Captured("noon");
        var night = t.Captured("night");
        int Bright(Color col) => col.R + col.G + col.B;
        t.Check("the world is darker at 8 PM than at noon", noon != null && night != null && Bright(night.Average()) < Bright(noon.Average()), $"noon {noon?.Average()}, night {night?.Average()}");

        t.SetWeather("rain");
        t.Check("SetWeather(\"rain\") makes it rain", Game1.isRaining && !Game1.isSnowing);
        foreach (object? s in t.GoHome())
            yield return s;

        t.Step("end the scenario's changes and see the real date, time and weather back");
        c.RestoreAfterScenario();
        t.Check("the date is back", Game1.season == season && Game1.dayOfMonth == day && Game1.year == year, $"{Game1.season} {Game1.dayOfMonth}, year {Game1.year}");
        t.Check("the clock is back", Game1.timeOfDay == clock, $"{Game1.timeOfDay}, was {clock}");
        t.Check("the weather is back", Game1.isRaining == raining);
    }

    // ---- Recording and maps

    private static IEnumerable<object?> Record(TestContext c)
    {
        IPlayTest t = new PlayTestAdapter(c);
        StartHere(c, TestEvent(c).Script, "mm_test_event_record");
        yield return t.RecordEvent("test event");
        foreach (object? s in t.PlayEvent("1"))
            yield return s;
        yield return t.WaitUntil(() => c.LastFlipbook.Length > 0, "the flipbook is written", 300);
        string html = c.LastFlipbook;
        var size = new FileInfo(html).Length;
        string text = File.ReadAllText(html);
        int frames = text.Split("data:image/jpeg;base64,").Length - 1;
        t.Check("the flipbook is 15 MB or less", size <= Flipbook.MaxBytes, $"{size / 1024} KB");
        t.Check("it has more than 10 frames", frames > 10, $"{frames} frames");
        t.Check("it makes no outside requests", !text.Contains("http", StringComparison.OrdinalIgnoreCase));
        string sheet = Path.ChangeExtension(Path.ChangeExtension(html, null), null) + ".sheet.png";
        var picture = t.LoadImage(sheet);
        t.Check("the contact sheet PNG loads", picture != null && picture.Width > 100, sheet);
        t.Check("both files are in the result", c.Files.Count(f => f.Scenario == c.Scenario && (f.Path.EndsWith(".flipbook.html") || f.Path.EndsWith(".sheet.png"))) == 2);
    }

    private static IEnumerable<object?> Export(TestContext c)
    {
        IPlayTest t = new PlayTestAdapter(c);
        var busStop = Game1.getLocationFromName("BusStop");
        var arrive = Game1.getFarm().warps.FirstOrDefault(w => w.TargetName == "BusStop");
        t.Require("the bus stop is reachable from the farm", busStop != null && arrive != null);
        foreach (object? s in t.Visit(busStop!, new Vector2(arrive!.TargetX, arrive.TargetY - 1)))
            yield return s;
        yield return t.WaitTicks(2);
        string path = t.ExportLocation(busStop!, "bus stop");
        var json = JsonDocument.Parse(File.ReadAllText(path)).RootElement;
        var grid = json.GetProperty("grid").EnumerateArray().Select(r => r.GetString() ?? "").ToList();
        int w = busStop!.Map.Layers[0].LayerWidth, h = busStop.Map.Layers[0].LayerHeight;
        t.Check("the grid matches the map's size", json.GetProperty("width").GetInt32() == w && grid.Count == h && grid.All(r => r.Length == w), $"{json.GetProperty("width")} x {grid.Count}, map {w} x {h}");
        t.Check("there's a warp to the farm", json.GetProperty("warps").EnumerateArray().Any(wp => wp.GetProperty("target").GetString() == "Farm"));
        var me = c.Player.TilePoint;
        char mine = me.Y < grid.Count && me.X < grid[me.Y].Length ? grid[me.Y][me.X] : '?';
        t.Check("the player's own tile is walkable", mine is '.' or 'W' or 'D', $"tile {me} is '{mine}'");
        string png = Path.Combine(c.Helper.DirectoryPath, "exports", "maps", "bus-stop.map.png");
        t.Check("the map picture is in exports/maps", File.Exists(png), png);
        t.Check("the map picture isn't in the result's files", !c.Files.Any(f => f.Path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && f.Path.Contains("map")));
        t.Check("the JSON is in the result's files", c.Files.Any(f => f.Scenario == c.Scenario && f.Path.EndsWith("bus-stop.map.json")));
        foreach (object? s in t.GoHome())
            yield return s;
    }

    // ---- The cutscene scenario and the lab

    private static IEnumerable<object?> Cutscene(TestContext c)
    {
        IPlayTest t = new PlayTestAdapter(c);
        string file = CutsceneLab.Resolve(c.Helper, t.Arg("script") is { Length: > 0 } s ? s : Path.Combine("StardewModMaster", TestEventFile));
        t.Require("the script file exists", File.Exists(file), file);
        CutsceneScript script;
        try
        {
            script = CutsceneScript.Parse(File.ReadAllText(file));
        }
        catch (FormatException e)
        {
            t.Require("the script file can be read", false, e.Message);
            yield break;
        }
        string? where = t.Arg("location") is { Length: > 0 } l ? l : script.Location;
        string answers = t.Arg("answers") ?? script.Answers;
        string id = "mm_cutscene_scenario";
        if (where != null)
        {
            var loc = Game1.getLocationFromName(where);
            t.Require($"location {where} exists", loc != null);
            foreach (object? step in t.Visit(loc!, loc!.Map.Layers[0].LayerWidth > 0 ? new Vector2(1, 1) : Vector2.Zero))
                yield return step;
            var ev = new Event(script.Script, null, id) { markEventSeen = false };
            Game1.currentLocation.startEvent(ev);
            c.OnEnd("the cutscene not seen", () => Game1.player.eventsSeen.Remove(id));
        }
        else
            StartHere(c, script.Script, id);
        yield return t.RecordEvent(Path.GetFileNameWithoutExtension(file));
        foreach (object? step in t.PlayEvent(answers))
            yield return step;
        yield return t.WaitUntil(() => c.LastFlipbook.Length > 0, "the flipbook is written", 300);
        t.Check("a flipbook was written", File.Exists(c.LastFlipbook), c.LastFlipbook);
        if (where != null)
            foreach (object? step in t.GoHome())
                yield return step;
    }

    private static IEnumerable<object?> Lab(TestContext c)
    {
        IPlayTest t = new PlayTestAdapter(c);
        var lab = CutsceneLab.Instance;
        t.Require("the cutscene lab is registered", lab != null && ConsoleBridge.Has("mm_cutscene"));
        var test = TestEvent(c);
        string file = Path.Combine(Path.GetTempPath(), "smm-cutscene-lab-test.txt");
        string body = $"# offset: {(int)c.ScratchOrigin.X} {(int)c.ScratchOrigin.Y}\n" + string.Join("\n", test.Commands.Take(3).Concat(new[] { "skippable", "pause 30000", "end" }));
        File.WriteAllText(file, body);
        CutsceneLab.AllowDuringPlayTest = true;
        try
        {
            t.Step("mm_cutscene <temp file>");
            ConsoleBridge.Run(null, "mm_cutscene", file);
            yield return t.WaitUntil(() => lab!.Plays == 1 && Game1.eventUp, "the lab plays the file", 300);
            string first = Game1.CurrentEvent?.id ?? "";
            yield return t.WaitTicks(30);

            t.Step("save a change to the file");
            File.WriteAllText(file, body + "\n# changed\n");
            yield return t.WaitUntil(() => lab!.Plays == 2 && Game1.eventUp && Game1.CurrentEvent?.id != first, "the lab plays it again after the save", 900);
            t.Check("saving the file played it again (2 plays)", lab!.Plays == 2, $"{lab.Plays} plays");

            t.Step("mm_cutscene stop");
            ConsoleBridge.Run(null, "mm_cutscene", "stop");
            yield return t.WaitUntil(() => !Game1.eventUp && Game1.CurrentEvent == null && !Game1.globalFade, "the event ends", 600);
            t.Check("the lab is closed", !lab.Open);
            t.Check("nothing is left in eventsSeen", !c.Player.eventsSeen.Any(e => e.StartsWith("mm_cutscene_")), string.Join(", ", c.Player.eventsSeen.Where(e => e.StartsWith("mm_cutscene_"))));
        }
        finally
        {
            CutsceneLab.AllowDuringPlayTest = false;
            lab?.Stop("", quiet: true);
            try { File.Delete(file); } catch { }
        }
    }
}
