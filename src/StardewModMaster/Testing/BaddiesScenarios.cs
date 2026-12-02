using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModMaster.Core;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Monsters;
using StardewValley.Objects;

namespace StardewModMaster.Testing;

/// <summary>
/// Play-tests for Stardew Baddies' bosses, played by the <see cref="FightBot"/> on the real mine floor. They need
/// Baddies in the Mods folder (deploy\selftest.bat -Pack, or the watcher's run for each Baddies build) and only run in
/// a launched session, which is never saved. Like the Combat lab they use only Baddies' tags and console commands.
/// </summary>
internal static class BaddiesScenarios
{
    public static readonly IReadOnlyList<Scenario> All = new List<Scenario>
    {
        new("baddies-floor10", "Mudmaw guards mine floor 10: asleep, the chest sealed, wakes when you walk up", Floor10, ThrowawayOnly: true),
        new("baddies-dodge", "A player who walks out of every danger zone takes no attack damage, at every difficulty", Dodge, ThrowawayOnly: true),
        new("baddies-hits", "A player who stands still is hit by the attacks, each for its boss-file damage", Hits, ThrowawayOnly: true),
        new("baddies-kill", "An average player beats Mudmaw: its second phase starts at half health with a roar and adds; the kill frees the chest, drops the loot, writes a fight report, and it stays beaten today", Kill, ThrowawayOnly: true),
    };

    private const string Boss = "Mudmaw";
    private const int Floor = 10;

    // ---------------------------------------------------------------- helpers

    private static void RequireBaddies(TestContext c, params string[] commands)
    {
        if (!CombatLab.BaddiesLoaded(c.Helper))
            c.Skip("Stardew Baddies isn't in the Mods folder (run with -Pack)");
        foreach (string command in commands)
            if (!ConsoleBridge.Has(command))
                c.Skip($"this Stardew Baddies has no '{command}' command");
    }

    /// <summary>Lab settings for a bot fight: Debug tools on (fight reports), dials at 100% unless changed after.</summary>
    private static void LabOn(ModConfig cfg)
    {
        cfg.DebugTools = true;
        cfg.FightReports = true;
        cfg.BossHealthPercent = cfg.BossDamagePercent = cfg.MonsterHealthPercent = cfg.MonsterDamagePercent = 100;
    }

    /// <summary>Warps to the boss floor with the boss reset, the way the Combat lab button does, and waits for the boss.</summary>
    private static IEnumerable<object?> GoToBoss(TestContext c)
    {
        c.Step($"baddies_floor{Floor}: reset {Boss} and go to mine floor {Floor}");
        c.CloseMenu();
        c.Player.health = c.Player.maxHealth;
        ConsoleBridge.Run(null, "baddies_floor" + Floor);
        yield return Wait.Until(() => Game1.currentLocation is MineShaft { mineLevel: Floor } && !Game1.isWarping && !Game1.globalFade && StardewModdingAPI.Context.IsPlayerFree,
            $"arrive on mine floor {Floor}", 900);
        yield return Wait.Until(() => CombatLab.NearestBoss() != null, $"{Boss} appears", 300);
    }

    private static IEnumerable<object?> Home(TestContext c)
    {
        c.Step("back to the scratch room");
        Game1.warpFarmer(TestContext.LocationName, (int)c.ScratchOrigin.X, (int)c.ScratchOrigin.Y + 2, false);
        yield return Wait.Until(() => Game1.currentLocation == c.Scratch && !Game1.isWarping && !Game1.globalFade, "back in the scratch room", 900);
        c.Reset();
    }

    private static void ArmWithSword(TestContext c) => c.Hold("(W)0"); // Rusty Sword

    /// <summary>Stand a few tiles from the boss, on an open tile, facing it.</summary>
    private static void StandNear(TestContext c, Monster boss, int tiles)
    {
        var b = boss.GetBoundingBox().Center.ToVector2() / Game1.tileSize;
        foreach (var d in new[] { new Vector2(0, 1), new Vector2(1, 0), new Vector2(-1, 0), new Vector2(0, -1) })
        {
            var t = new Vector2((int)(b.X + d.X * tiles), (int)(b.Y + d.Y * tiles));
            if (c.Loc.isTilePassable(t) && !c.Loc.objects.ContainsKey(t))
            {
                c.Player.Position = t * Game1.tileSize;
                c.Player.FacingDirection = d.Y > 0 ? Game1.up : d.Y < 0 ? Game1.down : d.X > 0 ? Game1.left : Game1.right;
                c.Player.Halt();
                return;
            }
        }
        c.Player.Position = (b + new Vector2(0, tiles)) * Game1.tileSize;
    }

    /// <summary>Lets the bot fight for a while, healing the player before a hit could faint them. Yields every tick.</summary>
    private static IEnumerable<object?> Fight(TestContext c, FightBot bot, Monster boss, int seconds, Func<bool>? done = null)
    {
        int ticks = seconds * 60;
        for (int i = 0; i < ticks && boss.Health > 0 && Game1.currentLocation == c.Loc; i++)
        {
            if (c.Player.health < c.Player.maxHealth / 2)
                c.Player.health = c.Player.maxHealth; // the bot is here to measure, not to faint
            bot.Tick(boss);
            if (i % 120 == 0)
                c.Log($"t={i / 60}s boss {boss.Health}/{boss.MaxHealth} {FightBot.State(boss)} {FightBot.Beat(boss).Beat}; bot: {bot.Doing}");
            if (done?.Invoke() == true)
                yield break;
            yield return Wait.Ticks(1);
        }
    }

    private static string Hits(FightRecord? rec) => rec == null ? "no fight recorded" : string.Join(", ", rec.HitBreakdown());

    /// <summary>Hits from the boss's attacks (not contact with its body, not its adds).</summary>
    private static List<FightHit> AttackHits(FightRecord? rec) =>
        rec?.Hits.Where(h => h.Source != "contact" && !h.Source.StartsWith("adds")).ToList() ?? new List<FightHit>();

    // ---------------------------------------------------------------- scenarios

    private static IEnumerable<object?> Floor10(TestContext c)
    {
        RequireBaddies(c, "baddies_floor" + Floor);
        var cfg = c.S.Config;
        var saved = new ModConfig();
        saved.CopyFrom(cfg);
        try
        {
            LabOn(cfg);
            foreach (var s in GoToBoss(c)) yield return s;
            var mine = (MineShaft)Game1.currentLocation;
            foreach (var s in c.Visit(mine, c.Player.Tile, c.Player.Tile)) yield return s;
            var boss = CombatLab.NearestBoss()!;
            c.CheckEqual("the boss is Mudmaw", Boss, boss.modData[CombatLab.KeyBoss]);
            c.CheckEqual("it's asleep", "Asleep", FightBot.State(boss));
            c.Check("the floor's treasure chest is sealed", !mine.objects.Values.OfType<Chest>().Any(ch => !ch.playerChest.Value));
            yield return c.Show("Mudmaw asleep on floor 10");

            var file = c.S.Combat.BossFile(Boss);
            double wake = file?.WakeRangeTiles > 0 ? file.WakeRangeTiles : 6;
            c.Step($"walk up to it (it should wake within {wake} tiles)");
            StandNear(c, boss, (int)wake + 4);
            var bot = new FightBot(BotStyle.Dodger);
            double wokeAt = -1;
            for (int i = 0; i < 60 * 20 && wokeAt < 0; i++)
            {
                var me = c.Player.GetBoundingBox().Center.ToVector2();
                var it = boss.GetBoundingBox().Center.ToVector2();
                if (FightBot.State(boss) != "Asleep")
                    wokeAt = Vector2.Distance(me, it) / Game1.tileSize;
                else
                    c.Player.Position += Vector2.Normalize(it - me) * Math.Max(1f, c.Player.getMovementSpeed() * 0.5f);
                yield return Wait.Ticks(1);
            }
            c.Check("it wakes when you walk up", wokeAt >= 0, "still asleep after 20 s of walking toward it");
            if (wokeAt >= 0)
                c.Check($"it wakes within its wake range ({wake} tiles)", wokeAt <= wake + 1.5, $"woke at {wokeAt:0.0} tiles");
            yield return c.Show("Mudmaw awake");
        }
        finally
        {
            cfg.CopyFrom(saved);
        }
        foreach (var s in Home(c)) yield return s;
    }

    /// <summary>
    /// Replaces the boss here with a fresh one (so a new difficulty applies): stands where it stood, removes it and
    /// has Baddies spawn another in the most open direction.
    /// </summary>
    private static IEnumerable<object?> FreshBoss(TestContext c)
    {
        var old = CombatLab.NearestBoss();
        var loc = Game1.currentLocation;
        if (old != null)
        {
            c.Player.Position = old.Position;
            loc.characters.Remove(old);
        }
        int Open(Vector2 d)
        {
            int n = 0;
            for (int i = 1; i <= 5; i++)
            {
                var t = c.Player.Tile + d * i;
                if (!loc.isTilePassable(t) || loc.objects.ContainsKey(t)) break;
                n++;
            }
            return n;
        }
        var dirs = new (Vector2 Vector2, int Facing)[] { (new Vector2(0, 1), Game1.down), (new Vector2(0, -1), Game1.up), (new Vector2(1, 0), Game1.right), (new Vector2(-1, 0), Game1.left) };
        c.Player.FacingDirection = dirs.OrderByDescending(d => Open(d.Vector2)).First().Facing;
        yield return Wait.Ticks(5);
        c.Step($"baddies_spawn {Boss}");
        ConsoleBridge.Run(null, "baddies_spawn", Boss);
        yield return Wait.Until(() => CombatLab.NearestBoss() is { } b && b != old, $"a fresh {Boss} appears", 300);
    }

    private static IEnumerable<object?> Dodge(TestContext c)
    {
        RequireBaddies(c, "baddies_floor" + Floor, "baddies_spawn");
        var cfg = c.S.Config;
        var saved = new ModConfig();
        saved.CopyFrom(cfg);
        string? before = c.S.Combat.BaddiesDifficulty();
        bool canSet = ConsoleBridge.Has("baddies_difficulty");
        string[] difficulties = canSet ? new[] { "Relaxed", "Normal", "Souls" } : new[] { before ?? "current difficulty" };
        if (!canSet)
            c.Log("this Stardew Baddies has no baddies_difficulty command, so only its current difficulty is played", StardewModdingAPI.LogLevel.Info);
        try
        {
            LabOn(cfg);
            cfg.BossHealthPercent = 500; // long enough to see every attack several times
            cfg.MonsterDamagePercent = 0; // the slimelets don't count here
            foreach (var s in GoToBoss(c)) yield return s;
            foreach (var s in c.Visit(Game1.currentLocation, c.Player.Tile, c.Player.Tile)) yield return s;
            foreach (string difficulty in difficulties)
            {
                if (canSet)
                {
                    c.Step($"difficulty {difficulty}");
                    ConsoleBridge.Run(null, "baddies_difficulty", difficulty);
                }
                foreach (var s in FreshBoss(c)) yield return s;
                var boss = CombatLab.NearestBoss()!;
                c.Player.health = c.Player.maxHealth;
                ArmWithSword(c);
                StandNear(c, boss, 4);
                var bot = new FightBot(BotStyle.Dodger);
                c.Step($"the dodger fights {Boss} for 45 s on {difficulty}");
                foreach (var s in Fight(c, bot, boss, 45)) yield return s;
                var rec = c.S.Combat.Current(boss);
                var hits = AttackHits(rec);
                c.Log($"{difficulty}: attacks seen {string.Join(", ", bot.AttacksSeen)}; hits {Hits(rec)}; {bot.Swings} swings; {bot.TicksInDanger} ticks in a zone", StardewModdingAPI.LogLevel.Info);
                c.Check($"{difficulty}: the boss attacked", bot.AttacksSeen.Count >= 3, $"only {bot.AttacksSeen.Count} attacks in 45 s");
                c.Check($"{difficulty}: no attack hit the dodger", hits.Count == 0,
                    $"hit by {string.Join(", ", hits.Select(h => $"{h.Source} at {h.AtSeconds:0.0}s"))}. A hit here means a zone can't be walked out of in time at walking speed");
                c.Check($"{difficulty}: the dodger swung at it", bot.Swings > 0, "never found an opening");
            }
        }
        finally
        {
            if (canSet && before != null)
                ConsoleBridge.Run(null, "baddies_difficulty", before);
            cfg.CopyFrom(saved);
        }
        foreach (var s in Home(c)) yield return s;
    }

    private static IEnumerable<object?> Hits(TestContext c)
    {
        RequireBaddies(c, "baddies_floor" + Floor);
        var cfg = c.S.Config;
        var saved = new ModConfig();
        saved.CopyFrom(cfg);
        try
        {
            LabOn(cfg);
            cfg.BossHealthPercent = 500;
            cfg.MonsterDamagePercent = 0;
            foreach (var s in GoToBoss(c)) yield return s;
            foreach (var s in c.Visit(Game1.currentLocation, c.Player.Tile, c.Player.Tile)) yield return s;
            var boss = CombatLab.NearestBoss()!;
            c.HoldNothing();
            StandNear(c, boss, 2);
            var bot = new FightBot(BotStyle.Statue);
            c.Step($"stand still next to {Boss} for 50 s");
            foreach (var s in Fight(c, bot, boss, 50)) yield return s;
            var rec = c.S.Combat.Current(boss);
            var hits = AttackHits(rec);
            c.Log($"attacks seen {string.Join(", ", bot.AttacksSeen)}; hits {Hits(rec)}", StardewModdingAPI.LogLevel.Info);
            c.Require("the attacks hit a player who stands still", hits.Count > 0, $"no attack hits in 50 s; attacks seen: {string.Join(", ", bot.AttacksSeen)}");

            // Same attack, same damage; and every attack's damage is its file value times one shared difficulty scale.
            var file = c.S.Combat.BossFile(Boss);
            foreach (var g in hits.GroupBy(h => h.Source))
            {
                var raws = g.Select(h => h.Raw).Distinct().ToList();
                c.Check($"'{g.Key}' always hits for the same damage", raws.Count == 1, "hits for " + string.Join(", ", raws));
            }
            if (file != null)
            {
                var scales = hits.GroupBy(h => h.Source)
                    .Where(g => file.AttackDamage.TryGetValue(g.Key, out int d) && d > 0)
                    .Select(g => (Attack: g.Key, Raw: g.First().Raw, File: file.AttackDamage[g.Key], Scale: g.First().Raw / (double)file.AttackDamage[g.Key]))
                    .ToList();
                c.Check("hits match attacks in the boss file", scales.Count > 0, $"sources: {string.Join(", ", hits.Select(h => h.Source).Distinct())}; file attacks: {string.Join(", ", file.AttackDamage.Keys)}");
                if (scales.Count > 0)
                {
                    double s0 = scales[0].Scale;
                    foreach (var a in scales)
                        c.Check($"'{a.Attack}' does its file damage ({a.File}) times the difficulty scale", Math.Abs(a.Raw - a.File * s0) <= 1,
                            $"{a.Raw} vs {a.File} x {s0:0.##} = {a.File * s0:0.#}");
                    c.Log($"difficulty scale seen: {s0:0.##}", StardewModdingAPI.LogLevel.Info);
                }
            }
            foreach (string attack in bot.AttacksSeen.Distinct().Where(a => file?.AttackDamage.TryGetValue(a, out int d) == true && d > 0))
                if (!hits.Any(h => h.Source == attack))
                    c.Log($"'{attack}' was used but never hit the player standing 2 tiles away (may aim elsewhere)", StardewModdingAPI.LogLevel.Warn);
        }
        finally
        {
            cfg.CopyFrom(saved);
        }
        foreach (var s in Home(c)) yield return s;
    }
    private const string KeyPhase = CombatLab.BaddiesId + "/Phase";
    private const string KeyAddOf = CombatLab.BaddiesId + "/AddOf";
    private static string KeyLastKill => CombatLab.BaddiesId + "/LastKill/" + Boss;
    private const string CoreItem = "(O)afterian.StardewBaddies_MudmawCore";

    private static string PhaseOf(Monster boss) => boss.modData.TryGetValue(KeyPhase, out string? p) ? p : "";

    private static IEnumerable<object?> Kill(TestContext c)
    {
        RequireBaddies(c, "baddies_floor" + Floor);
        var cfg = c.S.Config;
        var saved = new ModConfig();
        saved.CopyFrom(cfg);
        string? lastKillBefore = Game1.MasterPlayer.modData.TryGetValue(KeyLastKill, out string? lk) ? lk : null;
        try
        {
            LabOn(cfg); // real health and damage: the kill time is the number to tune
            foreach (var s in GoToBoss(c)) yield return s;
            var mine = (MineShaft)Game1.currentLocation;
            foreach (var s in c.Visit(mine, c.Player.Tile, c.Player.Tile)) yield return s;
            var boss = CombatLab.NearestBoss()!;
            int maxHealth = boss.MaxHealth;
            c.Player.health = c.Player.maxHealth;
            ArmWithSword(c);
            StandNear(c, boss, 4);
            var bot = new FightBot(BotStyle.Average, seed: 7);
            string phaseAtStart = PhaseOf(boss);
            int healthAtPhase = -1;
            int addsSeen = 0;
            bool shotPhase = false;
            const int capSeconds = 240;
            c.Step($"an average player fights {Boss} ({maxHealth} health) with a Rusty Sword, up to {capSeconds / 60} min");
            foreach (var s in Fight(c, bot, boss, capSeconds, () =>
            {
                if (healthAtPhase < 0 && PhaseOf(boss) != phaseAtStart)
                    healthAtPhase = boss.Health;
                addsSeen = Math.Max(addsSeen, mine.characters.OfType<Monster>().Count(m => m.modData.TryGetValue(KeyAddOf, out string? of) && of == Boss));
                return false;
            }))
            {
                yield return s;
                if (healthAtPhase >= 0 && !shotPhase)
                {
                    shotPhase = true;
                    yield return c.Show("Mudmaw's second phase");
                }
            }
            var rec = c.S.Combat.Current(boss);
            double seconds = rec?.Seconds ?? 0;
            bool beatenInTime = boss.Health <= 0;
            c.Log($"after {seconds:0}s: boss {boss.Health}/{maxHealth}; attacks seen {string.Join(", ", bot.AttacksSeen)}; {bot.Swings} swings; hits {Hits(rec)}", StardewModdingAPI.LogLevel.Info);
            if (!beatenInTime)
            {
                c.Log($"an average player didn't beat {Boss} in {capSeconds / 60} min with a Rusty Sword (boss at {boss.Health}/{maxHealth}): its health may be too high for floor {Floor}. Finishing it off to check the kill.", StardewModdingAPI.LogLevel.Warn);
                boss.Health = Math.Min(boss.Health, Math.Max(1, maxHealth / 10));
                foreach (var s in Fight(c, bot, boss, 90)) yield return s;
            }

            c.Check("the second phase starts", healthAtPhase >= 0, $"phase tag stayed '{phaseAtStart}'");
            if (healthAtPhase >= 0)
                c.Check("at about half health", healthAtPhase <= maxHealth * 0.55 && healthAtPhase >= maxHealth * 0.25, $"started at {healthAtPhase}/{maxHealth}");
            c.Check("with its roar", bot.AttacksSeen.Contains("phase-roar"), "attacks seen: " + string.Join(", ", bot.AttacksSeen.Distinct()));
            c.Check("and adds", addsSeen > 0, $"no monster tagged as {Boss}'s add appeared");

            c.Require($"{Boss} is beaten", boss.Health <= 0, $"still at {boss.Health}/{maxHealth}");
            yield return Wait.Ticks(60); // loot lands, the chest is freed, the report is written
            var report = c.S.Combat.Last;
            c.Check("the fight report says Defeated", report?.Result == "Defeated", report == null ? "no report" : "result " + report.Result);
            if (report != null)
                c.Log("[fight] " + report.Headline(), StardewModdingAPI.LogLevel.Info);
            c.Log(beatenInTime ? $"kill time for an average player: {seconds:0} s ({seconds / 60:0.0} min)" : "kill time: over the cap", StardewModdingAPI.LogLevel.Info);
            c.Check("the floor's chest is free", mine.objects.Values.OfType<Chest>().Any(ch => !ch.playerChest.Value), "no treasure chest on the floor after the kill");
            var loot = c.Debris().Select(i => i.QualifiedItemId).ToList();
            c.Check($"it drops its core ({CoreItem})", loot.Contains(CoreItem) || c.Carried(CoreItem) > 0, "on the floor: " + string.Join(", ", loot.Distinct()));
            c.Check("the kill is remembered", Game1.MasterPlayer.modData.ContainsKey(KeyLastKill));
            yield return c.Show("Mudmaw beaten, loot on the floor");

            c.Step($"leave and come back to floor {Floor} the same day");
            foreach (var s in Home(c)) yield return s;
            Game1.enterMine(Floor);
            yield return Wait.Until(() => Game1.currentLocation is MineShaft { mineLevel: Floor } && !Game1.isWarping && !Game1.globalFade, $"back on floor {Floor}", 900);
            yield return Wait.Ticks(60);
            c.Check($"{Boss} stays beaten the same day", CombatLab.NearestBoss() == null, "a boss is back on the floor");

            string respawn = c.S.Combat.BaddiesSetting("BossRespawn") ?? "Daily";
            if (respawn == "Daily")
            {
                c.Step("pretend the kill was yesterday (BossRespawn is Daily) and come back");
                Game1.MasterPlayer.modData[KeyLastKill] = (Game1.Date.TotalDays - 1).ToString();
                foreach (var s in Home(c)) yield return s;
                Game1.enterMine(Floor);
                yield return Wait.Until(() => Game1.currentLocation is MineShaft { mineLevel: Floor } && !Game1.isWarping && !Game1.globalFade, $"back on floor {Floor}", 900);
                yield return Wait.Until(() => CombatLab.NearestBoss() != null, $"{Boss} is back the next day", 300);
                c.Check($"{Boss} is back the next day", CombatLab.NearestBoss() != null);
            }
            else
                c.Log($"BossRespawn is {respawn}, so the next-day respawn isn't checked", StardewModdingAPI.LogLevel.Info);
        }
        finally
        {
            cfg.CopyFrom(saved);
            if (lastKillBefore == null)
                Game1.MasterPlayer.modData.Remove(KeyLastKill);
            else
                Game1.MasterPlayer.modData[KeyLastKill] = lastKillBefore;
        }
        foreach (var s in Home(c)) yield return s;
    }
}
