using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModMaster.Core;
using StardewValley;
using StardewValley.BellsAndWhistles;
using StardewValley.Menus;

namespace StardewModMaster.UI;

/// <summary>
/// Mod Master's own settings menu (works without any other mod). Built from <see cref="SettingsCatalog"/>,
/// so every setting shows up here by itself. Changes are saved as soon as they're made.
/// Works with the mouse, touchscreen, and the controller cursor on the Steam Deck.
/// </summary>
internal sealed class SettingsMenu : IClickableMenu
{
    private const int RowHeight = 64;
    private const int Pad = 40;
    private const int TitleHeight = 96;
    private const int FooterHeight = 88;

    private sealed class Row
    {
        public SettingDef? Setting;
        public Action? Act;
        public string Text = "";
        public bool IsHeader;
        public string? Tooltip;
        public Rectangle Bounds;
        public ClickableTextureComponent? Left, Right;
    }

    private readonly ModConfig config;
    private readonly Action changed;
    private readonly List<string> packLines;
    private readonly bool hasGmcm;
    private readonly IReadOnlyList<(string Label, string Tooltip, Action Run)> debugActions;
    private readonly IReadOnlyList<(string Label, string Tooltip, Action Run)> combatActions;
    private readonly List<Row> rows = new();
    private int scroll;
    private int visible;
    private ClickableTextureComponent upArrow = null!, downArrow = null!;
    private Rectangle resetButton;
    private string? hoverText;

    public SettingsMenu(ModConfig config, Action changed, List<string> packLines, bool hasGmcm,
        IReadOnlyList<(string Label, string Tooltip, Action Run)>? debugActions = null,
        IReadOnlyList<(string Label, string Tooltip, Action Run)>? combatActions = null)
    {
        this.config = config;
        this.changed = changed;
        this.packLines = packLines;
        this.hasGmcm = hasGmcm;
        this.debugActions = debugActions ?? Array.Empty<(string, string, Action)>();
        this.combatActions = combatActions ?? Array.Empty<(string, string, Action)>();
        BuildRows();
        Layout();
    }

    private void BuildRows()
    {
        rows.Clear();
        string? section = null;
        var all = SettingsCatalog.All;
        for (int i = 0; i < all.Count; i++)
        {
            var s = all[i];
            // The Combat lab only shows (and only works) while Debug tools is on.
            if (s.DebugOnly && !config.DebugTools)
                continue;
            if (s.Section != section)
            {
                section = s.Section;
                rows.Add(new Row { IsHeader = true, Text = section });
            }
            rows.Add(new Row { Setting = s, Text = s.Name });
            // The Debug section's buttons show under its toggle while it's on.
            if (s.Id == nameof(ModConfig.DebugTools) && config.DebugTools)
            {
                foreach (var (label, tooltip, run) in debugActions)
                    rows.Add(new Row { Text = label, Act = run, Tooltip = tooltip });
            }
            // The Combat lab's buttons follow its last setting.
            if (s.Section == SettingsCatalog.CombatLab && (i == all.Count - 1 || all[i + 1].Section != SettingsCatalog.CombatLab))
            {
                foreach (var (label, tooltip, run) in combatActions)
                    rows.Add(new Row { Text = label, Act = run, Tooltip = tooltip });
            }
        }
        rows.Add(new Row { IsHeader = true, Text = "Mod pack" });
        if (packLines.Count == 0)
            rows.Add(new Row { Text = "No pack mods found." });
        foreach (string line in packLines)
            rows.Add(new Row { Text = line });
        rows.Add(new Row
        {
            Text = hasGmcm
                ? "Other mods' settings: Generic Mod Config Menu (title screen cog, or the game menu)."
                : "Tip: install Generic Mod Config Menu to change every mod's settings in game.",
        });
    }

    private void Layout()
    {
        width = Math.Min(1000, Game1.uiViewport.Width - 64);
        height = Math.Min(TitleHeight + FooterHeight + rows.Count * RowHeight, Game1.uiViewport.Height - 64);
        var pos = Utility.getTopLeftPositionForCenteringOnScreen(width, height);
        xPositionOnScreen = (int)pos.X;
        yPositionOnScreen = (int)pos.Y;
        initializeUpperRightCloseButton();

        visible = Math.Max(1, (height - TitleHeight - FooterHeight) / RowHeight);
        scroll = Math.Clamp(scroll, 0, Math.Max(0, rows.Count - visible));

        int listTop = yPositionOnScreen + TitleHeight;
        int valueRight = xPositionOnScreen + width - Pad - 48;
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            int slot = i - scroll;
            int y = listTop + slot * RowHeight;
            row.Bounds = new Rectangle(xPositionOnScreen + Pad, y, width - Pad * 2 - 48, RowHeight);
            row.Left = row.Right = null;
            if (row.Setting?.Kind == SettingKind.Number)
            {
                row.Left = new ClickableTextureComponent(new Rectangle(valueRight - 200, y + 10, 48, 44), Game1.mouseCursors, new Rectangle(352, 495, 12, 11), 4f);
                row.Right = new ClickableTextureComponent(new Rectangle(valueRight - 48, y + 10, 48, 44), Game1.mouseCursors, new Rectangle(365, 495, 12, 11), 4f);
            }
        }

        int arrowX = xPositionOnScreen + width - Pad - 20;
        upArrow = new ClickableTextureComponent(new Rectangle(arrowX, listTop, 44, 48), Game1.mouseCursors, new Rectangle(421, 459, 11, 12), 4f);
        downArrow = new ClickableTextureComponent(new Rectangle(arrowX, listTop + visible * RowHeight - 48, 44, 48), Game1.mouseCursors, new Rectangle(421, 472, 11, 12), 4f);
        resetButton = new Rectangle(xPositionOnScreen + Pad, yPositionOnScreen + height - FooterHeight + 12, 260, 64);
    }

    private bool IsVisible(int index) => index >= scroll && index < scroll + visible;

    private bool CanScroll => rows.Count > visible;

    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        base.receiveLeftClick(x, y, playSound);   // close button
        if (CanScroll && upArrow.containsPoint(x, y)) { Scroll(-1); return; }
        if (CanScroll && downArrow.containsPoint(x, y)) { Scroll(1); return; }
        if (resetButton.Contains(x, y))
        {
            config.CopyFrom(new ModConfig());
            Game1.playSound("shwip");
            changed();
            return;
        }

        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (IsVisible(i) && row.Act != null && row.Bounds.Contains(x, y))
            {
                Game1.playSound("bigSelect");
                row.Act();
                return;
            }
            if (!IsVisible(i) || row.Setting == null)
                continue;
            var s = row.Setting;
            if (s.Kind == SettingKind.Toggle && row.Bounds.Contains(x, y))
            {
                s.SetToggle(config, !s.GetToggle(config));
                Game1.playSound("drumkit6");
                changed();
                if (s.Id == nameof(ModConfig.DebugTools))
                    Rebuild();
                return;
            }
            if (s.Kind == SettingKind.Number)
            {
                int delta = row.Left!.containsPoint(x, y) ? -1 : row.Right!.containsPoint(x, y) ? 1 : 0;
                if (delta != 0)
                {
                    int before = s.GetNumber(config);
                    s.SetNumber(config, s.Stepped(before, delta));
                    Game1.playSound(s.GetNumber(config) != before ? "smallSelect" : "cancel");
                    changed();
                    return;
                }
            }
        }
    }

    public override void receiveScrollWheelAction(int direction)
    {
        base.receiveScrollWheelAction(direction);
        Scroll(direction > 0 ? -1 : 1);
    }

    private void Scroll(int by)
    {
        int before = scroll;
        scroll = Math.Clamp(scroll + by, 0, Math.Max(0, rows.Count - visible));
        if (scroll != before)
        {
            Game1.playSound("shiny4");
            Layout();
        }
    }

    public override void performHoverAction(int x, int y)
    {
        base.performHoverAction(x, y);
        hoverText = null;
        for (int i = 0; i < rows.Count; i++)
        {
            if (IsVisible(i) && rows[i].Bounds.Contains(x, y) && (rows[i].Setting?.Tooltip ?? rows[i].Tooltip) is { } tip)
                hoverText = tip;
        }
        if (resetButton.Contains(x, y))
            hoverText = "Put every Mod Master setting back to its default.";
        upArrow.tryHover(x, y);
        downArrow.tryHover(x, y);
    }

    public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds)
    {
        base.gameWindowSizeChanged(oldBounds, newBounds);
        Layout();
    }

    public override void draw(SpriteBatch b)
    {
        b.Draw(Game1.fadeToBlackRect, new Rectangle(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height), Color.Black * 0.5f);
        drawTextureBox(b, xPositionOnScreen, yPositionOnScreen, width, height, Color.White);
        SpriteText.drawStringHorizontallyCenteredAt(b, "Mod Master", xPositionOnScreen + width / 2, yPositionOnScreen + 32);

        for (int i = 0; i < rows.Count; i++)
        {
            if (!IsVisible(i))
                continue;
            var row = rows[i];
            var r = row.Bounds;
            if (row.IsHeader)
            {
                Utility.drawTextWithShadow(b, row.Text, Game1.dialogueFont, new Vector2(r.X, r.Y + 10), Game1.textColor);
                continue;
            }

            var font = Game1.smallFont;
            float textY = r.Y + (RowHeight - font.MeasureString("A").Y) / 2;
            var s = row.Setting;
            if (row.Act != null)
            {
                drawTextureBox(b, Game1.mouseCursors, new Rectangle(432, 439, 9, 9), r.X + 24, r.Y + 4, r.Width - 24, RowHeight - 8, Color.White, 4f, false);
                Utility.drawTextWithShadow(b, row.Text, font, new Vector2(r.X + 48, textY), Game1.textColor);
                continue;
            }
            if (s == null)
            {
                Utility.drawTextWithShadow(b, Fit(row.Text, font, r.Width - 24), font, new Vector2(r.X + 24, textY), Game1.textColor);
                continue;
            }

            switch (s.Kind)
            {
                case SettingKind.Toggle:
                    b.Draw(Game1.mouseCursors, new Vector2(r.X + 24, r.Y + 18), s.GetToggle(config) ? OptionsCheckbox.sourceRectChecked : OptionsCheckbox.sourceRectUnchecked,
                        Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, 0.4f);
                    Utility.drawTextWithShadow(b, row.Text, font, new Vector2(r.X + 80, textY), Game1.textColor);
                    break;
                case SettingKind.Number:
                    Utility.drawTextWithShadow(b, row.Text, font, new Vector2(r.X + 24, textY), Game1.textColor);
                    row.Left!.draw(b);
                    row.Right!.draw(b);
                    string value = s.Display(config);
                    float vw = font.MeasureString(value).X;
                    int mid = (row.Left.bounds.Right + row.Right.bounds.Left) / 2;
                    Utility.drawTextWithShadow(b, value, font, new Vector2(mid - vw / 2, textY), Game1.textColor);
                    break;
                default:
                    Utility.drawTextWithShadow(b, row.Text, font, new Vector2(r.X + 24, textY), Game1.textColor);
                    string text = s.Display(config);
                    float tw = font.MeasureString(text).X;
                    Utility.drawTextWithShadow(b, text, font, new Vector2(r.Right - tw, textY), Game1.textColor * 0.8f);
                    break;
            }
        }

        if (CanScroll)
        {
            if (scroll > 0) upArrow.draw(b);
            if (scroll < rows.Count - visible) downArrow.draw(b);
        }

        drawTextureBox(b, Game1.mouseCursors, new Rectangle(432, 439, 9, 9), resetButton.X, resetButton.Y, resetButton.Width, resetButton.Height, Color.White, 4f, false);
        var label = Game1.smallFont.MeasureString("Reset to defaults");
        Utility.drawTextWithShadow(b, "Reset to defaults", Game1.smallFont,
            new Vector2(resetButton.Center.X - label.X / 2, resetButton.Center.Y - label.Y / 2), Game1.textColor);

        base.draw(b);   // close button
        if (hoverText != null)
            drawHoverText(b, Game1.parseText(hoverText, Game1.smallFont, 500), Game1.smallFont);
        drawMouse(b);
    }

    private void Rebuild()
    {
        BuildRows();
        Layout();
    }

    // ---- For the play-tester ----

    /// <summary>Scrolls so a setting's row is on screen and returns its row (checkbox) bounds.</summary>
    internal Rectangle RowOf(string settingId)
    {
        int i = rows.FindIndex(r => r.Setting?.Id == settingId);
        if (i < 0)
            return Rectangle.Empty;
        if (!IsVisible(i))
        {
            scroll = Math.Clamp(i, 0, Math.Max(0, rows.Count - visible));
            Layout();
        }
        return rows[i].Bounds;
    }

    /// <summary>A number setting's left and right arrow bounds (after <see cref="RowOf"/>).</summary>
    internal (Rectangle Left, Rectangle Right) ArrowsOf(string settingId)
    {
        RowOf(settingId);
        var row = rows.Find(r => r.Setting?.Id == settingId);
        return row?.Left == null ? (Rectangle.Empty, Rectangle.Empty) : (row.Left.bounds, row.Right!.bounds);
    }

    /// <summary>The bounds of a Debug button by its label (after scrolling to it), or empty.</summary>
    internal Rectangle ButtonOf(string label)
    {
        int i = rows.FindIndex(r => r.Act != null && r.Text == label);
        if (i < 0)
            return Rectangle.Empty;
        if (!IsVisible(i))
        {
            scroll = Math.Clamp(i, 0, Math.Max(0, rows.Count - visible));
            Layout();
        }
        return rows[i].Bounds;
    }

    internal Rectangle ResetButton => resetButton;

    internal IEnumerable<string> RowTexts => rows.Select(r => r.Text);

    /// <summary>Cuts a line to fit, with "..." at the end.</summary>
    private static string Fit(string text, SpriteFont font, int maxWidth)
    {
        if (font.MeasureString(text).X <= maxWidth)
            return text;
        while (text.Length > 1 && font.MeasureString(text + "...").X > maxWidth)
            text = text[..^1];
        return text + "...";
    }
}
