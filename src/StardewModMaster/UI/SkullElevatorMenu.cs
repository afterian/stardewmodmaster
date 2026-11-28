using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.BellsAndWhistles;
using StardewValley.Menus;

namespace StardewModMaster.UI;

/// <summary>
/// The Skull Cavern elevator, drawn and used like the Mines elevator: a box of numbered level buttons,
/// one per stop. With many stops (1000+ levels) the buttons come in pages, with arrows to turn them.
/// Works with the mouse, touchscreen and controller.
/// </summary>
internal sealed class SkullElevatorMenu : IClickableMenu
{
    public const int Columns = 10;
    public const int RowsPerPage = 6;
    public const int PerPage = Columns * RowsPerPage;
    private const int Button = 64;
    private const int Stride = 80;

    private readonly IReadOnlyList<int> stops;
    private readonly int currentLevel;
    private readonly Action<int> go;
    public readonly List<ClickableComponent> Buttons = new();
    public ClickableTextureComponent PrevPage = null!, NextPage = null!;
    public int Page { get; private set; }
    public int Pages => (stops.Count + PerPage - 1) / PerPage;

    /// <param name="stops">Skull Cavern levels (1 = the top).</param>
    /// <param name="currentLevel">The Skull Cavern level the player is on.</param>
    /// <param name="go">Takes the player to a level.</param>
    public SkullElevatorMenu(IReadOnlyList<int> stops, int currentLevel, Action<int> go)
    {
        this.stops = stops;
        this.currentLevel = currentLevel;
        this.go = go;
        int rows = Math.Min(RowsPerPage, (stops.Count + Columns - 1) / Columns);
        int cols = Math.Min(Columns, stops.Count);
        width = cols * Stride + borderWidth * 2;
        height = rows * Stride + borderWidth * 2 + (stops.Count > PerPage ? 64 : 0);
        width = Math.Max(width, 3 * Stride + borderWidth * 2);
        xPositionOnScreen = Game1.uiViewport.Width / 2 - width / 2;
        yPositionOnScreen = Game1.uiViewport.Height / 2 - height / 2;
        initializeUpperRightCloseButton();
        // Open on the page with the deepest stops, like riding down from the top.
        ShowPage(Pages - 1);
    }

    /// <summary>The button for a level, if it's on the page shown.</summary>
    public ClickableComponent? ButtonFor(int level) => Buttons.FirstOrDefault(b => b.name == level.ToString());

    public void ShowPage(int page)
    {
        Page = Math.Clamp(page, 0, Math.Max(0, Pages - 1));
        Buttons.Clear();
        int left = xPositionOnScreen + borderWidth + (width - borderWidth * 2 - Math.Min(Columns, stops.Count) * Stride) / 2 + (Stride - Button) / 2;
        int top = yPositionOnScreen + borderWidth + (Stride - Button) / 2;
        var onPage = stops.Skip(Page * PerPage).Take(PerPage).ToList();
        for (int i = 0; i < onPage.Count; i++)
        {
            Buttons.Add(new ClickableComponent(new Rectangle(left + i % Columns * Stride, top + i / Columns * Stride, Button, Button), onPage[i].ToString())
            {
                myID = i,
                leftNeighborID = ClickableComponent.SNAP_AUTOMATIC,
                rightNeighborID = ClickableComponent.SNAP_AUTOMATIC,
                upNeighborID = ClickableComponent.SNAP_AUTOMATIC,
                downNeighborID = ClickableComponent.SNAP_AUTOMATIC,
            });
        }
        int arrowY = yPositionOnScreen + height - borderWidth - 44;
        PrevPage = new ClickableTextureComponent(new Rectangle(xPositionOnScreen + borderWidth, arrowY, 48, 44), Game1.mouseCursors, new Rectangle(352, 495, 12, 11), 4f)
        {
            myID = 1000, rightNeighborID = ClickableComponent.SNAP_AUTOMATIC, upNeighborID = ClickableComponent.SNAP_AUTOMATIC,
        };
        NextPage = new ClickableTextureComponent(new Rectangle(xPositionOnScreen + width - borderWidth - 48, arrowY, 48, 44), Game1.mouseCursors, new Rectangle(365, 495, 12, 11), 4f)
        {
            myID = 1001, leftNeighborID = ClickableComponent.SNAP_AUTOMATIC, upNeighborID = ClickableComponent.SNAP_AUTOMATIC,
        };
        populateClickableComponentList();
        if (Game1.options.SnappyMenus)
            snapToDefaultClickableComponent();
    }

    public override void snapToDefaultClickableComponent()
    {
        currentlySnappedComponent = Buttons.LastOrDefault();
        snapCursorToCurrentSnappedComponent();
    }

    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        if (Pages > 1 && Page > 0 && PrevPage.containsPoint(x, y))
        {
            ShowPage(Page - 1);
            Game1.playSound("shwip");
            return;
        }
        if (Pages > 1 && Page < Pages - 1 && NextPage.containsPoint(x, y))
        {
            ShowPage(Page + 1);
            Game1.playSound("shwip");
            return;
        }
        foreach (var b in Buttons)
        {
            if (!b.containsPoint(x, y))
                continue;
            int level = int.Parse(b.name);
            if (level == currentLevel)
            {
                Game1.playSound("cancel");   // already here, like the Mines elevator
                return;
            }
            Game1.playSound("smallSelect");
            exitThisMenuNoSound();
            go(level);
            return;
        }
        base.receiveLeftClick(x, y, playSound);
    }

    public override void receiveGamePadButton(Microsoft.Xna.Framework.Input.Buttons b)
    {
        if (b == Microsoft.Xna.Framework.Input.Buttons.LeftShoulder && Page > 0)
            ShowPage(Page - 1);
        else if (b == Microsoft.Xna.Framework.Input.Buttons.RightShoulder && Page < Pages - 1)
            ShowPage(Page + 1);
        else
            base.receiveGamePadButton(b);
    }

    public override void performHoverAction(int x, int y)
    {
        foreach (var b in Buttons)
            b.scale = b.containsPoint(x, y) ? 2f : 1f;
        PrevPage.tryHover(x, y);
        NextPage.tryHover(x, y);
        base.performHoverAction(x, y);
    }

    public override void draw(SpriteBatch b)
    {
        if (!Game1.options.showMenuBackground)
            b.Draw(Game1.fadeToBlackRect, Game1.graphics.GraphicsDevice.Viewport.Bounds, Color.Black * 0.4f);
        // The Mines elevator's box and buttons.
        drawTextureBox(b, Game1.mouseCursors, new Rectangle(384, 373, 18, 18), xPositionOnScreen, yPositionOnScreen - 64 + 8, width + 21, height + 64, Color.White, 4f);
        SpriteText.drawStringHorizontallyCenteredAt(b, "Skull Cavern", xPositionOnScreen + width / 2, yPositionOnScreen - 40);
        foreach (var c in Buttons)
        {
            int level = int.Parse(c.name);
            var src = new Rectangle(c.scale > 1f ? 267 : 256, 256, 10, 10);
            b.Draw(Game1.mouseCursors, new Vector2(c.bounds.X - 4, c.bounds.Y + 4), src, Color.Black * 0.5f, 0f, Vector2.Zero, 6.4f, SpriteEffects.None, 0.865f);
            b.Draw(Game1.mouseCursors, new Vector2(c.bounds.X, c.bounds.Y), src, Color.White, 0f, Vector2.Zero, 6.4f, SpriteEffects.None, 0.866f);
            // NumberSprite draws right to left, centred on the given point for the last digit;
            // digits are 8px, drawn at 4x scale.
            int digits = NumberSprite.numberOfDigits(level);
            float scale = digits >= 4 ? 0.4f : 0.5f;
            float w = 8 * 4 * scale;
            var pos = new Vector2(c.bounds.X + Button / 2f + digits * w / 2f - w / 2f, c.bounds.Y + Button / 2f);
            NumberSprite.draw(level, b, pos, level == currentLevel ? Color.Gray * 0.75f : Color.Gold, scale, 0.87f, 1f, 0);
        }
        if (Pages > 1)
        {
            if (Page > 0)
                PrevPage.draw(b);
            if (Page < Pages - 1)
                NextPage.draw(b);
            string text = $"{Page + 1} / {Pages}";
            Utility.drawTextWithShadow(b, text, Game1.smallFont,
                new Vector2(xPositionOnScreen + width / 2 - Game1.smallFont.MeasureString(text).X / 2, PrevPage.bounds.Y + 8), Game1.textColor);
        }
        base.draw(b);
        drawMouse(b);
    }
}
