using System;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModMaster.Api;
using StardewModMaster.Core.Imaging;
using StardewValley;
using StardewValley.Menus;

namespace StardewModMaster.Testing;

/// <summary>Between MonoGame's colours and rectangles and Core's game-free pictures (same packing: Color.PackedValue).</summary>
internal static class Pixels
{
    public static PixelImage From(Color[] data, int width, int height)
    {
        var px = new uint[data.Length];
        for (int i = 0; i < data.Length; i++)
            px[i] = data[i].PackedValue;
        return new PixelImage(width, height, px);
    }

    public static Color[] ToColors(PixelImage image)
    {
        var data = new Color[image.Pixels.Length];
        for (int i = 0; i < data.Length; i++)
            data[i] = new Color(image.Pixels[i]);
        return data;
    }

    public static uint Pack(Color c) => c.PackedValue;

    public static Color Color(uint packed) => new(packed);

    public static PixelRect Rect(Rectangle r) => new(r.X, r.Y, r.Width, r.Height);

    public static Rectangle Rect(PixelRect r) => r.IsEmpty ? Rectangle.Empty : new Rectangle(r.X, r.Y, r.Width, r.Height);

    /// <summary>A picture a mod handed back: Mod Master's own, or (through SMAPI's proxy) read through the interface.</summary>
    public static PixelImage Of(IRenderImage image) => image switch
    {
        null => throw new ArgumentNullException(nameof(image), "no picture given"),
        RenderImage mine => mine.Image,
        _ => From(image.GetPixels(), image.Width, image.Height),
    };
}

/// <summary>A picture as a mod sees it (<see cref="IRenderImage"/>). Public, so SMAPI's proxies can call it.</summary>
public sealed class RenderImage : IRenderImage
{
    private readonly TestContext c;

    internal RenderImage(PixelImage image, string name, TestContext context)
    {
        Image = image;
        Name = name;
        c = context;
    }

    public PixelImage Image { get; }

    public string Name { get; }
    public int Width => Image.Width;
    public int Height => Image.Height;

    public Color GetPixel(int x, int y) => x < 0 || y < 0 || x >= Width || y >= Height ? Color.Transparent : Pixels.Color(Image[x, y]);
    public Color[] GetPixels() => Pixels.ToColors(Image);
    public Rectangle Bounds(Color background = default, int tolerance = 0) => Pixels.Rect(Image.Bounds(Pixels.Pack(background), tolerance));
    public int Count(Color color, int tolerance = 0) => Image.Count(Pixels.Pack(color), tolerance);
    public double Coverage(Color background = default, int tolerance = 0) => Image.Coverage(Pixels.Pack(background), tolerance);
    public Color Average(Color background = default, int tolerance = 0) => Pixels.Color(Image.Average(Pixels.Pack(background), tolerance));
    public int DistinctColors() => Image.DistinctColors();

    public IRenderImage Crop(Rectangle area) => new RenderImage(Image.Crop(Pixels.Rect(area)), $"{Name} cropped to {Pixels.Rect(area)}", c);

    public IRenderImage Resize(int width, int height)
    {
        if (width <= 0 || height <= 0 || (long)width * height > Offscreen.MaxPixels)
            throw new ArgumentOutOfRangeException(nameof(width), $"can't resize to {width} x {height} (at most {Offscreen.MaxSide} x {Offscreen.MaxSide})");
        return new RenderImage(Image.Resize(width, height), $"{Name} at {width}x{height}", c);
    }

    public IRenderImage Beside(IRenderImage other, int gap = 0) =>
        new RenderImage(Image.Beside(Pixels.Of(other), Math.Max(0, gap)), $"{Name} + {other.Name}", c);

    public IRenderDiff Compare(IRenderImage expected, int tolerance = 8) =>
        new RenderDiff(PixelDiff.Compare(Pixels.Of(expected), Image, tolerance), $"{Name} vs {expected.Name}", c);

    public string Save(string caption) => c.SaveImage(Image, caption);
}

/// <summary>A comparison as a mod sees it (<see cref="IRenderDiff"/>). Public, so SMAPI's proxies can call it.</summary>
public sealed class RenderDiff : IRenderDiff
{
    private readonly PixelDiff diff;
    private readonly TestContext c;

    internal RenderDiff(PixelDiff diff, string name, TestContext context)
    {
        this.diff = diff;
        Name = name;
        c = context;
    }

    public string Name { get; }
    public bool SameSize => diff.SameSize;
    public int ChangedPixels => diff.ChangedPixels;
    public double ChangedPercent => diff.ChangedPercent;
    public int MaxDelta => diff.MaxDelta;
    public Rectangle ChangedArea => Pixels.Rect(diff.ChangedArea);
    public string Summary => diff.Summary;
    public string Save(string caption) => c.SaveImage(diff.Picture, caption);
}

/// <summary>
/// Draws with the game's own SpriteBatch into an offscreen render target and reads the pixels back, between update
/// ticks (the game isn't drawing then, so its batch is free). Everything the game's draw state depends on (render
/// targets, device viewport, Game1.viewport, UI mode) goes back as it was, even if the draw code throws.
/// </summary>
internal static class Offscreen
{
    public const int MaxSide = 4096;
    public const long MaxPixels = (long)MaxSide * MaxSide;

    private static readonly FieldInfo? HardwareCursor = typeof(Options).GetField("_hardwareCursor", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? BeginCalled = typeof(SpriteBatch).GetField("_beginCalled", BindingFlags.Instance | BindingFlags.NonPublic);

    /// <param name="world">Move Game1.viewport to this world area (world pixels), so world-positioned drawing lands in the picture.</param>
    /// <param name="ui">Draw in UI mode (menus and HUD, at the UI scale).</param>
    public static PixelImage Draw(int width, int height, Action<SpriteBatch> draw, Color background, Rectangle? world = null, bool ui = false)
    {
        if (draw == null)
            throw new ArgumentNullException(nameof(draw), "nothing to draw");
        if (width <= 0 || height <= 0 || width > MaxSide || height > MaxSide)
            throw new ArgumentOutOfRangeException(nameof(width), $"a render must be 1 to {MaxSide} pixels each way, not {width} x {height}");
        if (Game1.game1.isDrawing)
            throw new InvalidOperationException("can't render while the game is drawing a frame: call it from the scenario (between ticks), not from a draw event");

        var device = Game1.graphics.GraphicsDevice;
        var targets = device.GetRenderTargets();
        var deviceViewport = device.Viewport;
        var gameViewport = Game1.viewport;
        var batch = Game1.spriteBatch;
        using var target = new RenderTarget2D(device, width, height, false, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
        bool pushedUi = false;
        try
        {
            if (ui)
            {
                Game1.PushUIMode();
                pushedUi = true;
            }
            if (world is { } area)
                Game1.viewport = new xTile.Dimensions.Rectangle(area.X, area.Y, area.Width, area.Height);
            device.SetRenderTarget(target);
            device.Clear(background);
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, null, null);
            try
            {
                draw(batch);
            }
            finally
            {
                EndIfBegun(batch);
            }
        }
        finally
        {
            device.SetRenderTargets(targets);
            device.Viewport = deviceViewport;
            if (world != null)
                Game1.viewport = gameViewport;
            if (pushedUi)
                Game1.PopUIMode();
        }

        var data = new Color[width * height];
        target.GetData(data);
        return Pixels.From(data, width, height);
    }

    /// <summary>
    /// A menu's own draw code in UI mode, the size of the UI screen, cropped to what it drew. The background dimming
    /// (showClearBackgrounds) and the mouse cursor (its transparency) are turned off while it draws.
    /// </summary>
    public static PixelImage Menu(IClickableMenu menu, Color background)
    {
        if (menu == null)
            throw new ArgumentNullException(nameof(menu), "no menu to render");
        int w = Math.Max(1, Game1.uiViewport.Width), h = Math.Max(1, Game1.uiViewport.Height);
        bool clear = Game1.options.showClearBackgrounds;
        float cursor = Game1.mouseCursorTransparency;
        // drawMouse skips the cursor with the hardware cursor on, even when a menu asks it to ignore the transparency.
        // The backing field, so the setter's side effects (the OS cursor) don't happen.
        object? hardware = HardwareCursor?.GetValue(Game1.options);
        PixelImage full;
        try
        {
            Game1.options.showClearBackgrounds = true;
            Game1.mouseCursorTransparency = 0f;
            HardwareCursor?.SetValue(Game1.options, true);
            full = Draw(Math.Min(w, MaxSide), Math.Min(h, MaxSide), b => menu.draw(b), background, ui: true);
        }
        finally
        {
            Game1.options.showClearBackgrounds = clear;
            Game1.mouseCursorTransparency = cursor;
            if (hardware != null)
                HardwareCursor?.SetValue(Game1.options, hardware);
        }
        var drawn = full.Bounds(Pixels.Pack(background));
        return drawn.IsEmpty ? full : full.Crop(drawn);
    }

    private static void EndIfBegun(SpriteBatch batch)
    {
        if (BeginCalled?.GetValue(batch) is false)
            return;
        try
        {
            batch.End();
        }
        catch (InvalidOperationException)
        {
            // The draw code already ended it.
        }
    }
}

/// <summary>A screen capture for the render API, taken by <see cref="Screenshots"/> at the next Rendered.</summary>
internal sealed class CaptureRequest
{
    public PixelRect Area { get; init; }

    /// <summary>"all", "world" or "ui".</summary>
    public string Layer { get; init; } = "all";

    /// <summary>The picture, and where its layers came from (for the log).</summary>
    public Action<PixelImage, string> Taken { get; init; } = (_, _) => { };

    public Action<string>? Failed { get; init; }
}

/// <summary>A scenario step (IPlayTest.Capture / CaptureFrames): capture this many frames, one every so many ticks.</summary>
internal sealed class CaptureStep
{
    public CaptureStep(string name, int frames, int everyTicks, PixelRect area, string layer)
    {
        Name = name;
        Frames = frames;
        EveryTicks = everyTicks;
        Area = area;
        Layer = layer;
    }

    public string Name { get; }
    public int Frames { get; }
    public int EveryTicks { get; }
    public PixelRect Area { get; }
    public string Layer { get; }

    /// <summary>Frames taken so far.</summary>
    public int Taken { get; set; }

    /// <summary>Ticks waited for the frame now requested.</summary>
    public int Waited { get; set; }

    public bool Requested { get; set; }

    /// <summary>Set if a frame couldn't be taken: the step ends early with a failed check.</summary>
    public string? Error { get; set; }
}
