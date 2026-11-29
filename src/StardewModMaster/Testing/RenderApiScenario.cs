using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModMaster.Api;
using StardewModMaster.Core.Imaging;
using StardewValley;
using StardewValley.Menus;

namespace StardewModMaster.Testing;

/// <summary>
/// The "render-api" scenario: plays the test API's version 3 rendering members the way another mod sees them (through
/// <see cref="IPlayTest"/>): offscreen renders put the game's draw state back (even when the draw code throws), world
/// renders follow the viewport, a menu renders cropped without the dimming, screen captures and frame strips are the
/// right size, and pictures compare, save, load and match a baseline.
/// </summary>
internal static class RenderApiScenario
{
    public const string Id = "render-api";

    public static IEnumerable<object?> Run(TestContext c)
    {
        IPlayTest t = new PlayTestAdapter(c);
        var device = Game1.graphics.GraphicsDevice;

        // ---- Render: your draw code into an offscreen picture
        t.Step("render a red 4x4 box on a 16x8 picture");
        var box = t.Render(16, 8, b => b.Draw(Game1.staminaRect, new Rectangle(2, 2, 4, 4), Color.Red));
        t.Check("Render is the size asked for", box.Width == 16 && box.Height == 8, $"{box.Width}x{box.Height}");
        t.Check("the box is red where it was drawn", box.GetPixel(3, 3) == Color.Red, box.GetPixel(3, 3).ToString());
        t.Check("the rest is transparent", box.GetPixel(0, 0) == Color.Transparent && box.GetPixel(15, 7) == Color.Transparent, box.GetPixel(0, 0).ToString());
        t.Check("Bounds finds the box", box.Bounds() == new Rectangle(2, 2, 4, 4), box.Bounds().ToString());
        t.Check("Count and Coverage see 16 red pixels", box.Count(Color.Red) == 16 && Math.Abs(box.Coverage() - 12.5) < 0.01, $"{box.Count(Color.Red)}, {box.Coverage():0.##}%");
        t.Check("Average of what was drawn is red", box.Average() == Color.Red, box.Average().ToString());
        var onBlue = t.Render(8, 8, _ => { }, Color.Blue);
        t.Check("the background colour fills the picture", onBlue.Count(Color.Blue) == 64);

        t.Step("draw code that throws, and draw code that ends the batch itself");
        var targetsBefore = device.GetRenderTargets().Length;
        bool threw = false;
        try { t.Render(8, 8, _ => throw new InvalidOperationException("boom")); }
        catch (InvalidOperationException e) { threw = e.Message == "boom"; }
        t.Check("the draw code's exception reaches the scenario", threw);
        t.Check("the render target is put back", device.GetRenderTargets().Length == targetsBefore);
        var ended = t.Render(4, 4, b =>
        {
            b.End();
            b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, null, null);
            b.Draw(Game1.staminaRect, new Rectangle(0, 0, 4, 4), Color.Lime);
            b.End();
        });
        t.Check("a render works after the draw code ended the batch", ended.Count(Color.Lime) == 16);
        var after = t.Render(2, 2, b => b.Draw(Game1.staminaRect, new Rectangle(0, 0, 2, 2), Color.White));
        t.Check("the game's batch still works after all that", after.Count(Color.White) == 4);
        yield return t.WaitTicks(2);

        // ---- RenderWorld: world-positioned drawing
        t.Step("render a world-positioned square through the viewport");
        var tile = t.Tile(3, 2);
        var world = new Rectangle((int)tile.X * Game1.tileSize - 32, (int)tile.Y * Game1.tileSize - 32, 128, 128);
        var viewportBefore = Game1.viewport;
        var square = t.RenderWorld(world, b => b.Draw(Game1.staminaRect, Game1.GlobalToLocal(Game1.viewport, new Rectangle((int)tile.X * Game1.tileSize, (int)tile.Y * Game1.tileSize, Game1.tileSize, Game1.tileSize)), Color.Yellow));
        t.Check("the tile lands where it is in the world area", square.Bounds() == new Rectangle(32, 32, 64, 64), square.Bounds().ToString());
        t.Check("Game1.viewport is put back", Game1.viewport.X == viewportBefore.X && Game1.viewport.Y == viewportBefore.Y && Game1.viewport.Width == viewportBefore.Width, $"{viewportBefore} -> {Game1.viewport}");

        // ---- RenderMenu: a menu's own draw code
        t.Step("render a confirmation dialog");
        float cursor = Game1.mouseCursorTransparency;
        bool clear = Game1.options.showClearBackgrounds, hardware = Game1.options.hardwareCursor;
        var dialog = new ConfirmationDialog("Render test", _ => { });
        var menu = t.RenderMenu(dialog);
        t.Check("the menu drew something", menu.Coverage() > 10, $"{menu.Width}x{menu.Height}, {menu.Coverage():0.#}%");
        t.Check("it's cropped to the menu, without the dimming", menu.Width < Game1.uiViewport.Width && menu.Height < Game1.uiViewport.Height, $"{menu.Width}x{menu.Height} of {Game1.uiViewport.Width}x{Game1.uiViewport.Height}");
        t.Check("the cursor and background settings are put back", Game1.mouseCursorTransparency == cursor && Game1.options.showClearBackgrounds == clear && Game1.options.hardwareCursor == hardware);
        t.Check("the menu wasn't opened", Game1.activeClickableMenu != dialog);
        string menuFile = menu.Save("confirmation dialog");
        t.Check("Save writes a PNG in the run's files", File.Exists(menuFile) && menuFile.EndsWith(".png"), menuFile);

        // ---- Capture: what the player sees
        t.Step("capture the screen");
        int w = device.PresentationParameters.BackBufferWidth, h = device.PresentationParameters.BackBufferHeight;
        yield return t.Capture("screen");
        var screen = t.Captured("screen");
        t.Require("Capture keeps the frame", screen != null);
        t.Check("a whole-screen capture is the window's size", screen!.Width == w && screen.Height == h, $"{screen.Width}x{screen.Height}, window {w}x{h}");
        t.Check("the world layer is opaque", screen.Count(Color.Transparent) == 0);
        yield return t.Capture("hud", layer: "ui");
        t.Check("a ui-layer capture is kept", t.Captured("hud") is { } hud && hud.Width == w);
        var around = t.ScreenArea(c.Player.Tile - new Vector2(1, 1), 3, 3);
        yield return t.CaptureFrames("walk", 3, everyTicks: 2, area: around);
        t.Check("CaptureFrames keeps every frame", t.CapturedFrames("walk") == 3, t.CapturedFrames("walk").ToString());
        var first = t.Captured("walk", 0);
        var clipped = Rectangle.Intersect(around, new Rectangle(0, 0, w, h));
        t.Check("a frame is the area asked for", first != null && first.Width == clipped.Width && first.Height == clipped.Height, $"{first?.Width}x{first?.Height}, area {clipped}");
        t.Check("Captured past the last frame is null", t.Captured("walk", 3) == null && t.Captured("nothing") == null);
        bool badLayer = false;
        try { t.Capture("x", layer: "sky"); }
        catch (ArgumentException e) { badLayer = e.Message.Contains("world"); }
        t.Check("an unknown layer is an ArgumentException listing the layers", badLayer);
        var ui = t.UiArea(new Rectangle(10, 10, 100, 50));
        t.Check("UiArea applies the UI scale", ui.Width == (int)Math.Ceiling(100 * Game1.options.uiScale), $"{ui} at {Game1.options.uiScale:0.##}");

        // ---- Compare, Beside, baselines
        t.Step("compare pictures and match a baseline");
        var same = t.Render(16, 8, b => b.Draw(Game1.staminaRect, new Rectangle(2, 2, 4, 4), Color.Red));
        var moved = t.Render(16, 8, b => b.Draw(Game1.staminaRect, new Rectangle(3, 2, 4, 4), Color.Red));
        t.Check("the same drawing compares identical", same.Compare(box).ChangedPixels == 0, same.Compare(box).Summary);
        var diff = moved.Compare(box);
        t.Check("a box moved one pixel changes 8 pixels in a 5x4 area", diff.ChangedPixels == 8 && diff.ChangedArea == new Rectangle(2, 2, 5, 4), diff.Summary);
        t.Check("Beside lays them side by side", box.Beside(moved, 2).Width == 34);
        string diffFile = diff.Save("moved box");
        t.Check("a diff saves", File.Exists(diffFile));

        string baseline = Path.Combine(Path.GetTempPath(), "smm-render-api-baseline.png");
        Png.Save(Pixels.Of(box), baseline);
        t.Check("a picture matches a baseline of itself", t.MatchesBaseline(same, baseline, 0, 0));
        var loaded = t.LoadImage(baseline);
        t.Check("LoadImage reads the PNG back pixel for pixel", loaded != null && loaded.Compare(box, 0).ChangedPixels == 0, loaded?.Compare(box, 0).Summary ?? "null");
        t.Check("LoadImage of a missing file is null", t.LoadImage("no-such-picture.png") == null);
        try { File.Delete(baseline); } catch { }
    }
}
