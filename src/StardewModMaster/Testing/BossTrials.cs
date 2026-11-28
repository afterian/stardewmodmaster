using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModMaster.Core;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Monsters;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;

namespace StardewModMaster.Testing;

/// <summary>
/// The boss trials: Mod Master's testing ground for Stardew Baddies' bosses. For every boss Baddies has, it builds a
/// plan from the boss's data (<see cref="BossTrialPlan"/>) and plays it against the real boss in its real home (a mine
/// boss on its floor, a world boss on its day's spot): every attack hit and dodged, every act's roar, stagger, parts,
/// tricks (tree, lure, snare), rests, the finisher and the kill. Baddies' test hooks (<see cref="IStardewBaddiesApi"/>)
/// force each attack and report its beats and zones; the player's side goes through the game (its damage, buffs,
/// knockback, items, debris). Plays at Normal difficulty, where the boss file's numbers are the real ones.
/// <para>Results: the play-test report, plus boss-trials.txt beside it (one line per trial).</para>
/// </summary>
internal static class BossTrials
{
    public const string ScenarioId = "boss-trials";
    public const string SnareItem = "(O)" + CombatLab.BaddiesId + "_Snare";
    public const string MuddyBuff = CombatLab.BaddiesId + "_Muddy";
    public const string KeyAddOf = CombatLab.BaddiesId + "/AddOf";
    public const string KeyBroken = CombatLab.BaddiesId + "/Broken";
    public const string DizzyBuff = CombatLab.BaddiesId + "_Dizzy";
    public const string KeyZoneSkip = CombatLab.BaddiesId + "/ZoneSkip";
    public const string KeyZones = CombatLab.BaddiesId + "/Zones";
    public const string KeyGrab = CombatLab.BaddiesId + "/Grab";
    public const string KeyDecoyOf = CombatLab.BaddiesId + "/DecoyOf";

    public static IEnumerable<object?> Run(TestContext c)
    {
        if (!CombatLab.BaddiesLoaded(c.Helper))
            c.Skip("Stardew Baddies isn't loaded (run with -Pack)");
        if (!Context.IsMainPlayer)
            c.Skip("the host runs bosses");
        var api = c.Helper.ModRegistry.GetApi<IStardewBaddiesApi>(CombatLab.BaddiesId);
        c.Require("Stardew Baddies offers its test hooks (a version with IStardewBaddiesApi)", api != null);

        var cfg = c.S.Config;
        var saved = new ModConfig();
        saved.CopyFrom(cfg);
        string difficulty = api!.GetDifficulty();
        var summary = new List<string>();
        var filter = (Environment.GetEnvironmentVariable("SMM_SELFTEST_BOSS") ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        try
        {
            cfg.DebugTools = true;
            cfg.BossHealthPercent = cfg.BossDamagePercent = cfg.MonsterHealthPercent = cfg.MonsterDamagePercent = 100;
            cfg.FightReports = cfg.ShowMonsterHealth = true;
            c.Check("Baddies plays at Normal for the trials", api.SetDifficulty("Normal"));

            CombatLab.KeepAlive = true;
            var sheets = new List<BossSheet>();
            foreach (string id in api.GetBossIds().Where(id => filter.Length == 0 || filter.Contains(id, StringComparer.OrdinalIgnoreCase)))
            {
                var parsed = BossSheet.Parse(api.GetBossJson(id) ?? "");
                if (c.Check($"{id}: its data reads", parsed != null))
                    sheets.Add(parsed!);
            }
            // World bosses first, then the mine floors from the top down to floor 120.
            sheets = sheets.OrderBy(s => s.MineLevel > 0 ? 1 : 0).ThenBy(s => s.MineLevel).ThenBy(s => s.Id).ToList();
            c.Require("there are bosses to try", sheets.Count > 0, $"bosses: {string.Join(", ", api.GetBossIds())}; filter: {string.Join(",", filter)}");
            foreach (var sheet in sheets)
            {
                var arena = new BossArena(c, api, sheet, summary);
                foreach (object? step in arena.RunAll())
                    yield return step;
            }
            BossArena.FreePlayer();
            foreach (object? step in c.GoHome())
                yield return step;
        }
        finally
        {
            api.SetDifficulty(difficulty);
            cfg.CopyFrom(saved);
            CombatLab.Observer = null;
            CombatLab.KeepAlive = false;
            WriteSummary(c, summary);
        }
    }

    private static void WriteSummary(TestContext c, List<string> lines)
    {
        try
        {
            string? report = Environment.GetEnvironmentVariable("SMM_SELFTEST_REPORT");
            string dir = !string.IsNullOrEmpty(report) && Path.GetDirectoryName(report) is { Length: > 0 } d ? d : c.Helper.DirectoryPath;
            File.WriteAllLines(Path.Combine(dir, "boss-trials.txt"), new[] { $"Boss trials, {DateTime.Now:yyyy-MM-dd HH:mm:ss} (Normal difficulty)" }.Concat(lines));
        }
        catch (Exception ex)
        {
            c.Log("couldn't write boss-trials.txt: " + ex.Message, LogLevel.Warn);
        }
    }
}

/// <summary>One boss's trials, start to finish.</summary>
internal sealed class BossArena
{
    private const int Tile = Game1.tileSize;

    private readonly TestContext c;
    private readonly IStardewBaddiesApi api;
    private readonly BossSheet b;
    private readonly List<string> summary;
    private Monster boss = null!;
    private GameLocation loc = null!;
    private Vector2 home;
    private int resilience;
    private int tick;
    private readonly HashSet<string> brokenGroups = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> brokenParts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Zone pieces (rays, copies) each attack had with every part whole, for the Fewer trials.</summary>
    private readonly Dictionary<string, int> wholePieces = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Baddies' events, with the tick they were seen.</summary>
    private readonly List<(int Tick, string Text)> events = new();

    /// <summary>Hits the player took: tick, from whom, asked-for damage, health lost.</summary>
    private readonly List<(int Tick, Monster From, int Raw, int Taken)> hits = new();

    private string trial = "";
    private int trialFails, trialChecks;
    private bool waited;

    public BossArena(TestContext c, IStardewBaddiesApi api, BossSheet b, List<string> summary)
    {
        this.c = c;
        this.api = api;
        this.b = b;
        this.summary = summary;
    }

    private Farmer P => Game1.player;

    // ---------------------------------------------------------------- the run

    public IEnumerable<object?> RunAll()
    {
        CombatLab.Observer = (from, raw, taken) => hits.Add((tick, from, raw, taken));
        trial = "setup";
        bool ready = false;
        foreach (object? s in Guard("setup", Arrive(), ok => ready = ok))
            yield return s;
        if (!ready)
        {
            summary.Add($"{b.Id}: couldn't set up the fight, nothing tried");
            yield break;
        }

        var plan = BossTrialPlan.For(b);
        c.Log($"{b.Id}: {plan.Count} trials", LogLevel.Info);
        foreach (var t in plan)
        {
            if (!loc.characters.Contains(boss))
            {
                summary.Add($"{b.Id,-12} {t.Title,-60} SKIP (the boss is gone)");
                continue;
            }
            trial = t.Title;
            trialFails = trialChecks = 0;
            c.Step($"{b.Id}: {t.Title}");
            foreach (object? s in Guard(t.Title, Play(t), _ => { }))
                yield return s;
            summary.Add($"{b.Id,-12} {t.Title,-60} {(trialFails == 0 && trialChecks > 0 ? "PASS" : trialChecks == 0 ? "----" : "FAIL")} ({trialChecks - trialFails}/{trialChecks})");
            if (t.Kind != TrialKind.Death && loc.characters.Contains(boss))
            {
                api.SetFrozen(boss, true);
                yield return c.Show($"{b.ShortName}: {t.Title}", pauseTicks: 20);
            }
        }
        FreePlayer();
    }

    /// <summary>Clears what a fight leaves on the player (frozen, grabbed, dizzy, slowed) so warps go through.</summary>
    public static void FreePlayer()
    {
        var p = Game1.player;
        p.freezePause = 0;
        p.CanMove = true;
        p.Halt();
        p.buffs.Remove(BossTrials.MuddyBuff);
        p.buffs.Remove(BossTrials.DizzyBuff);
        p.health = p.maxHealth;
    }

    /// <summary>Runs a trial; an exception or a failed Require ends that trial only (recorded), not the boss's run.</summary>
    private IEnumerable<object?> Guard(string name, IEnumerable<object?> steps, Action<bool> done)
    {
        var e = steps.GetEnumerator();
        bool ok = true;
        while (true)
        {
            object? current;
            try
            {
                if (!e.MoveNext())
                    break;
                current = e.Current;
            }
            catch (ScenarioAbort)
            {
                ok = false;
                break;
            }
            catch (ScenarioSkip ex)
            {
                c.Log($"{name}: skipped, {ex.Message}", LogLevel.Info);
                break;
            }
            catch (Exception ex)
            {
                Check("runs without an error", false, ex.ToString());
                ok = false;
                break;
            }
            yield return current;
        }
        done(ok && trialFails == 0);
    }

    private IEnumerable<object?> Play(Trial t) => t.Kind switch
    {
        TrialKind.Wake => Wake(),
        TrialKind.Gating => Gating(t.Phase),
        TrialKind.Hit => Attack(t.Phase, t.Attack!, dodge: false, forced: true),
        TrialKind.Dodge => Attack(t.Phase, t.Attack!, dodge: true, forced: true),
        TrialKind.Weakened or TrialKind.NoSummon => Attack(t.Phase, t.Attack!, dodge: false, forced: true),
        TrialKind.Finisher => Finisher(t.Phase, t.Attack!),
        TrialKind.Stagger => Stagger(t.Phase),
        TrialKind.StuckTree => StuckTree(t.Phase, t.Attack!),
        TrialKind.Lure => Lure(t.Phase, kit: false),
        TrialKind.LureKit => Lure(t.Phase, kit: true),
        TrialKind.Snare => Snare(t.Phase),
        TrialKind.PhaseChange => PhaseChange(t.Phase),
        TrialKind.Rest => Rest(t.Phase),
        TrialKind.PartBreak when t.Attack == BossTrialPlan.Stranded => PartBreakStranded(t.Phase, t.Part!),
        TrialKind.PartBreak => PartBreak(t.Phase, t.Attack!, t.Part!),
        TrialKind.Tide => Tide(),
        TrialKind.Fewer => Fewer(t.Phase, t.Attack!, t.Part!),
        TrialKind.Death => Death(t.Phase),
        _ => Array.Empty<object?>(),
    };

    // ---------------------------------------------------------------- checks and waiting

    private bool Check(string name, bool passed, string detail = "")
    {
        trialChecks++;
        if (!passed)
            trialFails++;
        return c.Check($"{b.Id}: {trial}: {name}", passed, detail);
    }

    private void Require(string name, bool passed, string detail = "")
    {
        if (!Check(name, passed, detail))
            throw new ScenarioAbort(name);
    }

    private bool Near(double expected, double actual, double tolerance = 0.01) => Math.Abs(expected - actual) <= tolerance;

    /// <summary>One game tick: keeps the player alive and the clock still, and collects Baddies' events.</summary>
    private object? Tick()
    {
        tick++;
        Game1.gameTimeInterval = 0;
        if (P.health < P.maxHealth * 3 / 4)
            P.health = P.maxHealth;
        P.Stamina = P.MaxStamina;
        Drain();
        return Wait.Ticks(1);
    }

    /// <summary>Collects Baddies' events so far (they arrive during the game's update, after the last tick's look).</summary>
    private void Drain()
    {
        if (boss == null)
            return;
        foreach (string e in api.TakeEvents(boss))
        {
            events.Add((tick, e));
            c.Log($"  {e}");
        }
    }

    /// <summary>Waits until the condition holds (sets <see cref="waited"/>), at most <paramref name="maxTicks"/>.</summary>
    private IEnumerable<object?> Until(Func<bool> condition, int maxTicks, Action? eachTick = null)
    {
        waited = condition();
        for (int i = 0; i < maxTicks && !waited; i++)
        {
            eachTick?.Invoke();
            yield return Tick();
            waited = condition();
        }
    }

    private IEnumerable<object?> Ticks(int n, Action? eachTick = null)
    {
        for (int i = 0; i < n; i++)
        {
            eachTick?.Invoke();
            yield return Tick();
        }
    }

    private int Mark { get { Drain(); return events.Count; } }

    private IEnumerable<string> Since(int mark)
    {
        Drain();
        return events.Skip(mark).Select(e => e.Text).ToList();
    }

    private bool SeenSince(int mark, string prefix) => Since(mark).Any(e => e.StartsWith(prefix, StringComparison.Ordinal));

    private string State => api.GetState(boss);

    private string Beat => api.GetBeat(boss);

    private static int Ms(double ms) => (int)Math.Ceiling(ms / 1000.0 * 60);

    // ---------------------------------------------------------------- positions

    private Point BossTile => new((int)(boss.getStandingPosition().X / Tile), (int)(boss.getStandingPosition().Y / Tile));

    private Point PlayerTile => P.TilePoint;

    private static double Dist(Point a, Point b2) => Math.Sqrt((a.X - b2.X) * (a.X - b2.X) + (a.Y - b2.Y) * (a.Y - b2.Y));

    private void Stand(Point tile, int facing = Game1.left)
    {
        P.Position = new Vector2(tile.X, tile.Y) * Tile;
        P.FacingDirection = facing;
        P.Halt();
        P.xVelocity = P.yVelocity = 0;
    }

    /// <summary>A tile this many tiles to the right of the boss (the player's usual starting spot), or left if off the map.</summary>
    private Point Beside(int tiles)
    {
        var t = new Point(BossTile.X + tiles, BossTile.Y);
        return loc.isTileOnMap(new Vector2(t.X, t.Y)) ? t : new Point(BossTile.X - tiles, BossTile.Y);
    }

    private List<Point> ZoneTiles() => api.GetZoneTiles(boss).Select(s => s.Split(',')).Where(p => p.Length == 2)
        .Select(p => new Point(int.Parse(p[0]), int.Parse(p[1]))).ToList();

    /// <summary>Tiles inside the zone that are safe (glowing rings, rocks' shadows), as Baddies shares them.</summary>
    private List<Point> SkipTiles() => (boss.modData.TryGetValue(BossTrials.KeyZoneSkip, out string? raw) ? raw : "")
        .Split(';', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Split(',')).Where(p => p.Length == 2)
        .Select(p => new Point(int.Parse(p[0]), int.Parse(p[1]))).ToList();

    /// <summary>How many pieces the zone has now: rays count by tiles (each ray is a line), copies by their centres.</summary>
    private int Pieces(AttackSheet a) => a.Zone.Shape.Equals("Rays", StringComparison.OrdinalIgnoreCase) ? ZoneTiles().Count
        : (boss.modData.TryGetValue(BossTrials.KeyZones, out string? raw) ? raw : "").Split(';', StringSplitOptions.RemoveEmptyEntries).Length;

    /// <summary>The way to face to look at a point.</summary>
    private int FacingToward(Vector2 to)
    {
        Vector2 d = to - P.getStandingPosition();
        return Math.Abs(d.X) >= Math.Abs(d.Y) ? (d.X > 0 ? Game1.right : Game1.left) : (d.Y > 0 ? Game1.down : Game1.up);
    }

    private static int Opposite(int facing) => (facing + 2) % 4;

    /// <summary>For a stare: the way that looks at it (at the eyes, or at the copy behind you for a stare from behind).</summary>
    private int LookingAtGaze(AttackSheet a)
    {
        Vector2 eyes = boss.getStandingPosition() + new Vector2(0, -32);
        Vector2 me = P.getStandingPosition();
        return a.GazeFromBehind ? FacingToward(me + (me - eyes)) : FacingToward(eyes);
    }

    private bool Walkable(Point t) => loc.isTileOnMap(new Vector2(t.X, t.Y)) && !loc.isWaterTile(t.X, t.Y) && loc.isTilePassable(new Vector2(t.X, t.Y));

    /// <summary>
    /// A zone tile clear of the boss's body (contact), preferring where the player already is. For a pull, one whose way
    /// in to the boss passes no safe tile (a pulled player who drifts onto a safe ring stops there).
    /// </summary>
    private Point InsideSpot(List<Point> zone, bool pulled = false)
    {
        double clear = b.BodyRadiusTiles + 1;
        var skip = pulled ? SkipTiles() : new List<Point>();
        bool ClearWay(Point z)
        {
            for (double f = 0; f <= 1; f += 0.1)
            {
                var on = new Point((int)Math.Round(z.X + (BossTile.X - z.X) * f), (int)Math.Round(z.Y + (BossTile.Y - z.Y) * f));
                if (skip.Any(k => Math.Abs(k.X - on.X) <= 1 && Math.Abs(k.Y - on.Y) <= 1))
                    return false;
            }
            return true;
        }
        var ok = zone.Where(z => Dist(z, BossTile) >= clear && (!pulled || ClearWay(z))).ToList();
        if (ok.Contains(PlayerTile))
            return PlayerTile;
        var pick = ok.OrderByDescending(Walkable).ThenBy(z => Math.Abs(Dist(z, BossTile) - (clear + 1))).FirstOrDefault();
        return ok.Count > 0 ? pick : zone.OrderByDescending(z => Dist(z, BossTile)).First();
    }

    /// <summary>A safe tile inside the zone (a glowing ring, a rock's shadow), clear of the boss's body, or null.</summary>
    private Point? SafeTileInZone()
    {
        double fromBody = b.BodyRadiusTiles + 1.5;
        var skip = SkipTiles();
        return skip.Where(t => Dist(t, BossTile) >= fromBody).OrderByDescending(Walkable)
            .ThenByDescending(t => skip.Count(k => Math.Abs(k.X - t.X) <= 1 && Math.Abs(k.Y - t.Y) <= 1)).ThenBy(t => Dist(t, PlayerTile))
            .Cast<Point?>().FirstOrDefault();
    }

    /// <summary>The nearest tile out of the zone (and out of a charge's way), clear of the boss's body.</summary>
    private Point SafeSpot(List<Point> zone, bool dash)
    {
        double fromZone = dash ? b.BodyRadiusTiles + 1.5 : 2;
        double fromBody = b.BodyRadiusTiles + 2.5;
        Point me = PlayerTile;
        Point best = me;
        double bestScore = double.MaxValue;
        for (int dy = -16; dy <= 16; dy++)
            for (int dx = -16; dx <= 16; dx++)
            {
                var t = new Point(BossTile.X + dx, BossTile.Y + dy);
                if (!loc.isTileOnMap(new Vector2(t.X, t.Y)) || Dist(t, BossTile) < fromBody)
                    continue;
                if (zone.Count > 0 && zone.Min(z => Dist(z, t)) < fromZone)
                    continue;
                double score = Dist(t, me) + (Walkable(t) ? 0 : 6);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = t;
                }
            }
        return best;
    }

    // ---------------------------------------------------------------- boss handling

    private void ClearStrays()
    {
        foreach (var m in loc.characters.OfType<Monster>().Where(m => m != boss && !m.modData.ContainsKey(CombatLab.KeyBoss) && !m.modData.ContainsKey(BossTrials.KeyAddOf)
                     && !m.modData.ContainsKey(BossTrials.KeyDecoyOf)).ToList())
            loc.characters.Remove(m);
    }

    private void ClearAdds()
    {
        foreach (var m in loc.characters.OfType<Monster>().Where(m => m.modData.TryGetValue(BossTrials.KeyAddOf, out string? of) && of == b.Id).ToList())
            loc.characters.Remove(m);
    }

    private int HealthAt(double fraction) => Math.Clamp((int)Math.Floor(boss.MaxHealth * fraction), 1, boss.MaxHealth);

    /// <summary>Hits the boss as a weapon swing does (the game's damageMonster), without crits. Returns the health it lost.</summary>
    private int HitBoss(int damage)
    {
        // The game ignores a swing with a wall between player and monster, so swing from on top of it.
        Vector2 at = P.Position;
        int facing = P.FacingDirection;
        P.Position = boss.Position;
        boss.setInvincibleCountdown(0);
        int before = boss.Health;
        try
        {
            loc.damageMonster(boss.GetBoundingBox(), damage, damage, false, 0f, 0, 0f, 1f, false, P);
        }
        finally
        {
            P.Position = at;
            P.FacingDirection = facing;
        }
        return before - boss.Health;
    }

    /// <summary>What a hit of 20 should take off at a damage multiplier, after the slime's resilience.</summary>
    private int Expected20(double mult) => Math.Max(1, (int)Math.Round(20 * mult) - resilience);

    /// <summary>
    /// Between trials: the boss idle, frozen and calm on its spot at a safe health for the phase, no adds or marks
    /// around, the player healed and clean.
    /// </summary>
    private IEnumerable<object?> Reset(int phase, double? health = null)
    {
        api.SetCalm(boss, true);
        if (b.Tide != null)
            api.SetTidePaused(boss, true);
        if (State != "Idle" && State != "Asleep")
        {
            api.SetFrozen(boss, false);
            foreach (object? s in Until(() => State == "Idle", 900))
                yield return s;
            Check("the boss settles down between trials", waited, $"state {State}");
        }
        api.SetFrozen(boss, true);
        boss.Position = home;
        boss.Health = HealthAt(health ?? b.WorkingHealth(phase));
        api.ResetPoise(boss);
        api.ClearGroundMarks(boss);
        ClearAdds();
        ClearStrays();
        P.health = P.maxHealth;
        P.buffs.Remove(BossTrials.MuddyBuff);
        P.buffs.Remove(BossTrials.DizzyBuff);
        P.freezePause = 0;
        P.CanMove = true;
        P.temporarilyInvincible = false;
        P.temporaryInvincibilityTimer = 0;
        c.CloseMenu();
        Game1.hudMessages.Clear();
        yield return Tick();
        hits.Clear();
        events.Clear();
    }

    private void Go(bool calm)
    {
        api.SetCalm(boss, calm);
        api.SetFrozen(boss, false);
    }

    private void Vulnerable()
    {
        P.temporarilyInvincible = false;
        P.temporaryInvincibilityTimer = 0;
    }

    // ---------------------------------------------------------------- setup

    private IEnumerable<object?> Arrive()
    {
        if (b.MineLevel > 0)
        {
            c.Step($"{b.Id}: go to mine floor {b.MineLevel} with the boss reset and the chest restocked");
            api.ResetKill(b.Id);
            P.chestConsumedMineLevels.Remove(b.MineLevel);
            c.CloseMenu();
            Game1.enterMine(b.MineLevel);
            foreach (object? s in Until(() => Game1.currentLocation is MineShaft m && m.mineLevel == b.MineLevel && !Game1.isWarping && !Game1.globalFade && FindBoss() != null, 900))
                yield return s;
            Require($"{b.ShortName} is on mine floor {b.MineLevel}", waited, $"location {Game1.currentLocation?.NameOrUniqueName}");
            loc = Game1.currentLocation!;
            boss = FindBoss()!;
            api.SetFrozen(boss, true);
            api.SetCalm(boss, true);
            Check("the floor's treasure chest is sealed while it lives", !loc.objects.Values.Any(o => o is Chest { playerChest.Value: false }),
                string.Join(", ", loc.objects.Values.OfType<Chest>().Select(ch => ch.TileLocation.ToString())));
        }
        else
        {
            c.Step($"{b.Id}: bring it out as on its day");
            boss = (b.World != null ? api.SpawnWorldBoss(b.Id) : api.SpawnBoss(b.Id, Game1.getLocationFromName("Forest"), 60, 60))!;
            Require($"{b.ShortName} is out", boss != null);
            loc = boss.currentLocation ?? Game1.getLocationFromName(b.World?.Location ?? "Forest");
            Require("it's in a location", loc != null && loc.characters.Contains(boss), $"location {loc?.NameOrUniqueName}");
            api.SetFrozen(boss, true);
            api.SetCalm(boss, true);
            var tile = BossTile;
            foreach (object? s in c.Visit(loc!, new Vector2(tile.X, tile.Y), new Vector2(tile.X + (int)b.WakeRangeTiles + 5, tile.Y)))
                yield return s;
            Require($"arrived in {loc!.NameOrUniqueName}", Game1.currentLocation == loc);
        }
        home = boss.Position;
        if (b.Tide != null)
            api.SetTidePaused(boss, true);
        Check("Baddies runs it on this game", api.IsControlled(boss));
        Check("its health is the boss file's (Normal, one player)", boss.MaxHealth == b.Health, $"{boss.MaxHealth} vs {b.Health}");
        ClearStrays();
        yield return Tick();
    }

    private Monster? FindBoss() => Game1.currentLocation?.characters.OfType<Monster>()
        .FirstOrDefault(m => m.modData.TryGetValue(CombatLab.KeyBoss, out string? id) && id.Equals(b.Id, StringComparison.OrdinalIgnoreCase) && m.Health > 0);

    // ---------------------------------------------------------------- trials

    private IEnumerable<object?> Wake()
    {
        Monster main = boss;
        Monster? copy = null;
        if (State != "Asleep")
        {
            // A mine boss can wake the moment you arrive; a fresh one away from the player plays this trial instead.
            c.Log($"{b.Id} was already {State}; waking a fresh one instead", LogLevel.Info);
            var spot = CopySpot();
            copy = api.SpawnBoss(b.Id, loc, spot.X, spot.Y);
            Require("a fresh one spawns asleep", copy != null && api.GetState(copy) == "Asleep");
            boss = copy!;
        }
        try
        {
            api.SetCalm(boss, true);
            api.SetFrozen(boss, false);
            Stand(Beside((int)b.WakeRangeTiles + 4));
            foreach (object? s in Ticks(60))
                yield return s;
            Check("it sleeps while nobody's close", State == "Asleep", State);
            Check("asleep, it doesn't hurt to touch", boss.DamageToFarmer == 0, $"contact damage {boss.DamageToFarmer}");
            int mark = Mark;
            Stand(Beside(Math.Max(2, (int)b.WakeRangeTiles - 1)));
            foreach (object? s in Until(() => State == "Waking", 20))
                yield return s;
            Check($"walking within {b.WakeRangeTiles} tiles wakes it", waited, State);
            Check("it can't be hurt while it gets up", Near(0, api.GetDamageTakenMultiplier(boss)), $"x{api.GetDamageTakenMultiplier(boss)}");
            foreach (object? s in Until(() => State == "Idle", Ms(b.WakeMs) + 60))
                yield return s;
            Check($"it's up after about {b.WakeMs} ms", waited && SeenSince(mark, "woke"), State);

            // Contact damage: stand on it.
            hits.Clear();
            int start = tick;
            P.Position = boss.Position;
            foreach (object? s in Until(() => hits.Any(h => h.From == boss && h.Raw == b.ContactDamage), 120, () => { Vulnerable(); P.Position = boss.Position; }))
                yield return s;
            Check($"awake, touching it hurts ({b.ContactDamage})", waited,
                $"hits: {string.Join(", ", hits.Select(h => $"{h.From.Name} {h.Raw}->{h.Taken}"))}; contact damage now {boss.DamageToFarmer}");
            Stand(Beside(8));

            // How much a hit of 20 takes off while it's open to normal damage (the slime's resilience).
            api.SetFrozen(boss, true);
            api.ResetPoise(boss);
            double idleMult = api.GetDamageTakenMultiplier(boss); // below 1 at a tide boss's high tide
            int lost = HitBoss(20);
            resilience = Math.Max(0, (int)Math.Round(20 * idleMult) - lost);
            Check("a hit while it's idle lands", lost > 0, $"lost {lost}");
            api.ResetPoise(boss);
        }
        finally
        {
            if (copy != null)
            {
                loc.characters.Remove(copy);
                boss = main;
            }
        }
        if (copy != null)
        {
            foreach (object? s in Ticks(5))
                yield return s;
            loc.debris.Clear();
            // The main boss: wake it the same way, so the rest starts from an awake boss.
            Go(calm: true);
            Stand(Beside(3));
            foreach (object? s in Until(() => State == "Idle", Ms(b.WakeMs) + 120))
                yield return s;
            Check("the boss itself is awake too", waited, State);
        }
    }

    /// <summary>Open ground for a second, sleeping copy: far from the boss (it mustn't wake), with room to walk up to it.</summary>
    private Point CopySpot()
    {
        Point from = BossTile, best = Beside(-(int)b.WakeRangeTiles - 8);
        double bestScore = double.MinValue;
        double need = b.WakeRangeTiles + 6;
        for (int dy = -30; dy <= 30; dy++)
            for (int dx = -30; dx <= 30; dx++)
            {
                var t = new Point(from.X + dx, from.Y + dy);
                if (!Walkable(t))
                    continue;
                int open = 0;
                for (int oy = -1; oy <= 1; oy++)
                    for (int ox = -2; ox <= 2; ox++)
                        if (Walkable(new Point(t.X + ox, t.Y + oy)))
                            open++;
                double d = Dist(t, from);
                double score = Math.Min(d, need) * 10 + open - (d > need ? (d - need) : 0);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = t;
                }
            }
        return best;
    }

    private IEnumerable<object?> Gating(int phase)
    {
        foreach (object? s in Reset(phase))
            yield return s;
        Check($"it's in act {phase + 1}", api.GetPhase(boss) == phase, $"phase {api.GetPhase(boss)}");
        var conditions = api.GetConditions(boss);
        foreach (var (id, expected) in BossTrialPlan.Expected(b, phase, brokenGroups, conditions))
            Check($"{id} {(expected ? "can" : "can't")} come now{(conditions.Length > 0 ? $" ({string.Join(", ", conditions)})" : "")}", api.IsAttackAvailable(boss, id) == expected);
    }

    private IEnumerable<object?> PhaseChange(int phase)
    {
        var def = b.PhasesInOrder[phase - 1];
        foreach (object? s in Reset(phase - 1))
            yield return s;
        Stand(Beside(10));
        boss.Health = HealthAt(def.AtHealth - Math.Min(0.02, (def.AtHealth - b.PhaseBottom(phase)) / 2));
        int mark = Mark;
        Go(calm: false);
        foreach (object? s in Until(() => SeenSince(mark, $"phase:{phase}"), 120))
            yield return s;
        api.SetCalm(boss, true);
        Require($"below {def.AtHealth:P0} health it roars into act {phase + 1}", waited, string.Join(" | ", Since(mark)));
        Check("it's roaring", State == "Roaring", State);
        Check("it can't be hurt while it roars", Near(0, api.GetDamageTakenMultiplier(boss)));
        Check("a hit during the roar does nothing", HitBoss(20) == 0);
        api.ResetPoise(boss);
        string message = string.IsNullOrWhiteSpace(def.Message) ? $"{b.Name} is furious!" : string.Format(def.Message, b.ShortName);
        foreach (object? s in Ticks(10))
            yield return s;
        Check($"the message says \"{message}\"", Game1.hudMessages.Any(m => m.message == message), string.Join(" | ", Game1.hudMessages.Select(m => m.message)));
        Check($"{def.Adds} add(s) join", api.GetAddCount(boss) == def.Adds, $"{api.GetAddCount(boss)} adds");
        foreach (object? s in Until(() => State == "Idle", Ms(def.Roar.WindupMs + def.Roar.TrackMs + def.Roar.HoldMs * 1.0 + def.Roar.StrikeMs + def.Roar.RecoveryMs) + 120))
            yield return s;
        Check("the roar ends", waited, State);
        Check($"it's in act {phase + 1}", api.GetPhase(boss) == phase, $"phase {api.GetPhase(boss)}");
        api.SetFrozen(boss, true);
        ClearAdds();
    }

    /// <summary>
    /// One attack and its follow-ups. Hit: the player stands in the locked zone and takes the strike. Dodge: the player
    /// steps out once it locks (or onto a safe tile inside it, or looks away from a stare) and isn't touched. Forced:
    /// Baddies' hook picks the attack; otherwise the boss must pick it.
    /// </summary>
    private IEnumerable<object?> Attack(int phase, string attackId, bool dodge, bool forced, double? health = null)
    {
        var first = b.Attack(attackId);
        Require($"{attackId} is in the boss file", first != null);
        foreach (object? s in Reset(phase, health))
            yield return s;
        Stand(Beside(4));
        int addsBefore = api.GetAddCount(boss);
        if (forced)
            Require("Baddies takes the forced attack", api.ForceNextAttack(boss, attackId));
        Go(calm: false);

        var chain = b.Chain(first!);
        for (int i = 0; i < chain.Count; i++)
        {
            var a = chain[i];
            int mark = Mark;
            foreach (object? s in Until(() => api.GetAttack(boss) == a.Id, i == 0 ? 240 : Ms(chain[i - 1].RecoveryMs * 1.5 + b.GapMs) + 60, Vulnerable))
                yield return s;
            if (i == 0)
            {
                api.SetCalm(boss, true);
                Require(forced ? $"it starts {a.Id}" : $"it picks {a.Id} on its own", waited, $"attack '{api.GetAttack(boss)}', state {State}; {string.Join(" | ", Since(mark))}");
            }
            else
                Require($"{chain[i - 1].Id} goes straight into {a.Id}", waited, $"attack '{api.GetAttack(boss)}', state {State}");

            if (a.Shielded && Beat == "Windup")
            {
                api.ResetPoise(boss);
                Check("hits glance off its shield before the strike", HitBoss(20) == 0, $"x{api.GetDamageTakenMultiplier(boss)}");
                api.ResetPoise(boss);
            }

            // The zone is set when it locks (tracking zones follow the player until then).
            foreach (object? s in Until(() => !a.Zone.Tracks && !a.HasSafeTiles && a.Pull <= 0 || Beat is "Hold" or "Strike" or "Recovery", Ms(a.WindupMs + a.TrackMs * 1.0) + 30))
                yield return s;
            var zone = ZoneTiles();
            Require("it has a danger zone", zone.Count > 0, $"beat {Beat}");

            // Where to stand, and which way to look.
            Point spot;
            bool onSafeTile = false;
            if (dodge && a.HasSafeTiles && SafeTileInZone() is { } safeTile)
            {
                spot = safeTile;
                onSafeTile = true;
            }
            else if (dodge && !a.Gaze)
                spot = SafeSpot(zone, a.Dash);
            else
                spot = InsideSpot(zone, pulled: a.Pull > 0);
            Stand(spot, P.FacingDirection);
            bool inZone = zone.Contains(spot);
            if (a.Gaze)
                P.FacingDirection = dodge ? Opposite(LookingAtGaze(a)) : LookingAtGaze(a);
            int facing = P.FacingDirection;
            if (!dodge || a.Gaze)
                Check("the player stands in its zone", inZone, $"tile {spot}, zone {zone.Count} tiles");
            if (onSafeTile)
                Check($"the player stands on a safe tile inside it ({(a.SafeSpots > 0 ? "a glowing ring" : "behind a rock")})", !inZone);
            if (a.OpenDuringHold && Beat == "Hold")
                Check($"it's open while it holds (x{a.RecoveryDamageTaken})", Near(a.RecoveryDamageTaken, api.GetDamageTakenMultiplier(boss)), $"x{api.GetDamageTakenMultiplier(boss)}");

            // A pull drags the player in over the hold, so the player isn't put back each tick (except on a safe tile).
            bool pulledIn = a.Pull > 0 && !onSafeTile && !dodge;
            double pullFrom = Vector2.Distance(P.getStandingPosition(), boss.getStandingPosition());
            bool sawDive = false;
            int strikeMark = Mark;
            int hitMark = hits.Count;
            Vector2 bossBeforeStrike = boss.Position;
            int attackTicks = Ms(a.WindupMs + a.TrackMs * 1.5 + Math.Max(a.HoldMs * 1.5, 2000) + a.StrikeMs) + 60;
            foreach (object? s in Until(() => SeenSince(strikeMark, $"strike:{a.Id}:"), attackTicks, () =>
                     {
                         Vulnerable();
                         if (!pulledIn)
                             Stand(spot, facing);
                         else
                             P.FacingDirection = facing;
                         if (a.Dive && Beat == "Hold" && !sawDive)
                         {
                             sawDive = true;
                             Check("under water, it can't be hit", Near(0, api.GetDamageTakenMultiplier(boss)), $"x{api.GetDamageTakenMultiplier(boss)}");
                         }
                         bossBeforeStrike = boss.Position;
                     }))
                yield return s;
            Require($"{a.Id} strikes", waited, $"beat {Beat}, state {State}; {string.Join(" | ", Since(mark))}");
            var strike = StrikeEvent.Parse(Since(strikeMark).First(e => e.StartsWith($"strike:{a.Id}:")))!;
            Vector2 bossAtStrike = boss.getStandingPosition();
            Vector2 playerAtStrike = P.getStandingPosition();
            Vector2 bossPosAtStrike = boss.Position;
            if (pulledIn)
            {
                double pulledTo = Vector2.Distance(playerAtStrike, bossAtStrike);
                Check("the hold pulls the player in", pullFrom - pulledTo >= Tile * 0.5, $"{pullFrom / Tile:0.0} -> {pulledTo / Tile:0.0} tiles from it");
            }
            yield return Tick();
            if (a.FewerWith != null && !wholePieces.ContainsKey(a.Id) && brokenParts.Count == 0)
                wholePieces[a.Id] = Pieces(a);
            bool weakened = a.WeakenedWithout != null && brokenGroups.Contains(a.WeakenedWithout);
            int damage = a.NormalDamage(weakened);
            var struck = hits.Skip(hitMark).Where(h => h.From == boss && h.Raw == damage && damage > 0).ToList();

            if (dodge)
            {
                string how = a.Gaze ? "looked away" : onSafeTile ? "stood on a safe tile" : "stepped out";
                Check($"it misses a player who {how}", strike.Hit == 0, $"hit {strike.Hit}, player at {spot}");
                Check("no damage from the strike", struck.Count == 0, string.Join(", ", struck.Select(h => $"{h.Raw}->{h.Taken}")));
                Check("no slow", !P.buffs.IsApplied(BossTrials.MuddyBuff));
                if (a.Gaze)
                    Check("not frozen or dizzy", !P.buffs.IsApplied(BossTrials.DizzyBuff) && P.freezePause <= 0, $"freeze {P.freezePause} ms");
                if (a.Grab)
                    Check("nobody's grabbed", !SeenSince(strikeMark, "grab"));
            }
            else
            {
                Check(a.Gaze ? "it catches the player looking at it" : "it hits the player in its zone", strike.Hit >= 1, $"hit {strike.Hit}, {strike.Tiles} tiles");
                if (damage > 0)
                {
                    Check($"it deals {damage}{(weakened ? " (weakened)" : "")}", strike.Damage == damage, $"Baddies says {strike.Damage}");
                    Check("the player loses health", struck.Any(h => h.Taken > 0),
                        $"hits: {string.Join(", ", hits.Skip(hitMark).Select(h => $"{h.From.Name} {h.Raw}->{h.Taken}"))}");
                }
                if (a.Gaze)
                {
                    Check($"the stare freezes the player (about {a.FreezeMs} ms)", P.freezePause > 0, $"freeze {P.freezePause} ms");
                    Check("then they're dizzy", P.buffs.IsApplied(BossTrials.DizzyBuff));
                    P.freezePause = 0;
                }
                if (a.Grab)
                {
                    Check("it grabs the player", SeenSince(strikeMark, "grab"), string.Join(" | ", Since(strikeMark)));
                    Check("grabbed, the player can't move", P.freezePause > 0, $"freeze {P.freezePause} ms");
                }
                Check(a.SlowsIn(phase) ? $"it slows the player ({a.SlowMs} ms)" : "it doesn't slow", P.buffs.IsApplied(BossTrials.MuddyBuff) == a.SlowsIn(phase));
                if (a.Pushes)
                {
                    double before = Vector2.Distance(playerAtStrike, bossAtStrike);
                    foreach (object? s in Ticks(15))
                        yield return s;
                    double after = Vector2.Distance(P.getStandingPosition(), bossAtStrike);
                    Check("it pushes the player away", after - before >= Tile * 0.3, $"{before / Tile:0.0} -> {after / Tile:0.0} tiles from where it struck");
                }
                if (a.SummonAdds > 0)
                {
                    bool summons = a.SummonNeedsPart == null || !brokenParts.Contains(a.SummonNeedsPart);
                    foreach (object? s in Ticks(5))
                        yield return s;
                    int added = api.GetAddCount(boss) - addsBefore;
                    Check(summons ? $"it calls {a.SummonAdds} add(s)" : $"without the {a.SummonNeedsPart} it calls nobody",
                        summons ? added == Math.Min(a.SummonAdds, Math.Max(0, 3 - addsBefore)) : added == 0, $"{added} new adds");
                }
            }
            if (a.Teleport > 0 || a.MoveToZone)
            {
                double moved = Vector2.Distance(boss.Position, bossBeforeStrike) / Tile;
                Check(a.Teleport > 0 ? "it blinks away at the strike" : "it moves to its zone at the strike", moved >= 1, $"moved {moved:0.0} tiles");
            }
            if (a.Decoys > 0)
            {
                int copies = loc.characters.Count(m => m.modData.TryGetValue(BossTrials.KeyDecoyOf, out string? of) && of == b.Id);
                Check($"{a.Decoys} copies of it appear", copies == a.Decoys, $"{copies} copies");
            }
            if (a.Patches > 0)
            {
                var patches = Since(mark).Where(e => e.StartsWith("patch:")).Select(e => e.Split(':')[1].Split(',')).Select(p => new Point(int.Parse(p[0]), int.Parse(p[1]))).ToList();
                Check($"it leaves {a.Patches} mud patches", patches.Count == a.Patches, $"{patches.Count}");
                if (patches.Count > 0)
                {
                    P.buffs.Remove(BossTrials.MuddyBuff);
                    var patch = patches.OrderBy(p => Dist(p, PlayerTile)).First();
                    foreach (object? s in Until(() => P.buffs.IsApplied(BossTrials.MuddyBuff), 30, () => Stand(patch, P.FacingDirection)))
                        yield return s;
                    Check("standing in a patch slows", waited);
                }
            }
            if (a.Dash)
            {
                Check("the charge's lane is clear (no tree in the way)", strike.Stuck == "", $"stuck at {strike.Stuck}");
                foreach (object? s in Until(() => Beat != "Strike", Ms(a.StrikeMs) + 30))
                    yield return s;
                double moved = Vector2.Distance(boss.Position, bossPosAtStrike) / Tile;
                if (b.World != null)
                    Check($"it charges down the lane (about {a.Zone.Length} tiles)", moved >= Math.Max(1, a.Zone.Length - 2) || strike.Stuck != "", $"moved {moved:0.0} tiles");
                else
                    Check("it charges (a mine boss stops at the wall)", moved >= 1, $"moved {moved:0.0} tiles of {a.Zone.Length}");
            }

            // The opening after the strike.
            foreach (object? s in Until(() => Beat == "Recovery" || State != "Attacking", Ms(a.StrikeMs) + 30))
                yield return s;
            if (Beat == "Recovery" && api.GetAttack(boss) == a.Id)
            {
                Check($"it's open after the strike (x{a.RecoveryDamageTaken})", Near(a.RecoveryDamageTaken, api.GetDamageTakenMultiplier(boss)), $"x{api.GetDamageTakenMultiplier(boss)}");
                if (!dodge && api.GetExposedPart(boss) == "" && !a.Grab)
                {
                    api.ResetPoise(boss);
                    int lost = HitBoss(20);
                    api.ResetPoise(boss);
                    Check($"a hit in the opening does {a.RecoveryDamageTaken}x", Math.Abs(lost - Expected20(a.RecoveryDamageTaken)) <= 1,
                        $"lost {lost}, expected {Expected20(a.RecoveryDamageTaken)} (resilience {resilience})");
                }
            }
            else if (i == chain.Count - 1 || a.RecoveryMs > 0)
                Check("it has an opening after the strike", a.RecoveryMs <= 0, $"beat {Beat}, state {State}");

            if (i < chain.Count - 1)
                continue;
            // Ends: back to idle (or a rest).
            foreach (object? s in Until(() => State is "Idle" or "Held:rest", Ms(a.RecoveryMs * 1.5) + 120))
                yield return s;
            Check("the attack ends", waited, $"state {State}, attack {api.GetAttack(boss)}");
            if (a.Grab && !dodge)
                Check("it lets go when the attack ends", !(boss.modData.TryGetValue(BossTrials.KeyGrab, out string? g2) && g2 != ""), $"grab '{g2}'");
            if (a.RestAfterMs > 0)
            {
                Check("it sits down to rest right after", State == "Held:rest", State);
                Check($"resting, it takes {b.RestDamageTaken}x damage", Near(b.RestDamageTaken, api.GetDamageTakenMultiplier(boss)), $"x{api.GetDamageTakenMultiplier(boss)}");
                int start = tick;
                foreach (object? s in Until(() => State != "Held:rest", Ms(a.RestAfterMs) + 120))
                    yield return s;
                Check($"it rests about {a.RestAfterMs} ms", waited && Math.Abs((tick - start) - Ms(a.RestAfterMs)) <= 45, $"{(tick - start) / 60.0:0.0} s");
            }
        }
        api.SetFrozen(boss, true);
    }

    private IEnumerable<object?> Finisher(int phase, string attackId)
    {
        var a = b.Attack(attackId)!;
        foreach (object? s in Attack(phase, attackId, dodge: false, forced: false, health: a.ForceAtHealth - 0.01))
            yield return s;
        // Once only: with health still low, the next attack is something else.
        int mark = Mark;
        Stand(Beside(10));
        Go(calm: false);
        foreach (object? s in Until(() => SeenSince(mark, "attack-start:"), Ms(b.GapMs * 2 + 3000) + 120))
            yield return s;
        api.SetCalm(boss, true);
        string next = Since(mark).FirstOrDefault(e => e.StartsWith("attack-start:"))?.Split(':')[1] ?? "";
        Check($"{attackId} comes only once", waited && next != attackId, $"next attack '{next}'");
        foreach (object? s in Until(() => State is "Idle" or "Held:rest", 900))
            yield return s;
        api.SetFrozen(boss, true);
    }

    private IEnumerable<object?> Stagger(int phase)
    {
        var a = b.Attacks.Where(x => b.AvailableIn(x, phase) && x.ForceAtHealth <= 0 && !x.Shielded && !x.Dive)
            .OrderByDescending(x => x.WindupMs).First();
        foreach (object? s in Reset(phase))
            yield return s;
        Stand(Beside(10));
        api.ForceNextAttack(boss, a.Id);
        Go(calm: false);
        foreach (object? s in Until(() => api.GetAttack(boss) == a.Id, 240))
            yield return s;
        api.SetCalm(boss, true);
        Require($"it starts {a.Id}", waited);
        int mark = Mark;
        api.ResetPoise(boss);
        int swings = (int)Math.Ceiling(b.Poise);
        for (int i = 0; i < swings && State == "Attacking"; i++)
            HitBoss(1);
        yield return Tick();
        Check($"{swings} quick hits during the windup stagger it", State == "Staggered", $"state {State}, poise {api.GetPoise(boss):0.00}");
        Check("the attack is cancelled", api.GetAttack(boss) == "");
        Check($"staggered, it takes {b.StaggerDamageTaken}x damage", Near(b.StaggerDamageTaken, api.GetDamageTakenMultiplier(boss)), $"x{api.GetDamageTakenMultiplier(boss)}");
        int lost = HitBoss(20);
        Check($"a hit while staggered does {b.StaggerDamageTaken}x", Math.Abs(lost - Expected20(b.StaggerDamageTaken)) <= 1, $"lost {lost}, expected {Expected20(b.StaggerDamageTaken)}");
        foreach (object? s in Until(() => State != "Staggered", Ms(b.StaggerMs) + 60))
            yield return s;
        Check($"it recovers after about {b.StaggerMs} ms", waited && State == "Idle", State);
        Check("the cancelled attack never struck", !SeenSince(mark, $"strike:{a.Id}:"));
        api.SetFrozen(boss, true);
    }

    private IEnumerable<object?> StuckTree(int phase, string attackId)
    {
        var a = b.Attack(attackId)!;
        foreach (object? s in Reset(phase))
            yield return s;
        Stand(Beside(Math.Min(a.Zone.Length - 1, 7)));
        api.ForceNextAttack(boss, a.Id);
        Go(calm: false);
        foreach (object? s in Until(() => api.GetAttack(boss) == a.Id, 240))
            yield return s;
        api.SetCalm(boss, true);
        Require($"it starts {a.Id}", waited);
        var zone = ZoneTiles();
        Point me = PlayerTile, from = BossTile;
        var dir = new Point(Math.Sign(me.X - from.X), Math.Abs(me.X - from.X) >= Math.Abs(me.Y - from.Y) ? 0 : Math.Sign(me.Y - from.Y));
        if (dir.Y != 0) dir.X = 0;
        var treeTile = new Point(from.X + dir.X * 4, from.Y + dir.Y * 4);
        Require("the tree spot is in its lane", zone.Contains(treeTile), $"tree {treeTile}, lane {zone.Count} tiles");
        var v = new Vector2(treeTile.X, treeTile.Y);
        loc.terrainFeatures.TryGetValue(v, out var oldFeature);
        loc.objects.TryGetValue(v, out var oldObject);
        loc.terrainFeatures.Remove(v);
        loc.objects.Remove(v);
        loc.terrainFeatures.Add(v, new Tree("1", 5));
        try
        {
            int mark = Mark;
            foreach (object? s in Until(() => SeenSince(mark, $"strike:{a.Id}:"), Ms(a.WindupMs + a.HoldMs * 1.5 + a.StrikeMs) + 90, Vulnerable))
                yield return s;
            Require($"{a.Id} strikes", waited);
            var strike = StrikeEvent.Parse(Since(mark).First(e => e.StartsWith($"strike:{a.Id}:")))!;
            Check("the charge stops at the tree", strike.Stuck == $"{treeTile.X},{treeTile.Y}", $"stuck '{strike.Stuck}'");
            Check("the player behind the tree is safe", strike.Hit == 0, $"hit {strike.Hit}");
            foreach (object? s in Until(() => State == "Held:stuck-tree", Ms(a.StrikeMs) + 60))
                yield return s;
            Check("its antlers jam in the tree", waited, State);
            Check("a message says it's stuck", Game1.hudMessages.Any(m => m.message.Contains("stuck")), string.Join(" | ", Game1.hudMessages.Select(m => m.message)));
            Check("stuck, it takes 1.5x damage", Near(1.5, api.GetDamageTakenMultiplier(boss)), $"x{api.GetDamageTakenMultiplier(boss)}");
            Check("stuck, touching it doesn't hurt", boss.DamageToFarmer == 0);
            var exposed = b.Parts.FirstOrDefault(p => p.ExposedDuring.Contains("stuck-tree", StringComparer.OrdinalIgnoreCase));
            if (exposed != null)
                Check($"its {exposed.Group} are open to hits", api.GetExposedPart(boss) == exposed.Id, $"exposed '{api.GetExposedPart(boss)}'");
            double along = (BossTile.X - from.X) * dir.X + (BossTile.Y - from.Y) * dir.Y;
            Check("it stopped short of the tree", along < 4, $"{along} tiles along");
            int start = tick;
            foreach (object? s in Until(() => State != "Held:stuck-tree", Ms(4000) + 120))
                yield return s;
            Check("it pulls free after about 4 s", waited && Math.Abs((tick - start) - Ms(4000)) <= 45, $"{(tick - start) / 60.0:0.0} s");
        }
        finally
        {
            loc.terrainFeatures.Remove(v);
            if (oldFeature != null) loc.terrainFeatures.Add(v, oldFeature);
            if (oldObject != null) loc.objects[v] = oldObject;
        }
        api.SetFrozen(boss, true);
    }

    private IEnumerable<object?> Lure(int phase, bool kit)
    {
        var lure = b.Lure!;
        foreach (object? s in Reset(phase))
            yield return s;
        string item = kit ? lure.Items[0] : lure.Bait() ?? "(O)613";
        Stand(Beside(kit ? 6 : 8), Game1.left);
        int mark = Mark;
        Debris? fruit = null;
        Go(calm: true);
        if (kit)
        {
            c.Hold(item);
            int before = c.Carried(item);
            Check("the Smelly Lure goes down", api.UseHuntersKit());
            Check("it's used up", c.Carried(item) == before - 1);
            yield return Tick();
            Check("Baddies marks it on the ground", SeenSince(mark, "kit:lure"));
        }
        else
        {
            var spot = LureSpot(lure.RangeTiles);
            fruit = Game1.createItemDebris(ItemRegistry.Create(item), new Vector2(spot.X, spot.Y) * Tile + new Vector2(32), -1, loc);
        }
        foreach (object? s in Until(() => State == "Held:sniff", 120))
            yield return s;
        Check($"it notices the {(kit ? "Smelly Lure" : ItemRegistry.GetDataOrErrorItem(item).DisplayName)}", waited, State);
        string message = string.Format(lure.Message, b.ShortName);
        Check($"a message says \"{message}\"", Game1.hudMessages.Any(m => m.message == message), string.Join(" | ", Game1.hudMessages.Select(m => m.message)));
        if (lure.Walk)
        {
            foreach (object? s in Until(() => State == "Held:lure-walk", Ms(lure.SniffMs) + 60))
                yield return s;
            Check("it walks over", waited, State);
        }
        foreach (object? s in Until(() => State == "Held:eat", lure.Walk ? 600 : Ms(lure.SniffMs) + 60))
            yield return s;
        Check(lure.Walk ? "it eats it" : "it reaches out and eats it where it lies", waited, State);
        if (fruit != null)
            Check("the fruit is gone", !loc.debris.Contains(fruit));
        Check($"eating, it takes {lure.DamageTaken}x damage", Near(lure.DamageTaken, api.GetDamageTakenMultiplier(boss)), $"x{api.GetDamageTakenMultiplier(boss)}");
        Check("eating, touching it doesn't hurt", boss.DamageToFarmer == 0);
        foreach (object? s in Until(() => State == "Idle", Ms(lure.EatMs) + 120))
            yield return s;
        Check($"it finishes after about {lure.EatMs} ms", waited, State);

        if (!kit)
        {
            // Once per act: a second fruit is ignored.
            var spot = LureSpot(lure.RangeTiles);
            var second = Game1.createItemDebris(ItemRegistry.Create(item), new Vector2(spot.X, spot.Y) * Tile + new Vector2(32), -1, loc);
            Stand(Beside(8));
            foreach (object? s in Until(() => State.StartsWith("Held:sniff"), 150))
                yield return s;
            Check("a second fruit in the same act is ignored", !waited, State);
            loc.debris.Remove(second);
        }
        api.SetFrozen(boss, true);
    }

    /// <summary>Dry ground for a lure, well within its range (a fish dropped in the sea would just sink).</summary>
    private Point LureSpot(double range)
    {
        double want = Math.Min(4, Math.Max(2, range - 2)) + b.BodyRadiusTiles;
        Point best = Beside(-4);
        double bestScore = double.MaxValue;
        for (int dy = -8; dy <= 8; dy++)
            for (int dx = -8; dx <= 8; dx++)
            {
                var t = new Point(BossTile.X + dx, BossTile.Y + dy);
                double d = Dist(t, BossTile);
                if (!Walkable(t) || d > range - 1 || d < b.BodyRadiusTiles + 1.5)
                    continue;
                double score = Math.Abs(d - want) + (t.X > BossTile.X ? 2 : 0); // the player waits on the right
                if (score < bestScore)
                {
                    bestScore = score;
                    best = t;
                }
            }
        return best;
    }

    private IEnumerable<object?> Snare(int phase)
    {
        foreach (object? s in Reset(phase))
            yield return s;
        bool caught = false;
        for (int round = 0; round < 2; round++)
        {
            Stand(Beside(6), Game1.left);
            if (BossTile.X > PlayerTile.X)
                P.FacingDirection = Game1.right;
            c.Hold(BossTrials.SnareItem);
            int mark = Mark;
            int before = c.Carried(BossTrials.SnareItem);
            Go(calm: true);
            Check(round == 0 ? "the Snare goes down" : "a second Snare goes down", api.UseHuntersKit());
            Check("it's used up", c.Carried(BossTrials.SnareItem) == before - 1);
            yield return Tick();
            Check("Baddies marks it on the ground", SeenSince(mark, "kit:snare"));
            foreach (object? s in Until(() => State == "Held:snare", 420))
                yield return s;
            if (round == 0)
            {
                caught = waited;
                Check("walking over it, it's caught", waited, $"state {State}; boss {BossTile}, player {PlayerTile}");
                if (!caught)
                    break;
                Check("a message says so", Game1.hudMessages.Any(m => m.message.Contains("snare")));
                Check("snared, it takes 1.25x damage", Near(1.25, api.GetDamageTakenMultiplier(boss)), $"x{api.GetDamageTakenMultiplier(boss)}");
                int start = tick;
                foreach (object? s in Until(() => State != "Held:snare", Ms(3000) + 120))
                    yield return s;
                Check("it breaks free after about 3 s", waited && Math.Abs((tick - start) - Ms(3000)) <= 45, $"{(tick - start) / 60.0:0.0} s");
            }
            else
                Check("a second Snare in the same act doesn't hold it", !waited, State);
        }
        api.SetFrozen(boss, true);
        api.ClearGroundMarks(boss);
    }

    private IEnumerable<object?> Rest(int phase)
    {
        var (every, restMs) = phase == 0 ? (b.RestEvery, b.RestMs) : (b.PhasesInOrder[phase - 1].RestEvery, b.PhasesInOrder[phase - 1].RestMs);
        var a = b.Attacks.Where(x => b.AvailableIn(x, phase) && x.ForceAtHealth <= 0 && x.FollowUp == null && !x.Dash && x.RestAfterMs <= 0 && !x.Grab && x.Pull <= 0)
            .OrderByDescending(x => x.Zone.OnSelf).ThenBy(x => x.WindupMs + x.HoldMs + x.RecoveryMs).FirstOrDefault()
            ?? b.Attacks.First(x => b.AvailableIn(x, phase));
        foreach (object? s in Reset(phase))
            yield return s;
        var restsAfter = new List<int>();
        for (int n = 1; n <= every * 2 + 1 && restsAfter.Count < 2; n++)
        {
            Stand(Beside(12));
            api.ForceNextAttack(boss, a.Id);
            Go(calm: false);
            foreach (object? s in Until(() => api.GetAttack(boss) == a.Id, 240))
                yield return s;
            api.SetCalm(boss, true);
            Require($"attack {n} ({a.Id}) starts", waited, State);
            foreach (object? s in Until(() => State is "Idle" or "Held:rest", 900))
                yield return s;
            if (State != "Held:rest")
                continue;
            restsAfter.Add(n);
            Check("resting, touching it doesn't hurt", boss.DamageToFarmer == 0);
            Check($"resting, it takes {b.RestDamageTaken}x damage", Near(b.RestDamageTaken, api.GetDamageTakenMultiplier(boss)), $"x{api.GetDamageTakenMultiplier(boss)}");
            int start = tick;
            foreach (object? s in Until(() => State != "Held:rest", Ms(restMs) + 120))
                yield return s;
            Check($"it rests about {restMs} ms", waited && Math.Abs((tick - start) - Ms(restMs)) <= 45, $"{(tick - start) / 60.0:0.0} s");
            foreach (object? s in Until(() => State == "Idle", 120))
                yield return s;
        }
        Check($"it sits down within {every} attacks", restsAfter.Count > 0 && restsAfter[0] <= every, $"rests after attacks {string.Join(", ", restsAfter)}");
        if (restsAfter.Count >= 2)
            Check($"then after every {every} attacks", restsAfter[1] - restsAfter[0] == every, $"rests after attacks {string.Join(", ", restsAfter)}");
        api.SetFrozen(boss, true);
    }

    private IEnumerable<object?> PartBreak(int phase, string attackId, string partId)
    {
        var part = b.Parts.First(p => p.Id == partId);
        var a = b.Attack(attackId)!;
        foreach (object? s in Reset(phase))
            yield return s;
        Stand(Beside(12));
        api.ForceNextAttack(boss, a.Id);
        Go(calm: false);
        foreach (object? s in Until(() => api.GetAttack(boss) == a.Id, 240))
            yield return s;
        api.SetCalm(boss, true);
        Require($"it starts {a.Id}", waited);
        foreach (object? s in Until(() => !a.Zone.Tracks || Beat is "Hold" or "Strike" or "Recovery", Ms(a.WindupMs + a.TrackMs * 1.0) + 30))
            yield return s;
        var safe = SafeSpot(ZoneTiles(), a.Dash);
        Stand(safe);
        int left = api.GetPartHitsLeft(boss, part.Id);
        Check($"the {part.Id} is whole ({part.Hits} hits)", left == part.Hits, $"{left} left");
        if (Beat != "Recovery")
        {
            api.ResetPoise(boss);
            HitBoss(1);
            api.ResetPoise(boss);
            Check($"a hit before the opening doesn't touch the {part.Id}", api.GetPartHitsLeft(boss, part.Id) == left, $"{api.GetPartHitsLeft(boss, part.Id)} left");
        }
        foreach (object? s in Until(() => Beat == "Recovery", Ms(a.WindupMs + a.HoldMs * 1.5 + a.StrikeMs) + 90, () => Stand(safe)))
            yield return s;
        Require($"{a.Id} reaches its opening", waited, $"beat {Beat}, state {State}");
        Check($"its opening exposes the {part.Id}", api.GetExposedPart(boss) == part.Id, $"exposed '{api.GetExposedPart(boss)}'");
        int mark = Mark;
        int debrisBefore = loc.debris.Count(d => d.item?.QualifiedItemId == part.Drop);
        for (int i = 0; i < part.Hits + 2 && api.GetPartHitsLeft(boss, part.Id) > 0 && Beat == "Recovery"; i++)
        {
            api.ResetPoise(boss);
            HitBoss(1);
        }
        api.ResetPoise(boss);
        yield return Tick();
        Check($"{part.Hits} hits in the opening break it", api.GetPartHitsLeft(boss, part.Id) == 0 && SeenSince(mark, $"part-broke:{part.Id}"), $"{api.GetPartHitsLeft(boss, part.Id)} left");
        Check("the other players see it broken", boss.modData.TryGetValue(BossTrials.KeyBroken, out string? broken) && broken.Split(',').Contains(part.Id), broken ?? "");
        Check("it flinches", State == "Flinching", State);
        if (part.Drop != null)
        {
            foreach (object? s in Until(() => loc.debris.Count(d => d.item?.QualifiedItemId == part.Drop) > debrisBefore, 30))
                yield return s;
            Check($"it drops {part.Drop}", waited);
        }
        MarkBroken(part);
        foreach (object? s in Until(() => State == "Idle", Ms(part.FlinchMs) + 120))
            yield return s;
        Check($"it recovers after about {part.FlinchMs} ms", waited, State);
        api.SetFrozen(boss, true);
    }

    private void MarkBroken(PartSheet part)
    {
        brokenParts.Add(part.Id);
        string group = BossSheet.GroupOf(part);
        if (b.Parts.Where(p => BossSheet.GroupOf(p).Equals(group, StringComparison.OrdinalIgnoreCase)).All(p => brokenParts.Contains(p.Id)))
            brokenGroups.Add(group);
    }

    private bool HasCondition(string c) => api.GetConditions(boss).Contains(c, StringComparer.OrdinalIgnoreCase);

    /// <summary>Lets the tide run (the boss calm and idle) until it's low and the boss lies stranded on the sand.</summary>
    private IEnumerable<object?> WaitForStranding(int phase)
    {
        var tide = b.Tide!;
        int cycle = TideSheet.ForPhase(tide.CycleMs, phase, 40000);
        Go(calm: true);
        api.SetTidePaused(boss, false);
        foreach (object? s in Until(() => State == "Held:stranded", Ms(cycle) + 300))
            yield return s;
    }

    private IEnumerable<object?> Tide()
    {
        var tide = b.Tide!;
        int cycle = TideSheet.ForPhase(tide.CycleMs, 0, 40000);
        int strand = TideSheet.ForPhase(tide.StrandMs, 0, 2500);
        foreach (object? s in Reset(0))
            yield return s;
        Stand(Beside(12));
        Check("it's high tide to start", HasCondition("high-tide"), string.Join(", ", api.GetConditions(boss)));
        Check($"at high tide its body takes {tide.HighDamageTaken}x damage", Near(tide.HighDamageTaken, api.GetDamageTakenMultiplier(boss)), $"x{api.GetDamageTakenMultiplier(boss)}");

        Go(calm: true);
        api.SetTidePaused(boss, false);
        foreach (object? s in Until(() => Game1.hudMessages.Any(m => m.message.Contains("going out")), Ms(cycle) + 300))
            yield return s;
        Check("a warning says the tide is going out", waited, string.Join(" | ", Game1.hudMessages.Select(m => m.message)));
        int warned = tick;
        foreach (object? s in Until(() => HasCondition("low-tide"), Ms(tide.WarnMs) + 120))
            yield return s;
        Require($"about {tide.WarnMs} ms later it's low tide", waited && Math.Abs((tick - warned) - Ms(tide.WarnMs)) <= 30, $"{(tick - warned) / 60.0:0.0} s");
        yield return Tick();
        Check("low tide strands it on the sand", State == "Held:stranded", State);
        Check("a message says so", Game1.hudMessages.Any(m => m.message.Contains("stranded")), string.Join(" | ", Game1.hudMessages.Select(m => m.message)));
        Check($"stranded, it takes {tide.StrandDamageTaken}x damage", Near(tide.StrandDamageTaken, api.GetDamageTakenMultiplier(boss)), $"x{api.GetDamageTakenMultiplier(boss)}");
        Check("stranded, touching it doesn't hurt", boss.DamageToFarmer == 0);
        int start = tick;
        foreach (object? s in Until(() => State != "Held:stranded", Ms(strand) + 120))
            yield return s;
        Check($"it's stranded about {strand} ms", waited && Math.Abs((tick - start) - Ms(strand)) <= 45, $"{(tick - start) / 60.0:0.0} s");
        foreach (object? s in Until(() => State == "Idle", 120))
            yield return s;
        Check("at low tide its body takes full damage", Near(1, api.GetDamageTakenMultiplier(boss)), $"x{api.GetDamageTakenMultiplier(boss)}");
        foreach (object? s in Until(() => HasCondition("high-tide"), Ms(cycle * tide.LowShare) + 300))
            yield return s;
        Check("then the tide comes back in", waited, string.Join(", ", api.GetConditions(boss)));
        Check("a message says it's high tide", Game1.hudMessages.Any(m => m.message.StartsWith("High tide")), string.Join(" | ", Game1.hudMessages.Select(m => m.message)));
        api.SetTidePaused(boss, true);
        api.SetFrozen(boss, true);
    }

    /// <summary>A part that only low tide exposes (the sea star): broken while the boss lies stranded.</summary>
    private IEnumerable<object?> PartBreakStranded(int phase, string partId)
    {
        var part = b.Parts.First(p => p.Id == partId);
        foreach (object? s in Reset(phase))
            yield return s;
        Stand(Beside(12));
        int left = api.GetPartHitsLeft(boss, part.Id);
        Check($"the {part.Id} is whole ({part.Hits} hits)", left == part.Hits, $"{left} left");
        api.ResetPoise(boss);
        HitBoss(1);
        api.ResetPoise(boss);
        Check($"a hit while it's afloat doesn't touch the {part.Id}", api.GetPartHitsLeft(boss, part.Id) == left, $"{api.GetPartHitsLeft(boss, part.Id)} left");
        foreach (object? s in WaitForStranding(phase))
            yield return s;
        api.SetTidePaused(boss, true);
        Require("low tide strands it", waited, $"state {State}, {string.Join(", ", api.GetConditions(boss))}");
        Check($"stranded, its {part.Id} is open to hits", api.GetExposedPart(boss) == part.Id, $"exposed '{api.GetExposedPart(boss)}'");
        int mark = Mark;
        for (int i = 0; i < part.Hits + 2 && api.GetPartHitsLeft(boss, part.Id) > 0 && State == "Held:stranded"; i++)
        {
            api.ResetPoise(boss);
            HitBoss(1);
        }
        api.ResetPoise(boss);
        yield return Tick();
        Check($"{part.Hits} hits while it's stranded break it", api.GetPartHitsLeft(boss, part.Id) == 0 && SeenSince(mark, $"part-broke:{part.Id}"), $"{api.GetPartHitsLeft(boss, part.Id)} left");
        Check("it flinches", State == "Flinching", State);
        MarkBroken(part);
        foreach (object? s in Until(() => State == "Idle", Ms(part.FlinchMs) + 120))
            yield return s;
        Check($"it recovers after about {part.FlinchMs} ms", waited, State);
        api.SetFrozen(boss, true);
    }

    /// <summary>With a part of the group broken, the attack's zone has fewer pieces than it had whole.</summary>
    private IEnumerable<object?> Fewer(int phase, string attackId, string group)
    {
        var a = b.Attack(attackId)!;
        Require($"{attackId} was measured with every part whole", wholePieces.TryGetValue(attackId, out int whole));
        foreach (object? s in Reset(phase))
            yield return s;
        Stand(Beside(6));
        api.ForceNextAttack(boss, a.Id);
        Go(calm: false);
        foreach (object? s in Until(() => api.GetAttack(boss) == a.Id, 240))
            yield return s;
        api.SetCalm(boss, true);
        Require($"it starts {a.Id}", waited);
        foreach (object? s in Until(() => Beat is "Hold" or "Strike" or "Recovery", Ms(a.WindupMs + a.TrackMs * 1.0) + 30))
            yield return s;
        foreach (object? s in Ticks(6))
            yield return s;
        int now = Pieces(a);
        int broken = b.Parts.Count(p => BossSheet.GroupOf(p).Equals(group, StringComparison.OrdinalIgnoreCase) && brokenParts.Contains(p.Id));
        Check($"with {broken} of its {group} broken, its zone is smaller", now < whole, $"{now} now, {whole} whole ({(a.Zone.Shape == "Rays" ? "tiles" : "pieces")})");
        Stand(Beside(14));
        foreach (object? s in Until(() => State is "Idle" or "Held:rest", 900, Vulnerable))
            yield return s;
        api.SetFrozen(boss, true);
    }

    private IEnumerable<object?> Death(int phase)
    {
        foreach (object? s in Reset(phase, 0.01))
            yield return s;
        Stand(Beside(4));
        boss.Health = 5;
        int mark = Mark;
        var lab = c.S.Combat;
        api.SetFrozen(boss, false);
        foreach (object? s in Ticks(3))
            yield return s;
        HitBoss(50);
        foreach (object? s in Until(() => !loc.characters.Contains(boss) && SeenSince(mark, "died"), 60))
            yield return s;
        Check("the last hit kills it", waited, $"health {boss.Health}, still there: {loc.characters.Contains(boss)}");
        foreach (object? s in Ticks(10))
            yield return s;
        foreach (var drop in b.Drops.Where(d => d.Chance >= 1))
        {
            Check($"it drops {drop.ItemId}", SeenSince(mark, $"drop:{drop.ItemId}:"), string.Join(" | ", Since(mark).Where(e => e.StartsWith("drop:"))));
            Check($"{drop.ItemId} is on the ground", loc.debris.Any(d => d.item?.QualifiedItemId == drop.ItemId));
        }
        Check("the kill is on record", api.IsKillRecorded(b.Id));
        Check("the player knows its reward recipes", api.KnowsRewards(b.Id));
        Check("the fight report says it's a win", lab.Last is { Result: "Defeated" } r && r.BossId == b.Id, $"{lab.Last?.BossId} {lab.Last?.Result}");
        if (b.MineLevel > 0)
            Check("the floor's treasure chest comes back", loc.objects.Values.Any(o => o is Chest { playerChest.Value: false }));
        loc.debris.Clear();
    }
}
