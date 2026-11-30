using System;
using System.IO;
using StardewModdingAPI;
using StardewValley;

namespace StardewModMaster.Testing;

/// <summary>Cutscene preview (test API version 4, group C): record an event to a flipbook, and export a map.</summary>
internal sealed partial class TestContext
{
    private EventRecorder? recording;

    /// <summary>Starts recording the event up now (or the next to start) in the background. Yield it, then play the event.</summary>
    public object RecordEvent(string name, int everyTicks, int width, int height)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("a recording needs a name (it names the files)", nameof(name));
        if (EventWatch.Recorder is { Running: true } busy)
        {
            StoryCheck($"already recording {busy.Name}", false, $"one RecordEvent at a time; '{name}' wasn't started");
            return Wait.Ticks(1);
        }
        if (Shots == null)
            throw new InvalidOperationException("this run can't take screenshots, so it can't record");
        Step($"record {(Game1.eventUp ? "the event up now" : "the next event")} as '{name}' (a frame every {Math.Max(1, everyTicks)} tick(s){(width > 0 && height > 0 ? $", window {width}x{height}" : "")})");
        var (dir, _) = ScenarioFiles("x");
        string scenario = Scenario;
        recording = new EventRecorder(name, everyTicks, width, height, dir, Shots, Story, monitor, r => Recorded(scenario, r));
        EventWatch.Recorder = recording;
        return Wait.Ticks(1);
    }

    private void Recorded(string scenario, RecordResult r)
    {
        recording = null;
        if (r.HtmlPath.Length > 0)
        {
            LastFlipbook = r.HtmlPath;
            Files.Add((scenario, ScenarioFiles(Path.GetFileName(r.HtmlPath)).Listed));
            Files.Add((scenario, ScenarioFiles(Path.GetFileName(r.SheetPath)).Listed));
        }
        string detail = r.HtmlPath.Length == 0 ? r.Why : $"{r.Taken} frames taken, {r.Frames} kept at {r.Fps:0.##} fps; event ended: {r.How}{(r.Why.Length > 0 ? "; stopped: " + r.Why : "")}";
        Check($"recorded {r.Name}: {r.Frames} frames, {r.Seconds:0.#} s", r.Frames > 0 && r.HtmlPath.Length > 0, r.Frames > 0 ? "" : detail.Length > 0 ? detail : "no event was recorded");
        Log($"recording '{r.Name}': {detail}");
    }

    /// <summary>The last flipbook this scenario wrote (for the scenarios' own checks).</summary>
    public string LastFlipbook { get; private set; } = "";

    private void StopRecording(string why)
    {
        if (recording == null)
            return;
        var r = recording;
        recording = null;
        r.Stop(why);
    }

    /// <summary>Writes the location's grid, warps and doors as JSON (in the run's files) and its picture as a PNG (this PC only). Returns the JSON's path.</summary>
    public string ExportLocation(GameLocation location, string name)
    {
        if (location == null)
            throw new ArgumentNullException(nameof(location), "ExportLocation needs a location");
        Step($"export the map of {location.NameOrUniqueName} as '{name}'");
        var (dir, _) = ScenarioFiles("x");
        var result = MapExport.Write(location, name, dir, Path.Combine(Helper.DirectoryPath, "exports", "maps"));
        Files.Add((Scenario, ScenarioFiles(Path.GetFileName(result.JsonPath)).Listed));
        Log($"exported {location.NameOrUniqueName}: {result.Width}x{result.Height} tiles; picture {(result.PicturePath.Length > 0 ? result.PicturePath : "not drawn: " + result.PictureError)} (kept on this PC only)");
        return result.JsonPath;
    }
}
