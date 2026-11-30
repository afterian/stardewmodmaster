using System.Text.Json;

namespace StardewModMaster.Core.Story;

/// <summary>What ExportLocation found on one tile.</summary>
[Flags]
public enum MapTile
{
    Blocked = 0,
    Walkable = 1,
    Water = 2,
    Warp = 4,
    Door = 8,
}

/// <summary>A warp out of an exported map.</summary>
public sealed record MapWarp(int X, int Y, string Target, int TargetX, int TargetY);

/// <summary>A tile with an Action or TouchAction property.</summary>
public sealed record MapAction(int X, int Y, string Property, string Value);

/// <summary>
/// The map JSON ExportLocation writes (test API v4): size, a tile grid with one string per row (. walkable, # blocked,
/// ~ water, W warp, D door), warps, doors and action tiles. Game-free, so it's tested without the game.
/// </summary>
public static class MapGrid
{
    public const int TileSize = 16;

    /// <summary>One character per tile: a warp beats a door, a door beats water, water beats walkable.</summary>
    public static char Glyph(MapTile t) =>
        t.HasFlag(MapTile.Warp) ? 'W' : t.HasFlag(MapTile.Door) ? 'D' : t.HasFlag(MapTile.Water) ? '~' : t.HasFlag(MapTile.Walkable) ? '.' : '#';

    /// <summary>The grid rows, top to bottom ([x, y] tiles).</summary>
    public static string[] Encode(MapTile[,] tiles)
    {
        int w = tiles.GetLength(0), h = tiles.GetLength(1);
        var rows = new string[h];
        var row = new char[w];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
                row[x] = Glyph(tiles[x, y]);
            rows[y] = new string(row);
        }
        return rows;
    }

    public static string ToJson(string location, MapTile[,] tiles, IEnumerable<MapWarp> warps, IEnumerable<(int X, int Y, string Target)> doors, IEnumerable<MapAction> actions, string picture) =>
        JsonSerializer.Serialize(new
        {
            location,
            width = tiles.GetLength(0),
            height = tiles.GetLength(1),
            tileSize = TileSize,
            legend = new { walkable = ".", blocked = "#", water = "~", warp = "W", door = "D" },
            grid = Encode(tiles),
            warps = warps.Select(w => new { x = w.X, y = w.Y, target = w.Target, targetX = w.TargetX, targetY = w.TargetY }),
            doors = doors.Select(d => new { x = d.X, y = d.Y, target = d.Target }),
            actions = actions.Select(a => new { x = a.X, y = a.Y, property = a.Property, value = a.Value }),
            picture,
        }, new JsonSerializerOptions { WriteIndented = true });
}
