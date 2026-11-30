using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModMaster.Core.Imaging;
using StardewModMaster.Core.Story;
using StardewValley;

namespace StardewModMaster.Testing;

/// <summary>
/// Exports a location for offline cutscene previews (test API v4: ExportLocation, and mm_export_map): a JSON grid of
/// walkable tiles, warps, doors and action tiles, and a picture of the map's layers. The picture is vanilla game art,
/// so it is written on this PC only (exports/maps/ in Mod Master's folder), never uploaded or committed.
/// </summary>
internal static class MapExport
{
    private static readonly string[] Layers = { "Back", "Buildings", "Front", "AlwaysFront" };

    public sealed record Exported(string JsonPath, string PicturePath, int Width, int Height, string Json, string PictureError);

    /// <summary>Writes &lt;name&gt;.map.json to <paramref name="jsonDir"/> and &lt;name&gt;.map.png to <paramref name="pictureDir"/>.</summary>
    public static Exported Write(GameLocation location, string name, string jsonDir, string pictureDir)
    {
        if (location?.Map == null)
            throw new ArgumentException("the location has no map to export", nameof(location));
        string slug = Screenshots.Slug(string.IsNullOrWhiteSpace(name) ? location.NameOrUniqueName : name);
        var layer = location.Map.Layers[0];
        int w = layer.LayerWidth, h = layer.LayerHeight;
        var tiles = new MapTile[w, h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                tiles[x, y] = Classify(location, x, y);
        var warps = location.warps.Select(wp => new MapWarp(wp.X, wp.Y, wp.TargetName, wp.TargetX, wp.TargetY)).ToList();
        foreach (var wp in warps.Where(wp => wp.X >= 0 && wp.Y >= 0 && wp.X < w && wp.Y < h))
            tiles[wp.X, wp.Y] |= MapTile.Warp;
        var doors = location.doors.Pairs.Select(d => (d.Key.X, d.Key.Y, d.Value ?? "")).ToList();
        foreach (var d in doors.Where(d => d.X >= 0 && d.Y >= 0 && d.X < w && d.Y < h))
            tiles[d.X, d.Y] |= MapTile.Door;
        var actions = new List<MapAction>();
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                if (location.doesTileHaveProperty(x, y, "Action", "Buildings") is { Length: > 0 } a)
                    actions.Add(new MapAction(x, y, "Action", a));
                if (location.doesTileHaveProperty(x, y, "TouchAction", "Back") is { Length: > 0 } t)
                    actions.Add(new MapAction(x, y, "TouchAction", t));
            }

        Directory.CreateDirectory(jsonDir);
        Directory.CreateDirectory(pictureDir);
        string png = Path.Combine(pictureDir, slug + ".map.png");
        string pictureError = "";
        try
        {
            Png.Save(Picture(location), png);
        }
        catch (Exception e)
        {
            pictureError = e.GetBaseException().Message;
            png = "";
        }
        string json = MapGrid.ToJson(location.NameOrUniqueName, tiles, warps, doors, actions, png);
        string jsonPath = Path.Combine(jsonDir, slug + ".map.json");
        File.WriteAllText(jsonPath, json);
        return new Exported(jsonPath, png, w, h, json, pictureError);
    }

    /// <summary>Walkable for the farmer: passable, and a farmer-sized box there collides with nothing.</summary>
    private static MapTile Classify(GameLocation loc, int x, int y)
    {
        var t = MapTile.Blocked;
        if (loc.isWaterTile(x, y))
            t |= MapTile.Water;
        try
        {
            var box = new Rectangle(x * 64 + 8, y * 64 + 16, 48, 32);
            if (loc.isTilePassable(new xTile.Dimensions.Location(x, y), Game1.viewport) && !loc.isCollidingPosition(box, Game1.viewport, isFarmer: true, 0, glider: false, Game1.player))
                t |= MapTile.Walkable;
        }
        catch
        {
            // off the map's edge
        }
        return t;
    }

    /// <summary>The map's Back, Buildings, Front and AlwaysFront layers at 1 pixel per map pixel (16 a tile), drawn in pieces of at most 4096 pixels.</summary>
    public static PixelImage Picture(GameLocation location)
    {
        var map = location.Map;
        if (location != Game1.currentLocation)
            map.LoadTileSheets(Game1.mapDisplayDevice);
        int w = map.Layers[0].LayerWidth * MapGrid.TileSize, h = map.Layers[0].LayerHeight * MapGrid.TileSize;
        var picture = new PixelImage(w, h);
        int piece = Offscreen.MaxSide;
        for (int py = 0; py < h; py += piece)
            for (int px = 0; px < w; px += piece)
            {
                int pw = Math.Min(piece, w - px), ph = Math.Min(piece, h - py);
                var part = Offscreen.Draw(pw, ph, b =>
                {
                    Game1.mapDisplayDevice.BeginScene(b);
                    foreach (string name in Layers)
                        map.GetLayer(name)?.Draw(Game1.mapDisplayDevice, new xTile.Dimensions.Rectangle(px, py, pw, ph), xTile.Dimensions.Location.Origin, false, 1, -1f);
                    Game1.mapDisplayDevice.EndScene();
                }, Color.Transparent);
                for (int y = 0; y < ph; y++)
                    Array.Copy(part.Pixels, y * pw, picture.Pixels, (py + y) * w + px, pw);
            }
        return picture;
    }
}
