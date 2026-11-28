using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Monsters;

namespace StardewModMaster.Testing;

/// <summary>How the fight bot plays.</summary>
internal enum BotStyle
{
    /// <summary>Walks out of every danger zone, fights only when it's safe.</summary>
    Dodger,

    /// <summary>Never moves and never swings: takes every attack aimed at it.</summary>
    Statue,

    /// <summary>A so-so player: reacts late, misses some swings (for kill times).</summary>
    Average,
}

/// <summary>
/// Plays a Stardew Baddies boss fight like a person: it walks at the player's real speed with the game's own
/// collisions, and swings the held weapon through the game's tool button. It reads what the boss is doing from
/// the tags Baddies writes on the boss (zone tiles, beat, state), never from Baddies' code. Call <see cref="Tick"/>
/// once per update tick.
/// </summary>
internal sealed class FightBot
{
    public const string KeyZoneTiles = CombatLab.BaddiesId + "/ZoneTiles";
    public const string KeyBeat = CombatLab.BaddiesId + "/Beat";
    public const string KeyZones = CombatLab.BaddiesId + "/Zones";
    public const string KeyZoneSkip = CombatLab.BaddiesId + "/ZoneSkip";

    private readonly BotStyle style;
    private readonly Random random;
    private int reactionLeftMs;
    private int swingCooldownMs;
    private Vector2? goal;
    private readonly Func<IEnumerable<Point>>? dangerSource;

    /// <param name="danger">Where the boss's current attack will hit, from the boss mod itself (the test API's Bot).
    /// Null: read Baddies' ZoneTiles tag.</param>
    public FightBot(BotStyle style, int seed = 1, Func<IEnumerable<Point>>? danger = null)
    {
        this.style = style;
        random = new Random(seed);
        dangerSource = danger;
    }

    /// <summary>The style's name: Dodger, Statue or Average.</summary>
    public string Style => style.ToString();

    /// <summary>The style for a name (any case), or an ArgumentException that lists the valid names.</summary>
    public static BotStyle ParseStyle(string name)
    {
        if (Enum.TryParse(name?.Trim(), ignoreCase: true, out BotStyle style) && Enum.IsDefined(style))
            return style;
        throw new ArgumentException($"Unknown fight bot style '{name}'. Use one of: {string.Join(", ", Enum.GetNames<BotStyle>())}.", nameof(name));
    }

    /// <summary>The danger tiles now: from the boss mod when it gave them, else from Baddies' tags.</summary>
    public HashSet<Point> DangerNow(Monster boss) => dangerSource != null ? new HashSet<Point>(dangerSource() ?? Array.Empty<Point>()) : Danger(boss);

    /// <summary>Attack ids seen starting (in order).</summary>
    public List<string> AttacksSeen { get; } = new();

    /// <summary>Swings made.</summary>
    public int Swings { get; private set; }

    /// <summary>Ticks spent standing in a danger zone.</summary>
    public int TicksInDanger { get; private set; }

    /// <summary>What the bot did last tick (for the play-test log).</summary>
    public string Doing { get; private set; } = "";

    private string lastAttack = "";

    public static string State(Monster boss) => boss.modData.TryGetValue(CombatLab.KeyState, out string? s) ? s : "";

    public static (string Beat, int MsLeft) Beat(Monster boss)
    {
        if (!boss.modData.TryGetValue(KeyBeat, out string? raw) || string.IsNullOrEmpty(raw))
            return ("", 0);
        string[] parts = raw.Split(',');
        return (parts[0], parts.Length > 1 && int.TryParse(parts[1], out int ms) ? ms : 0);
    }

    /// <summary>Every tile the boss's current attack will hit (Baddies' ZoneTiles; older builds: 3x3 around each centre).</summary>
    public static HashSet<Point> Danger(Monster boss)
    {
        var tiles = new HashSet<Point>();
        if (boss.modData.TryGetValue(KeyZoneTiles, out string? raw))
        {
            tiles.UnionWith(ParsePoints(raw));
            return tiles;
        }
        if (State(boss) != "Attacking" || !boss.modData.TryGetValue(KeyZones, out string? centres))
            return tiles;
        foreach (var c in ParsePoints(centres))
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                    tiles.Add(new Point(c.X + dx, c.Y + dy));
        if (boss.modData.TryGetValue(KeyZoneSkip, out string? skip))
            tiles.ExceptWith(ParsePoints(skip));
        return tiles;
    }

    public static IEnumerable<Point> ParsePoints(string raw)
    {
        foreach (string part in raw.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] xy = part.Split(',');
            if (xy.Length >= 2 && int.TryParse(xy[0], out int x) && int.TryParse(xy[1], out int y))
                yield return new Point(x, y);
        }
    }

    /// <summary>The tiles a farmer's feet (bounding box) touch.</summary>
    public static IEnumerable<Point> Feet(Farmer f)
    {
        var box = f.GetBoundingBox();
        for (int x = box.Left / Game1.tileSize; x <= (box.Right - 1) / Game1.tileSize; x++)
            for (int y = box.Top / Game1.tileSize; y <= (box.Bottom - 1) / Game1.tileSize; y++)
                yield return new Point(x, y);
    }

    public static bool InDanger(Farmer f, HashSet<Point> danger) => danger.Count > 0 && Feet(f).Any(danger.Contains);

    public void Tick(Monster boss, int elapsedMs = 16)
    {
        var p = Game1.player;
        var loc = p.currentLocation;
        if (loc == null || boss.Health <= 0)
            return;

        string attack = boss.modData.TryGetValue(CombatLab.KeyAttack, out string? a) ? a : "";
        if (attack.Length > 0 && attack != lastAttack)
            AttacksSeen.Add(attack);
        lastAttack = attack;

        var danger = DangerNow(boss);
        bool inDanger = InDanger(p, danger);
        if (inDanger)
            TicksInDanger++;
        swingCooldownMs = Math.Max(0, swingCooldownMs - elapsedMs);

        if (style == BotStyle.Statue)
        {
            Doing = "standing still";
            return;
        }
        if (p.UsingTool || !p.CanMove)
            return;

        // The average player only notices a new danger zone after a moment.
        if (style == BotStyle.Average && inDanger)
        {
            if (reactionLeftMs == 0 && goal == null)
                reactionLeftMs = 250 + random.Next(300);
            if (reactionLeftMs > 0)
            {
                reactionLeftMs = Math.Max(0, reactionLeftMs - elapsedMs);
                if (reactionLeftMs > 0) { Doing = "hasn't noticed the zone yet"; return; }
            }
        }

        if (inDanger || (goal is { } g && danger.Contains(new Point((int)g.X, (int)g.Y))))
            goal = SafeTile(loc, p, boss, danger);
        if (goal is { } safe && danger.Count > 0 && (inDanger || TileOf(p) != new Point((int)safe.X, (int)safe.Y)))
        {
            Doing = $"dodging to {safe}";
            if (WalkToward(p, loc, safe * Game1.tileSize + new Vector2(32, 32)))
                goal = null;
            return;
        }
        goal = null;

        // Safe: fight when the boss is open, otherwise keep a little distance.
        string state = State(boss);
        var (beat, _) = Beat(boss);
        bool open = state is "Idle" or "Staggered" or "Flinching" || (state == "Attacking" && beat == "Recovery");
        Vector2 bossAt = boss.GetBoundingBox().Center.ToVector2();
        Vector2 me = p.GetBoundingBox().Center.ToVector2();
        float reach = boss.GetBoundingBox().Width / 2f + 56;
        float distance = Vector2.Distance(me, bossAt);
        if (open && danger.Count == 0)
        {
            if (distance > reach)
            {
                Doing = "closing in";
                WalkToward(p, loc, bossAt, stopAt: reach - 8, avoid: danger);
                return;
            }
            Face(p, bossAt - me);
            if (swingCooldownMs == 0)
            {
                Doing = "swinging";
                swingCooldownMs = style == BotStyle.Average ? 450 + random.Next(400) : 350;
                if (style == BotStyle.Average && random.NextDouble() < 0.25)
                    return; // a missed chance
                if (Game1.pressUseToolButton())
                    Swings++;
            }
            return;
        }
        Doing = "waiting at a safe distance";
        if (distance < reach + 64)
            WalkToward(p, loc, me + Vector2.Normalize(me - bossAt + new Vector2(0.01f, 0)) * 64, avoid: danger);
    }

    private static Point TileOf(Farmer p) => p.GetBoundingBox().Center is var c ? new Point(c.X / Game1.tileSize, c.Y / Game1.tileSize) : Point.Zero;

    private static bool Open(GameLocation loc, Point t) =>
        loc.isTileOnMap(t.X, t.Y) && loc.isTilePassable(new Vector2(t.X, t.Y)) && !loc.objects.ContainsKey(new Vector2(t.X, t.Y));

    /// <summary>The nearest walkable tile out of every zone, not on the boss (breadth-first, up to 10 tiles away).</summary>
    private static Vector2? SafeTile(GameLocation loc, Farmer p, Monster boss, HashSet<Point> danger)
    {
        var bossBox = boss.GetBoundingBox();
        var start = TileOf(p);
        var seen = new HashSet<Point> { start };
        var queue = new Queue<(Point Tile, int Steps)>();
        queue.Enqueue((start, 0));
        while (queue.Count > 0)
        {
            var (t, steps) = queue.Dequeue();
            var rect = new Rectangle(t.X * Game1.tileSize, t.Y * Game1.tileSize, Game1.tileSize, Game1.tileSize);
            if (!danger.Contains(t) && !rect.Intersects(bossBox) && Open(loc, t))
                return new Vector2(t.X, t.Y);
            if (steps >= 10)
                continue;
            foreach (var d in new[] { new Point(1, 0), new Point(-1, 0), new Point(0, 1), new Point(0, -1) })
            {
                var n = new Point(t.X + d.X, t.Y + d.Y);
                if (seen.Add(n) && Open(loc, n))
                    queue.Enqueue((n, steps + 1));
            }
        }
        return null;
    }

    /// <summary>One tick of walking toward a point at the player's own speed. True when there.</summary>
    private static bool WalkToward(Farmer p, GameLocation loc, Vector2 target, float stopAt = 6, HashSet<Point>? avoid = null)
    {
        Vector2 me = p.GetBoundingBox().Center.ToVector2();
        Vector2 d = target - me;
        if (d.Length() <= stopAt)
            return true;
        float speed = Math.Max(1f, p.getMovementSpeed());
        Vector2 step = Vector2.Normalize(d) * Math.Min(speed, d.Length());
        Face(p, d);
        foreach (var s in new[] { step, new Vector2(step.X, 0), new Vector2(0, step.Y) })
        {
            if (s == Vector2.Zero)
                continue;
            var box = p.GetBoundingBox();
            box.Offset((int)Math.Round(s.X), (int)Math.Round(s.Y));
            if (loc.isCollidingPosition(box, Game1.viewport, true, 0, false, p))
                continue;
            if (avoid != null && InDangerBox(box, avoid) && !InDanger(p, avoid))
                continue; // don't walk into a zone from outside it
            p.Position += new Vector2((int)Math.Round(s.X), (int)Math.Round(s.Y));
            return false;
        }
        return false;
    }

    private static bool InDangerBox(Rectangle box, HashSet<Point> danger)
    {
        for (int x = box.Left / Game1.tileSize; x <= (box.Right - 1) / Game1.tileSize; x++)
            for (int y = box.Top / Game1.tileSize; y <= (box.Bottom - 1) / Game1.tileSize; y++)
                if (danger.Contains(new Point(x, y)))
                    return true;
        return false;
    }

    private static void Face(Farmer p, Vector2 d)
    {
        if (d == Vector2.Zero)
            return;
        p.FacingDirection = Math.Abs(d.X) > Math.Abs(d.Y) ? (d.X > 0 ? Game1.right : Game1.left) : (d.Y > 0 ? Game1.down : Game1.up);
    }
}
