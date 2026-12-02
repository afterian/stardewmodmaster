using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModMaster.Api;
using StardewModMaster.Core.Imaging;
using StardewValley;
using StardewValley.Menus;

namespace StardewModMaster.Testing;

/// <summary>The render API (test API version 3): offscreen renders, screen captures, and baseline checks.</summary>
internal sealed partial class TestContext
{
    /// <summary>Frames a capture may keep in all (about 256 MB): full-window captures should name an area.</summary>
    public const long MaxCapturedPixels = 64L * 1024 * 1024;

    private readonly Dictionary<string, List<PixelImage>> captures = new(StringComparer.OrdinalIgnoreCase);
    private int imageCount;

    /// <summary>The unique ID of the mod whose scenario is running ("" for Mod Master's own); set by the runner.</summary>
    public string ScenarioMod { get; set; } = "";

    /// <summary>Forgets this scenario's captures (when it ends).</summary>
    private void ClearRenders()
    {
        captures.Clear();
        imageCount = 0;
    }

    /// <summary>The running scenario's files folder (files/&lt;scenario&gt;/), and the path the result lists for a file in it.</summary>
    private (string Dir, string Listed) ScenarioFiles(string file)
    {
        string folder = Scenario.Replace(':', '_');
        string dir = Path.Combine(FilesDir.Length > 0 ? FilesDir : Path.GetTempPath(), folder);
        return (dir, "files/" + folder + "/" + file);
    }

    /// <summary>Saves a picture as a PNG in the run's files (listed in the result). Returns its full path.</summary>
    public string SaveImage(PixelImage image, string caption)
    {
        string file = $"render-{++imageCount:00}-{Screenshots.Slug(string.IsNullOrWhiteSpace(caption) ? "picture" : caption)}.png";
        var (dir, listed) = ScenarioFiles(file);
        string path = Path.Combine(dir, file);
        Png.Save(image, path);
        Files.Add((Scenario, listed));
        Log($"saved {image.Width}x{image.Height} picture {file}: {caption}");
        return path;
    }

    private RenderImage Wrap(PixelImage image, string name) => new(image, name, this);

    public IRenderImage Render(int width, int height, Action<SpriteBatch> draw, Color background)
    {
        var image = Offscreen.Draw(width, height, draw, background);
        Log($"rendered {width}x{height}: {image.Coverage(Pixels.Pack(background)):0.#}% drawn");
        return Wrap(image, $"render {width}x{height}");
    }

    public IRenderImage RenderWorld(Rectangle worldArea, Action<SpriteBatch> draw, Color background)
    {
        var image = Offscreen.Draw(worldArea.Width, worldArea.Height, draw, background, world: worldArea);
        Log($"rendered world {worldArea}: {image.Coverage(Pixels.Pack(background)):0.#}% drawn");
        return Wrap(image, $"world {worldArea.Width}x{worldArea.Height} at ({worldArea.X}, {worldArea.Y})");
    }

    public IRenderImage RenderMenu(IClickableMenu menu, Color background)
    {
        var image = Offscreen.Menu(menu, background);
        Log($"rendered menu {menu?.GetType().Name}: {image.Width}x{image.Height}");
        return Wrap(image, $"menu {menu?.GetType().Name}");
    }

    /// <summary>A capture step for the runner (Capture is CaptureFrames with one frame). Yield it.</summary>
    public object Capture(string name, int frames, int everyTicks, Rectangle area, string layer)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("a capture needs a name to read it back with Captured(name)", nameof(name));
        layer = (layer ?? "all").Trim().ToLowerInvariant();
        if (layer is not ("all" or "world" or "ui"))
            throw new ArgumentException($"unknown layer '{layer}': use \"all\", \"world\" or \"ui\"", nameof(layer));
        if (frames < 1 || frames > 120)
            throw new ArgumentOutOfRangeException(nameof(frames), $"capture 1 to 120 frames, not {frames}");
        everyTicks = Math.Max(1, everyTicks);

        var device = Game1.graphics.GraphicsDevice;
        var window = new PixelRect(0, 0, device.PresentationParameters.BackBufferWidth, device.PresentationParameters.BackBufferHeight);
        var keep = area.IsEmpty ? window : Pixels.Rect(area).Intersect(window);
        if (keep.IsEmpty)
            throw new ArgumentException($"the capture area {Pixels.Rect(area)} is outside the window ({window.Width}x{window.Height})", nameof(area));
        if ((long)keep.Width * keep.Height * frames > MaxCapturedPixels)
            throw new ArgumentException($"{frames} frames of {keep.Width}x{keep.Height} is too much to keep: name a smaller area (t.ScreenArea(tile, w, h)) or fewer frames", nameof(area));

        captures[name] = new List<PixelImage>();
        Step(frames == 1
            ? $"capture '{name}' ({layer}, {keep})"
            : $"capture '{name}': {frames} frames every {everyTicks} tick(s) ({layer}, {keep})");
        return new CaptureStep(name, frames, everyTicks, area.IsEmpty ? PixelRect.Empty : keep, layer);
    }

    /// <summary>The runner hands each captured frame here.</summary>
    public void AddCaptured(CaptureStep step, PixelImage frame)
    {
        if (!captures.TryGetValue(step.Name, out var list))
            captures[step.Name] = list = new List<PixelImage>();
        list.Add(frame);
    }

    /// <summary>The runner calls this when a capture step ends: saves the frames (side by side) in the run's files.</summary>
    public void FinishCapture(CaptureStep step)
    {
        if (step.Error != null)
            Check($"capture '{step.Name}' taken", false, $"{step.Taken} of {step.Frames} frames: {step.Error}");
        if (!captures.TryGetValue(step.Name, out var frames) || frames.Count == 0)
            return;
        try
        {
            string slug = Screenshots.Slug(step.Name);
            var sheet = Sheet(frames);
            if (sheet != null)
                SaveListed(sheet, $"capture-{slug}.png");
            else
                for (int i = 0; i < frames.Count; i++)
                    SaveListed(frames[i], $"capture-{slug}-{i:000}.png");
            Log($"captured '{step.Name}': {frames.Count} frame(s) of {frames[0].Width}x{frames[0].Height}");
        }
        catch (Exception e)
        {
            Log($"couldn't save capture '{step.Name}': {e.Message}", LogLevel.Warn);
        }
    }

    private void SaveListed(PixelImage image, string file)
    {
        var (dir, listed) = ScenarioFiles(file);
        Png.Save(image, Path.Combine(dir, file));
        Files.Add((Scenario, listed));
    }

    /// <summary>The frames in a grid (left to right, then down), 4 pixels apart; null if it would be too big to look at (over 8192 pixels a side).</summary>
    private static PixelImage? Sheet(List<PixelImage> frames)
    {
        if (frames.Count == 1)
            return frames[0];
        int cols = (int)Math.Ceiling(Math.Sqrt(frames.Count));
        int rows = (frames.Count + cols - 1) / cols;
        int fw = frames.Max(f => f.Width), fh = frames.Max(f => f.Height);
        const int gap = 4;
        int w = cols * fw + (cols - 1) * gap, h = rows * fh + (rows - 1) * gap;
        if (w > 8192 || h > 8192)
            return null;
        var sheet = PixelImage.Filled(w, h, PixelImage.Pack(40, 40, 40));
        for (int i = 0; i < frames.Count; i++)
        {
            int ox = i % cols * (fw + gap), oy = i / cols * (fh + gap);
            var f = frames[i];
            for (int y = 0; y < f.Height; y++)
                Array.Copy(f.Pixels, y * f.Width, sheet.Pixels, (oy + y) * w + ox, f.Width);
        }
        return sheet;
    }

    public IRenderImage? Captured(string name, int frame) =>
        name != null && captures.TryGetValue(name, out var list) && frame >= 0 && frame < list.Count
            ? Wrap(list[frame], list.Count == 1 ? $"capture {name}" : $"capture {name} #{frame}")
            : null;

    public int CapturedFrames(string name) => name != null && captures.TryGetValue(name, out var list) ? list.Count : 0;

    /// <summary>Tiles in window pixels: world position minus the viewport, times the game's zoom.</summary>
    public Rectangle ScreenArea(Vector2 tile, int widthTiles, int heightTiles)
    {
        float zoom = Game1.options.zoomLevel;
        float x = (tile.X * Game1.tileSize - Game1.viewport.X) * zoom, y = (tile.Y * Game1.tileSize - Game1.viewport.Y) * zoom;
        return new Rectangle((int)Math.Floor(x), (int)Math.Floor(y), (int)Math.Ceiling(Math.Max(1, widthTiles) * Game1.tileSize * zoom), (int)Math.Ceiling(Math.Max(1, heightTiles) * Game1.tileSize * zoom));
    }

    /// <summary>UI coordinates in window pixels: times the UI scale.</summary>
    public Rectangle UiArea(Rectangle ui)
    {
        float s = Game1.options.uiScale;
        return new Rectangle((int)Math.Floor(ui.X * s), (int)Math.Floor(ui.Y * s), (int)Math.Ceiling(ui.Width * s), (int)Math.Ceiling(ui.Height * s));
    }

    /// <summary>The folder of the mod whose scenario is running (Mod Master's own for its scenarios).</summary>
    public string ModFolder()
    {
        if (ScenarioMod.Length == 0)
            return Helper.DirectoryPath;
        var info = Helper.ModRegistry.Get(ScenarioMod);
        return info?.GetType().GetProperty("DirectoryPath")?.GetValue(info) as string ?? Helper.DirectoryPath;
    }

    private string InModFolder(string path) => Path.IsPathRooted(path) ? path : Path.Combine(ModFolder(), path.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar));

    public IRenderImage? LoadImage(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;
        string full = InModFolder(path);
        try
        {
            if (!File.Exists(full))
            {
                Log($"no picture at {full}", LogLevel.Warn);
                return null;
            }
            return Wrap(Png.Load(full), path);
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Log($"can't read the picture {full}: {e.Message}", LogLevel.Warn);
            return null;
        }
    }

    public bool MatchesBaseline(IRenderImage image, string baseline, double maxChangedPercent, int tolerance)
    {
        if (string.IsNullOrWhiteSpace(baseline))
            throw new ArgumentException("name the baseline PNG, relative to your mod's folder (\"baselines/hp-bar.png\")", nameof(baseline));
        var actual = Pixels.Of(image);
        string full = InModFolder(baseline);
        bool record = string.Equals(Arg("baselines"), "record", StringComparison.OrdinalIgnoreCase);
        string stem = Screenshots.Slug(Path.ChangeExtension(baseline, null) ?? baseline);
        var (dir, _) = ScenarioFiles("x");
        var result = Baseline.Check(actual, full, dir, stem, record, Math.Max(0, maxChangedPercent), Math.Clamp(tolerance, 0, 255));
        foreach (string saved in result.Saved)
            Files.Add((Scenario, ScenarioFiles(Path.GetFileName(saved)).Listed));
        if (result.Diff != null)
            Metric($"changed from {baseline}", Math.Round(result.Diff.ChangedPercent, 3), "%");
        return Check($"looks like {baseline}", result.Passed, result.Detail);
    }
}
