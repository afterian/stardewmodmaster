using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewModMaster.Core.Imaging;
using StardewValley;

namespace StardewModMaster.Testing;

/// <summary>
/// Saves what's on screen (world, HUD and menus) as PNGs for slow (showcase) runs. A request is taken on the
/// next frame (see <see cref="OnRendered"/>). Folder: SMM_SELFTEST_SHOTS, else selftest-shots in the mod folder.
/// </summary>
internal sealed class Screenshots
{
    private readonly IModHelper helper;
    private readonly IMonitor monitor;
    private (string File, string Caption, string? Folder)? pending;

    public Screenshots(IModHelper helper, IMonitor monitor)
    {
        this.helper = helper;
        this.monitor = monitor;
        Folder = Environment.GetEnvironmentVariable("SMM_SELFTEST_SHOTS") is { Length: > 0 } p ? p : Path.Combine(helper.DirectoryPath, "selftest-shots");
        helper.Events.Display.Rendered += OnRendered;
    }

    public string Folder { get; }

    /// <summary>Shots taken so far, in order: file name and caption.</summary>
    public List<(string File, string Caption)> Taken { get; } = new();

    public bool Busy => pending != null || pendingCapture != null;

    /// <summary>Takes a shot on the next frame: into the slow-run folder, or into <paramref name="folder"/> as <paramref name="file"/>.</summary>
    public void Request(string caption, string? folder = null, string? file = null)
    {
        file ??= $"{Taken.Count + 1:00}-{Slug(caption)}.png";
        pending = (file, caption, folder);
    }

    public static string Slug(string s)
    {
        var chars = new List<char>();
        foreach (char ch in s.ToLowerInvariant())
            chars.Add(char.IsLetterOrDigit(ch) ? ch : '-');
        string slug = new string(chars.ToArray()).Trim('-');
        while (slug.Contains("--"))
            slug = slug.Replace("--", "-");
        return slug.Length > 40 ? slug[..40] : slug;
    }

    /// <summary>A capture for the render API (IPlayTest.Capture): taken at the next Rendered, then handed to <see cref="CaptureRequest.Taken"/>.</summary>
    private CaptureRequest? pendingCapture;

    /// <summary>Takes a capture on the next frame (render API). <see cref="Busy"/> until it's taken.</summary>
    public void RequestCapture(CaptureRequest request) => pendingCapture = request;

    /// <summary>Drops a capture that was never taken (the game drew no frame).</summary>
    public void CancelCapture() => pendingCapture = null;

    public bool CapturePending => pendingCapture != null;

    /// <summary>A flipbook frame (test API v4: RecordEvent), taken at the next Rendered. Kept apart from the scenario's captures so a recording never holds the run.</summary>
    private Action<PixelImage>? pendingFrame;

    public bool FramePending => pendingFrame != null;

    /// <summary>Takes the next drawn frame (world, HUD, dialogue and menus) for a flipbook.</summary>
    public void RequestFrame(Action<PixelImage> taken) => pendingFrame = taken;

    /// <summary>
    /// The game draws the world into the back buffer (or its screen target) and the HUD and menus into a
    /// separate UI target (uiScreen), and only lays the UI over the world after mods' Rendered event. So at
    /// Rendered both layers are finished but not yet combined: read both and combine them here.
    /// </summary>
    private void OnRendered(object? sender, RenderedEventArgs e)
    {
        if (pending == null && pendingCapture == null && pendingFrame == null)
            return;
        var shot = pending;
        var capture = pendingCapture;
        var frame = pendingFrame;
        pending = null;
        pendingCapture = null;
        pendingFrame = null;
        Layers layers;
        try
        {
            layers = Grab();
        }
        catch (Exception ex)
        {
            monitor.Log($"[self-test] reading the screen failed: {ex}", LogLevel.Warn);
            capture?.Failed?.Invoke(ex.GetBaseException().Message);
            return;
        }

        if (frame != null)
        {
            try
            {
                frame(layers.All());
            }
            catch (Exception ex)
            {
                monitor.Log($"[self-test] flipbook frame failed: {ex.Message}", LogLevel.Trace);
            }
        }

        if (shot is { } s)
        {
            try
            {
                var image = layers.All();
                string folder = s.Folder ?? Folder;
                Png.Save(image, Path.Combine(folder, s.File));
                if (s.Folder == null)
                    Taken.Add((s.File, s.Caption));
                monitor.Log($"[self-test] screenshot {s.File} ({image.Width}x{image.Height}; world from {layers.WorldFrom}; {layers.UiFrom}; menu {Game1.activeClickableMenu?.GetType().Name ?? "none"}): {s.Caption}", LogLevel.Debug);
            }
            catch (Exception ex)
            {
                monitor.Log($"[self-test] screenshot failed: {ex}", LogLevel.Warn);
            }
        }

        if (capture != null)
        {
            try
            {
                var image = capture.Layer switch
                {
                    "world" => layers.World.Opaque(),
                    "ui" => layers.Ui ?? new PixelImage(layers.World.Width, layers.World.Height),
                    _ => layers.All(),
                };
                if (!capture.Area.IsEmpty)
                    image = image.Crop(capture.Area);
                capture.Taken(image, $"world from {layers.WorldFrom}; {layers.UiFrom}");
            }
            catch (Exception ex)
            {
                monitor.Log($"[self-test] capture failed: {ex}", LogLevel.Warn);
                capture.Failed?.Invoke(ex.GetBaseException().Message);
            }
        }
    }

    /// <summary>The finished frame's two layers at the window's size: the world, and the HUD and menus (null if the game has no UI target).</summary>
    private sealed record Layers(PixelImage World, PixelImage? Ui, string WorldFrom, string UiFrom)
    {
        /// <summary>The UI laid over the world (premultiplied alpha, as the game does), opaque.</summary>
        public PixelImage All() => (Ui == null ? World : Ui.Over(World)).Opaque();
    }

    private static Layers Grab()
    {
        var device = Game1.graphics.GraphicsDevice;
        int outW = device.PresentationParameters.BackBufferWidth, outH = device.PresentationParameters.BackBufferHeight;
        PixelImage world;
        string worldFrom;
        var screen = Game1.game1.screen;
        if (screen != null && !screen.IsDisposed && Game1.game1.ShouldDrawOnBuffer())
        {
            world = Read(screen).Resize(outW, outH);
            worldFrom = $"screen target {screen.Width}x{screen.Height}";
        }
        else
        {
            var data = new Color[outW * outH];
            device.GetBackBufferData(data);
            world = Pixels.From(data, outW, outH);
            worldFrom = "back buffer";
        }

        PixelImage? ui = null;
        string uiFrom = "no UI target";
        var target = Game1.game1.uiScreen;
        if (target != null && !target.IsDisposed)
        {
            var raw = Read(target);
            uiFrom = $"UI target {target.Width}x{target.Height}, {raw.Coverage():0}% drawn";
            ui = raw.Resize(outW, outH);
        }
        return new Layers(world, ui, worldFrom, uiFrom);
    }

    private static PixelImage Read(RenderTarget2D target)
    {
        var data = new Color[target.Width * target.Height];
        target.GetData(data);
        return Pixels.From(data, target.Width, target.Height);
    }

    /// <summary>Writes the captions next to the pictures (index.json), in order.</summary>
    public void WriteIndex()
    {
        if (Taken.Count == 0)
            return;
        Directory.CreateDirectory(Folder);
        var list = new List<object>();
        foreach (var (file, caption) in Taken)
            list.Add(new { file, caption });
        File.WriteAllText(Path.Combine(Folder, "index.json"), System.Text.Json.JsonSerializer.Serialize(list, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }
}
