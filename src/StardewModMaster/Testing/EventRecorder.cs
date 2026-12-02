using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModMaster.Core.Imaging;
using StardewModMaster.Core.Story;
using StardewValley;

namespace StardewModMaster.Testing;

/// <summary>What a finished recording wrote.</summary>
internal sealed record RecordResult(string Name, string HtmlPath, string SheetPath, int Frames, int Taken, double Seconds, double Fps, string How, string Why);

/// <summary>
/// Records one event into a flipbook (test API v4: RecordEvent, and the cutscene lab's record): a frame every few ticks
/// from the drawn screen, scaled to 480 pixels wide and streamed to disk as JPEGs, until the event ends. Then it writes
/// &lt;name&gt;.flipbook.html (frames embedded, within 15 MB) and &lt;name&gt;.sheet.png (a contact sheet).
/// </summary>
internal sealed class EventRecorder
{
    private const int ThumbWidth = 160;
    private const int MaxThumbs = 96;

    private readonly Screenshots shots;
    private readonly StoryWatch? watch;
    private readonly IMonitor monitor;
    private readonly string outDir;
    private readonly string tempDir;
    private readonly int everyTicks;
    private readonly int width;
    private readonly int height;
    private readonly Action<RecordResult> done;
    private readonly List<FlipbookFrame> frames = new();
    private readonly List<(int Index, PixelImage Thumb)> thumbs = new();
    private int thumbStride = 1;
    private Event? ev;
    private int ticks;
    private Point? windowBefore;
    private bool finished;

    public EventRecorder(string name, int everyTicks, int width, int height, string outDir, Screenshots shots, StoryWatch? watch, IMonitor monitor, Action<RecordResult> done)
    {
        Name = name;
        this.everyTicks = Math.Max(1, everyTicks);
        this.width = width > 0 && height > 0 ? width : 0;
        this.height = width > 0 && height > 0 ? height : 0;
        this.outDir = outDir;
        this.shots = shots;
        this.watch = watch;
        this.monitor = monitor;
        this.done = done;
        Slug = Screenshots.Slug(name);
        tempDir = Path.Combine(Path.GetTempPath(), "smm-flipbook-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
    }

    public string Name { get; }
    public string Slug { get; }
    public bool Running => !finished;

    public void Tick()
    {
        if (finished)
            return;
        if (ev == null)
        {
            if (!Game1.eventUp || Game1.CurrentEvent == null)
                return;
            ev = Game1.CurrentEvent;
            monitor.Log($"[self-test] recording event {ev.id} as '{Name}'", LogLevel.Debug);
            if (width > 0)
            {
                var now = Game1.game1.Window.ClientBounds;
                if (now.Width != width || now.Height != height)
                {
                    windowBefore = new Point(now.Width, now.Height);
                    TrySetWindow(width, height);
                }
            }
        }
        if (Game1.CurrentEvent != ev)
        {
            Stop("");
            return;
        }
        if (ticks++ % everyTicks != 0 || shots.FramePending)
            return;
        long tick = StoryWatch.Tick;
        int index = ev.CurrentCommand;
        string command = ev.GetCurrentCommand() ?? "";
        string line = watch?.LastLine ?? "";
        string sounds = "";
        if (watch != null && watch.RecentSounds.Count > 0)
        {
            sounds = string.Join(",", watch.RecentSounds);
            watch.RecentSounds.Clear();
        }
        shots.RequestFrame(image => Add(image, tick, index, command, line, sounds));
    }

    private void Add(PixelImage image, long tick, int index, string command, string line, string sounds)
    {
        if (finished || frames.Count >= Flipbook.MaxFrames)
            return;
        int h = Math.Max(1, (int)Math.Round(image.Height * (double)Flipbook.FrameWidth / image.Width));
        var small = image.Width == Flipbook.FrameWidth ? image : image.Resize(Flipbook.FrameWidth, h);
        byte[] jpeg = Jpeg.Encode(small, Flipbook.JpegQuality);
        File.WriteAllBytes(FramePath(frames.Count), jpeg);
        if (frames.Count % thumbStride == 0)
        {
            thumbs.Add((frames.Count, small.Resize(ThumbWidth, Math.Max(1, h * ThumbWidth / Flipbook.FrameWidth))));
            if (thumbs.Count > MaxThumbs)
            {
                thumbStride *= 2;
                thumbs.RemoveAll(t => t.Index % thumbStride != 0);
            }
        }
        frames.Add(new FlipbookFrame(tick, index, command, line, sounds, jpeg.Length));
        if (frames.Count >= Flipbook.MaxFrames)
            Stop($"reached {Flipbook.MaxFrames} frames");
    }

    private string FramePath(int i) => Path.Combine(tempDir, $"{i:00000}.jpg");

    /// <summary>Stops and writes the files (once). <paramref name="why"/> says why it stopped early ("" when the event ended).</summary>
    public void Stop(string why)
    {
        if (finished)
            return;
        finished = true;
        if (windowBefore is { } size)
        {
            windowBefore = null;
            TrySetWindow(size.X, size.Y);
        }
        var entry = ev == null ? null : watch?.Entries.LastOrDefault(e => e.Kind == "event" && e.Id == ev.id);
        string how = entry?.How is { Length: > 0 } h ? h : ev == null ? "" : Game1.CurrentEvent == ev ? "interrupted" : ev.skipped ? "skipped" : "finished";
        RecordResult result;
        try
        {
            Directory.CreateDirectory(outDir);
            string html = Path.Combine(outDir, Slug + ".flipbook.html");
            string sheet = Path.Combine(outDir, Slug + ".sheet.png");
            string log = entry == null ? "" : StoryWatch.EntryJson(entry);
            var plan = Flipbook.Plan(frames, 24_000 + log.Length);
            using (var file = File.Create(html))
                Flipbook.WriteHtml(file, $"{Name} (event {ev?.id ?? "none"})", frames, plan.Kept, i => File.ReadAllBytes(FramePath(i)), log, plan.EffectiveFps);
            var captions = thumbs.Select(t => (t.Thumb, $"{(frames[t.Index].Tick - (frames.Count > 0 ? frames[0].Tick : 0)) / 60.0:0.0}s #{frames[t.Index].CommandIndex}")).ToList();
            Png.Save(Flipbook.ContactSheet(captions), sheet);
            double seconds = frames.Count < 2 ? 0 : (frames[^1].Tick - frames[0].Tick) / 60.0;
            result = new RecordResult(Name, html, sheet, plan.Kept.Count, frames.Count, Math.Round(seconds, 2), plan.EffectiveFps, how, why);
            monitor.Log($"[self-test] flipbook '{Name}': {plan.Kept.Count} of {frames.Count} frames at {plan.EffectiveFps:0.##} fps, {new FileInfo(html).Length / 1024} KB -> {html}", LogLevel.Debug);
        }
        catch (Exception e)
        {
            monitor.Log($"[self-test] couldn't write flipbook '{Name}': {e}", LogLevel.Warn);
            result = new RecordResult(Name, "", "", 0, frames.Count, 0, 0, how, "couldn't write the files: " + e.Message);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
            if (EventWatch.Recorder == this)
                EventWatch.Recorder = null;
        }
        try
        {
            done(result);
        }
        catch (Exception e)
        {
            monitor.Log($"[self-test] after flipbook '{Name}': {e.Message}", LogLevel.Warn);
        }
    }

    private void TrySetWindow(int w, int h)
    {
        try
        {
            Game1.game1.SetWindowSize(w, h);
        }
        catch (Exception e)
        {
            monitor.Log($"[self-test] couldn't set the window to {w}x{h}: {e.Message}", LogLevel.Warn);
        }
    }
}
