using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewModMaster.Core;
using StardewValley;
using StardewValley.Monsters;

namespace StardewModMaster.Testing;

/// <summary>
/// The Combat lab: play-test tools for combat mods, Stardew Baddies first. Health and damage dials for bosses and
/// other monsters, health numbers over monsters, fight reports (fight-log.csv), and buttons/commands to reach a boss,
/// spawn monsters and heal. Everything here only works while Debug tools is on.
/// <para>It never references Baddies' code: it reads the tags Baddies writes on its monsters (modData) and runs
/// Baddies' own console commands, so either mod works without the other.</para>
/// </summary>
internal sealed class CombatLab
{
    public const string BaddiesId = "afterian.StardewBaddies";
    public const string KeyBoss = BaddiesId + "/Boss";
    public const string KeyState = BaddiesId + "/State";
    public const string KeyAttack = BaddiesId + "/Attack";
    public const string KeyPoise = BaddiesId + "/Poise";
    public const string KeyBossMaxHealth = BaddiesId + "/MaxHealth";

    /// <summary>Mod Master's own tags on a monster: its health before any dial, and the dial now applied.</summary>
    public const string KeyBaseMax = "afterian.StardewModMaster/BaseMaxHealth";
    public const string KeyApplied = "afterian.StardewModMaster/HealthPercent";

    // Button labels (the play-tester finds buttons by label).
    public const string ButtonFloor10 = "Fight the chosen boss";
    public const string ButtonSpawnBoss = "Spawn the chosen boss next to me";
    public const string ButtonHalfHealth = "Boss to half health";
    public const string ButtonHeal = "Heal me";
    public const string ButtonSlimes = "Spawn 3 slimes";
    public const string ButtonClear = "Clear monsters here";
    public const string ButtonZones = "Danger zone labels on/off";
    public const string ButtonReport = "Show the last fight report";

    private static CombatLab? instance;

    private readonly IModHelper helper;
    private readonly IMonitor monitor;
    private readonly ModConfig config;
    private readonly Action save;
    private readonly Dictionary<Monster, Fight> fights = new();

    public CombatLab(IModHelper helper, IMonitor monitor, ModConfig config, Action save)
    {
        this.helper = helper;
        this.monitor = monitor;
        this.config = config;
        this.save = save;
        CsvPath = Path.Combine(helper.DirectoryPath, "fight-log.csv");
    }

    /// <summary>Where fight reports are appended (the play-tester points it elsewhere).</summary>
    public string CsvPath { get; set; }

    /// <summary>The fight going on with this boss (null before its first hit either way).</summary>
    public FightRecord? Current(Monster boss) => fights.TryGetValue(boss, out var f) ? f.Record : null;

    /// <summary>The last finished fight.</summary>
    public FightRecord? Last { get; private set; }

    public bool Active => config.DebugTools;
    public int BossHealth => Active ? config.BossHealthPercent : 100;
    public int BossDamage => Active ? config.BossDamagePercent : 100;
    public int MonsterHealth => Active ? config.MonsterHealthPercent : 100;
    public int MonsterDamage => Active ? config.MonsterDamagePercent : 100;
    public bool OverlayOn => Active && config.ShowMonsterHealth;
    public bool ReportsOn => Active && config.FightReports;

    public static bool IsBoss(Monster? m) => m != null && m.modData.ContainsKey(KeyBoss);

    public static bool BaddiesLoaded(IModHelper helper) => helper.ModRegistry.IsLoaded(BaddiesId);

    public void Register()
    {
        instance = this;
        var harmony = new Harmony(helper.ModRegistry.ModID);
        harmony.Patch(
            AccessTools.Method(typeof(Farmer), nameof(Farmer.takeDamage), new[] { typeof(int), typeof(bool), typeof(Monster) }),
            prefix: new HarmonyMethod(typeof(CombatLab), nameof(BeforeTakeDamage)),
            postfix: new HarmonyMethod(typeof(CombatLab), nameof(AfterTakeDamage)));

        helper.Events.GameLoop.UpdateTicked += OnUpdateTicked;
        helper.Events.Display.RenderedWorld += OnRenderedWorld;
        helper.Events.GameLoop.ReturnedToTitle += (_, _) => fights.Clear();
        LoadBossList(); // before the menus are built (GMCM reads the list's length once)
        RegisterCommands();
    }

    // ---------------------------------------------------------------- health dials

    private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
    {
        if (!Context.IsWorldReady)
            return;
        if (Context.IsMainPlayer && e.IsMultipleOf(4))
        {
            foreach (var location in Game1.getOnlineFarmers().Select(f => f.currentLocation).Where(l => l != null).Distinct())
                ApplyHealthDials(location);
        }
        TrackFights();
    }

    /// <summary>Puts every monster in a location on its health dial (host only; health syncs to farmhands).</summary>
    public void ApplyHealthDials(GameLocation location)
    {
        foreach (var m in location.characters.OfType<Monster>().ToList())
            ApplyHealthDial(m);
    }

    public void ApplyHealthDial(Monster m)
    {
        if (m.Health <= 0)
            return;
        int percent = IsBoss(m) ? BossHealth : MonsterHealth;
        var data = m.modData;
        if (!data.TryGetValue(KeyApplied, out string? appliedRaw))
        {
            if (percent == 100)
                return;
            data[KeyBaseMax] = m.MaxHealth.ToString();
            appliedRaw = "100";
        }
        if (appliedRaw == percent.ToString())
            return;
        if (!int.TryParse(data.TryGetValue(KeyBaseMax, out string? b) ? b : null, out int baseMax) || baseMax <= 0)
            baseMax = m.MaxHealth;
        int oldMax = m.MaxHealth;
        int newMax = CombatDials.ScaledMax(baseMax, percent);
        m.MaxHealth = newMax;
        m.Health = CombatDials.Rescaled(m.Health, oldMax, newMax);
        data[KeyApplied] = percent.ToString();
        if (data.ContainsKey(KeyBossMaxHealth))
            data[KeyBossMaxHealth] = newMax.ToString();
        if (fights.TryGetValue(m, out var fight))
            fight.LastHealth = m.Health;
    }

    // ---------------------------------------------------------------- damage dials (Harmony)

    /// <summary>
    /// Sees every hit the local player takes from a monster: (who, damage it asked for, health actually lost). The boss
    /// trials use it to tell an attack's strike from contact damage. Works with Debug tools off too.
    /// </summary>
    public static Action<Monster, int, int>? Observer { get; set; }

    /// <summary>Scales a hit by the dial. 0% can't be done by scaling (the game makes every hit at least 1), so it skips the hit.</summary>
    /// <summary>Test runs: a hit that would knock the local player out finds them at full health instead (no fainting).</summary>
    public static bool KeepAlive { get; set; }

    private static bool BeforeTakeDamage(Farmer __instance, ref int damage, Monster damager, out (int Health, int Raw, bool Record) __state)
    {
        if (KeepAlive && __instance.IsLocalPlayer && __instance.health <= damage + 10)
            __instance.health = __instance.maxHealth;
        __state = (__instance.health, damage, false);
        var lab = instance;
        if (lab == null || !lab.Active || damager == null || !__instance.IsLocalPlayer)
            return true;
        try
        {
            int percent = IsBoss(damager) ? lab.BossDamage : lab.MonsterDamage;
            if (percent <= 0)
            {
                // Count the hit once, then the usual invincibility frames so it isn't counted every tick.
                if (__instance.CanBeDamaged() && !Game1.eventUp)
                {
                    lab.RecordHit(__instance, damager, damage, 0, blocked: true);
                    __instance.temporarilyInvincible = true;
                    __instance.temporaryInvincibilityTimer = 0;
                    __instance.currentTemporaryInvincibilityDuration = 1200;
                }
                return false;
            }
            __state = (__instance.health, damage, true);
            damage = CombatDials.ScaledDamage(damage, percent);
        }
        catch (Exception ex)
        {
            lab.monitor.LogOnce($"Combat lab damage dial failed: {ex}", LogLevel.Error);
        }
        return true;
    }

    private static void AfterTakeDamage(Farmer __instance, Monster damager, (int Health, int Raw, bool Record) __state)
    {
        int taken = Math.Max(0, __state.Health - __instance.health);
        if (KeepAlive && __instance.IsLocalPlayer && __instance.health <= 0)
            __instance.health = 1;
        if (damager != null && __instance.IsLocalPlayer)
        {
            try
            {
                Observer?.Invoke(damager, __state.Raw, taken);
            }
            catch (Exception ex)
            {
                instance?.monitor.LogOnce($"Combat lab hit observer failed: {ex}", LogLevel.Error);
            }
        }
        var lab = instance;
        if (lab == null || !__state.Record)
            return;
        if (taken > 0)
            lab.RecordHit(__instance, damager!, __state.Raw, taken, blocked: false);
    }

    // ---------------------------------------------------------------- fight reports

    private sealed class Fight
    {
        public Monster Boss = null!;
        public GameLocation Location = null!;
        public FightRecord? Record;
        public int LastHealth;
        public int MaxSeen;
        public bool Fainted;
        public bool Started => Record != null;
    }

    private void TrackFights()
    {
        var here = Game1.currentLocation;
        if (here != null)
        {
            foreach (var m in here.characters.OfType<Monster>())
                if (IsBoss(m) && m.Health > 0 && !fights.ContainsKey(m))
                    fights[m] = new Fight { Boss = m, Location = here, LastHealth = m.Health, MaxSeen = m.MaxHealth };
        }

        bool paused = Game1.paused || Game1.activeClickableMenu != null || !Game1.shouldTimePass();
        double seconds = Game1.currentGameTime?.ElapsedGameTime.TotalSeconds ?? 0;
        foreach (var fight in fights.Values.ToList())
        {
            var m = fight.Boss;
            if (Game1.player.health <= 0)
                fight.Fainted = true;
            bool gone = m.Health <= 0 || !fight.Location.characters.Contains(m);
            if (gone)
            {
                if (m.Health < fight.LastHealth)
                    Dealt(fight, fight.LastHealth - Math.Max(0, m.Health));
                End(fight, m.Health <= 0 ? "Defeated" : "Gone");
                continue;
            }
            if (Game1.player.currentLocation != fight.Location)
            {
                End(fight, fight.Fainted ? "Fainted" : "Left the fight");
                continue;
            }
            fight.MaxSeen = Math.Max(fight.MaxSeen, m.MaxHealth);
            if (m.Health < fight.LastHealth)
                Dealt(fight, fight.LastHealth - m.Health);
            fight.LastHealth = m.Health;
            if (fight.Started && !paused)
                fight.Record!.Seconds += seconds;
        }
    }

    private void Dealt(Fight fight, int amount)
    {
        Start(fight);
        fight.Record!.DamageDealt += amount;
        fight.Record.HitsLanded++;
        fight.LastHealth = fight.Boss.Health;
    }

    private void Start(Fight fight)
    {
        if (fight.Record != null)
            return;
        var m = fight.Boss;
        string id = m.modData.TryGetValue(KeyBoss, out string? raw) ? raw : m.Name;
        var p = Game1.player;
        fight.Record = new FightRecord
        {
            BossId = id,
            BossName = m.displayName ?? id,
            Location = fight.Location.NameOrUniqueName,
            Difficulty = BaddiesDifficulty() ?? "?",
            BossHealthPercent = BossHealth,
            BossDamagePercent = BossDamage,
            MonsterDamagePercent = MonsterDamage,
            PlayerMaxHealth = p.maxHealth,
            Weapon = (p.CurrentTool as StardewValley.Tools.MeleeWeapon)?.DisplayName ?? p.CurrentTool?.DisplayName ?? "",
        };
    }

    private void RecordHit(Farmer who, Monster damager, int raw, int taken, bool blocked)
    {
        var location = who.currentLocation;
        Fight? fight = IsBoss(damager) && fights.TryGetValue(damager, out var own) ? own
            : fights.Values.FirstOrDefault(f => f.Location == location);
        if (fight == null)
            return;
        Start(fight);
        string source;
        if (damager == fight.Boss)
        {
            string state = damager.modData.TryGetValue(KeyState, out string? s) ? s : "";
            string attack = damager.modData.TryGetValue(KeyAttack, out string? a) ? a : "";
            source = state == "Attacking" && attack.Length > 0 && raw != damager.DamageToFarmer ? attack : "contact";
        }
        else
            source = IsBoss(damager) ? damager.displayName : "adds (" + damager.displayName + ")";
        fight.Record!.Hits.Add(new FightHit(fight.Record.Seconds, source, raw, taken, blocked));
        if (Game1.player.health <= 0)
            fight.Fainted = true;
    }

    private void End(Fight fight, string result)
    {
        fights.Remove(fight.Boss);
        var rec = fight.Record;
        if (rec == null)
            return; // never fought
        rec.Result = result;
        rec.BossMaxHealth = Math.Max(rec.BossMaxHealth, fight.MaxSeen);
        rec.Fainted = fight.Fainted ? 1 : 0;
        rec.File = BossFile(rec.BossId);
        Last = rec;
        if (!ReportsOn)
            return;
        foreach (string line in rec.Lines())
            monitor.Log("[fight] " + line, LogLevel.Info);
        Game1.addHUDMessage(new HUDMessage(rec.Headline(), HUDMessage.newQuest_type));
        try
        {
            bool fresh = !File.Exists(CsvPath);
            using var w = new StreamWriter(CsvPath, append: true);
            if (fresh)
                w.WriteLine(FightRecord.CsvHeader);
            w.WriteLine(rec.CsvLine(DateTime.Now));
        }
        catch (Exception ex)
        {
            monitor.Log($"Couldn't write {CsvPath}: {ex.Message}", LogLevel.Warn);
        }
    }

    /// <summary>Stardew Baddies' folder (SMAPI doesn't make it public, so by reflection), or null.</summary>
    private string? BaddiesFolder()
    {
        var info = helper.ModRegistry.Get(BaddiesId);
        return info?.GetType().GetProperty("DirectoryPath")?.GetValue(info) as string;
    }

    /// <summary>Stardew Baddies' difficulty from its config.json, or null.</summary>
    public string? BaddiesDifficulty() => BaddiesSetting("Difficulty");

    /// <summary>A value from Stardew Baddies' config.json (null when it can't be read).</summary>
    public string? BaddiesSetting(string name)
    {
        try
        {
            // The difficulty in play (a session can change it; config.json only has the saved one).
            if (helper.ModRegistry.IsLoaded(BaddiesId) && helper.ModRegistry.GetApi<IStardewBaddiesApi>(BaddiesId)?.GetDifficulty() is { Length: > 0 } live)
                return live;
            string? dir = BaddiesFolder();
            string path = dir == null ? "" : Path.Combine(dir, "config.json");
            if (!File.Exists(path))
                return null;
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path), new System.Text.Json.JsonDocumentOptions { CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true });
            return doc.RootElement.TryGetProperty(name, out var d) ? d.ToString() : null;
        }
        catch
        {
            return null;
        }
    }

    public const string AlchemyId = "afterian.StardewAlchemy";

    /// <summary>
    /// After every mod's GameLaunched: a Stardew Alchemy that doesn't add its Hollow Wolf through the test API yet still
    /// has its den practice command (alchemy_den), so the picker offers it through that.
    /// </summary>
    public void AddKnownModBosses()
    {
        if (!helper.ModRegistry.IsLoaded(AlchemyId) || ModBossFights.Has("Stardew Alchemy"))
            return;
        ModBossFights.Add("alchemy:hollow-wolf", "Hollow Wolf", "Stardew Alchemy", () =>
        {
            if (!ConsoleBridge.Run(monitor, "alchemy_den"))
                Say("Stardew Alchemy has no 'alchemy_den' command (an older version?).", error: true);
        }, spawn: null);
        monitor.Log("Combat lab boss picker: added Stardew Alchemy's Hollow Wolf (alchemy_den).", LogLevel.Trace);
    }

    /// <summary>Fills the boss picker from Stardew Baddies' boss files (just Mudmaw without Baddies).</summary>
    public void LoadBossList()
    {
        var files = new List<BossFileValues>();
        try
        {
            string? dir = BaddiesFolder();
            string folder = dir == null ? "" : Path.Combine(dir, "assets", "bosses");
            if (Directory.Exists(folder))
                foreach (string file in Directory.GetFiles(folder, "*.json"))
                    if (BossFileReader.Read("assets/bosses/" + Path.GetFileName(file), File.ReadAllText(file)) is { } f)
                        files.Add(f);
        }
        catch (Exception ex)
        {
            monitor.Log($"Couldn't read the boss files: {ex.Message}", LogLevel.Trace);
        }
        TestBosses.Set(files);
        monitor.Log($"Combat lab boss picker: {string.Join(", ", TestBosses.Labels)}.", LogLevel.Trace);
    }

    /// <summary>The boss the picker points at.</summary>
    public TestBoss ChosenBoss => TestBosses.Find(config.TestBoss);

    /// <summary>Takes you to the chosen boss with it reset: its mine floor, or its world spot (brought out today).</summary>
    public void FightChosen()
    {
        var boss = ChosenBoss;
        Heal();
        if (boss.FromMod)
        {
            if (ModBossFights.For(boss.Id) is not { } fromMod)
            {
                Say($"{boss.Mod} isn't loaded.", error: true);
                return;
            }
            try
            {
                fromMod.Fight();
            }
            catch (Exception ex)
            {
                Say($"{boss.Mod} couldn't start the fight: {ex.Message}", error: true);
            }
            return;
        }
        if (boss.MineLevel > 0)
        {
            if (!RunBaddies("baddies_floor", boss.MineLevel.ToString()))
                return;
        }
        else if (!RunBaddies("baddies_world", boss.Id))
            return;
        Say($"Going to {boss.Label}.");
    }

    public BossFileValues? BossFile(string bossId)
    {
        try
        {
            string? dir = BaddiesFolder();
            string folder = dir == null ? "" : Path.Combine(dir, "assets", "bosses");
            if (!Directory.Exists(folder))
                return null;
            foreach (string file in Directory.GetFiles(folder, "*.json"))
            {
                string json = File.ReadAllText(file);
                if (string.Equals(BossFileReader.IdOf(json), bossId, StringComparison.OrdinalIgnoreCase))
                    return BossFileReader.Read("assets/bosses/" + Path.GetFileName(file), json);
            }
        }
        catch (Exception ex)
        {
            monitor.Log($"Couldn't read the boss files: {ex.Message}", LogLevel.Trace);
        }
        return null;
    }

    // ---------------------------------------------------------------- health overlay

    /// <summary>The text over a monster: health, and for a boss what it's doing.</summary>
    public static string LabelFor(Monster m)
    {
        string text = $"{m.Health}/{m.MaxHealth}";
        if (!IsBoss(m))
            return text;
        string state = m.modData.TryGetValue(KeyState, out string? s) ? s : "";
        string attack = m.modData.TryGetValue(KeyAttack, out string? a) ? a : "";
        string poise = m.modData.TryGetValue(KeyPoise, out string? p) ? p : "";
        return text + "\n" + state + (attack.Length > 0 ? ": " + attack : "") + (poise.Length > 0 ? $" (stagger {poise}%)" : "");
    }

    private void OnRenderedWorld(object? sender, RenderedWorldEventArgs e)
    {
        if (!OverlayOn || Game1.currentLocation == null)
            return;
        var font = Game1.smallFont;
        foreach (var m in Game1.currentLocation.characters.OfType<Monster>())
        {
            if (m.Health <= 0 || m.IsInvisible)
                continue;
            string[] lines = LabelFor(m).Split('\n');
            var box = m.GetBoundingBox();
            float y = box.Top - 40 - (IsBoss(m) ? 64 * m.Scale : 0) - (lines.Length - 1) * 32;
            foreach (string line in lines)
            {
                var size = font.MeasureString(line);
                var at = Game1.GlobalToLocal(Game1.viewport, new Vector2(box.Center.X - size.X / 2, y));
                Utility.drawTextWithShadow(e.SpriteBatch, line, font, at, IsBoss(m) ? Color.Gold : Color.White);
                y += 32;
            }
        }
    }

    // ---------------------------------------------------------------- actions (buttons and commands)

    private bool Ready(bool hostOnly = true)
    {
        string? problem = !Context.IsWorldReady ? "Load a save first."
            : !Active ? "Turn on Debug tools in the Mod Master settings first."
            : hostOnly && !Context.IsMainPlayer ? "Only the host can do that."
            : null;
        if (problem == null)
            return true;
        Say(problem, error: true);
        return false;
    }

    private void Say(string text, bool error = false)
    {
        monitor.Log(text, error ? LogLevel.Warn : LogLevel.Info);
        if (Context.IsWorldReady)
            Game1.addHUDMessage(new HUDMessage(text, error ? HUDMessage.error_type : HUDMessage.newQuest_type));
    }

    private bool RunBaddies(string command, params string[] args)
    {
        if (!BaddiesLoaded(helper))
        {
            Say("Stardew Baddies isn't installed.", error: true);
            return false;
        }
        if (!ConsoleBridge.Run(monitor, command, args))
        {
            Say($"Stardew Baddies has no '{command}' command (an older version?).", error: true);
            return false;
        }
        return true;
    }

    public void Heal()
    {
        var p = Game1.player;
        p.health = p.maxHealth;
        p.Stamina = p.MaxStamina;
    }

    /// <summary>The nearest live boss in the current location.</summary>
    public static Monster? NearestBoss() => Game1.currentLocation?.characters.OfType<Monster>()
        .Where(m => IsBoss(m) && m.Health > 0)
        .OrderBy(m => Vector2.Distance(m.Position, Game1.player.Position))
        .FirstOrDefault();

    public bool SetBossHealth(int percent)
    {
        var boss = NearestBoss();
        if (boss == null)
        {
            Say("No boss here.", error: true);
            return false;
        }
        boss.Health = Math.Clamp((int)Math.Round(boss.MaxHealth * percent / 100.0), 1, boss.MaxHealth);
        Say($"{boss.displayName}: health {boss.Health}/{boss.MaxHealth}.");
        return true;
    }

    /// <summary>Monster kinds smm_spawn knows, by short name.</summary>
    private static readonly Dictionary<string, Func<Vector2, Monster>> Kinds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["slime"] = p => new GreenSlime(p, 0),
        ["frostslime"] = p => new GreenSlime(p, 40),
        ["redslime"] = p => new GreenSlime(p, 80),
        ["bat"] = p => new Bat(p, 0),
        ["frostbat"] = p => new Bat(p, 40),
        ["lavabat"] = p => new Bat(p, 80),
        ["bug"] = p => new Bug(p, 0),
        ["fly"] = p => new Fly(p),
        ["grub"] = p => new Grub(p),
        ["crab"] = p => new RockCrab(p),
        ["golem"] = p => new RockGolem(p, 0),
        ["duggy"] = p => new Duggy(p),
        ["dust"] = p => new DustSpirit(p),
        ["ghost"] = p => new Ghost(p),
        ["skeleton"] = p => new Skeleton(p),
        ["mage"] = p => new Skeleton(p, isMage: true),
        ["brute"] = p => new ShadowBrute(p),
        ["shaman"] = p => new ShadowShaman(p),
        ["mummy"] = p => new Mummy(p),
        ["serpent"] = p => new Serpent(p),
    };

    public List<Monster> Spawn(string kind, int count)
    {
        var made = new List<Monster>();
        if (!Kinds.TryGetValue(kind, out var make))
            return made;
        var p = Game1.player;
        Vector2 ahead = p.Tile + Utility.DirectionsTileVectors[p.FacingDirection] * 3;
        for (int i = 0; i < count; i++)
        {
            var m = make((ahead + new Vector2(i % 3 - 1, i / 3)) * Game1.tileSize);
            m.focusedOnFarmers = true;
            Game1.currentLocation.characters.Add(m);
            made.Add(m);
        }
        return made;
    }

    public int ClearMonsters()
    {
        var loc = Game1.currentLocation;
        var gone = loc.characters.OfType<Monster>().Where(m => !IsBoss(m)).ToList();
        foreach (var m in gone)
            loc.characters.Remove(m);
        return gone.Count;
    }

    private void ShowLastReport()
    {
        if (Last == null)
        {
            Say("No boss fight yet this session.", error: true);
            return;
        }
        foreach (string line in Last.Lines())
            monitor.Log("[fight] " + line, LogLevel.Info);
        Game1.drawObjectDialogue(string.Join(" ", Last.Lines()));
    }

    /// <summary>The settings menu's Combat lab buttons (shown while Debug tools is on).</summary>
    public List<(string Label, string Tooltip, Action Run)> Actions() => new List<(string Label, string Tooltip, Action Run)>
    {
        (ButtonFloor10, "Heals you and takes you to the boss picked in 'Boss to test', reset: a mine boss on its floor, a world boss at its spot (brought out today). Needs Stardew Baddies.", () =>
        {
            if (!Ready()) return;
            Game1.exitActiveMenu();
            FightChosen();
        }),
        (ButtonSpawnBoss, "Puts the boss picked in 'Boss to test' a few tiles in front of you, wherever you are. It wakes when you walk up to it. Needs Stardew Baddies.", () =>
        {
            if (!Ready()) return;
            Game1.exitActiveMenu();
            var chosen = ChosenBoss;
            if (!chosen.FromMod)
                RunBaddies("baddies_spawn", chosen.Id);
            else if (ModBossFights.For(chosen.Id)?.Spawn is { } spawn)
                spawn();
            else
                Say($"{chosen.Label} has its own arena: use '{ButtonFloor10}'.", error: true);
        }),
        (ButtonHalfHealth, "Puts the nearest boss at half health, so you can test its second phase straight away.", () =>
        {
            if (!Ready()) return;
            Game1.exitActiveMenu();
            SetBossHealth(50);
        }),
        (ButtonHeal, "Fills your health and energy.", () =>
        {
            if (!Ready(hostOnly: false)) return;
            Heal();
            Say("Healed.");
        }),
        (ButtonSlimes, "Puts three green slimes in front of you, to try the monster dials and your weapon.", () =>
        {
            if (!Ready()) return;
            Game1.exitActiveMenu();
            Spawn("slime", 3);
        }),
        (ButtonClear, "Removes every monster here except bosses (handy when a boss's adds pile up).", () =>
        {
            if (!Ready()) return;
            Say($"Removed {ClearMonsters()} monster(s).");
        }),
        (ButtonZones, "Writes the attack name, beat and time on every boss danger zone. Needs Stardew Baddies.", () =>
        {
            if (!Ready(hostOnly: false)) return;
            RunBaddies("baddies_zones");
        }),
        (ButtonReport, "Shows the report of the last boss fight: time, damage dealt and taken, hits by attack, and the boss file values your dials add up to.", () =>
        {
            if (!Context.IsWorldReady) return;
            Game1.exitActiveMenu();
            ShowLastReport();
        }),
    }.Concat(ModBossFights.Tools).ToList();

    private void RegisterCommands()
    {
        var c = helper.ConsoleCommands;
        c.Add("smm_combat",
            "Combat lab dials (need Debug tools on). Usage:\n"
            + "  smm_combat                      show the dials\n"
            + "  smm_combat boss-hp <percent>    boss health, e.g. 50\n"
            + "  smm_combat boss-dmg <percent>   damage bosses deal you (0 = none)\n"
            + "  smm_combat hp <percent>         every other monster's health\n"
            + "  smm_combat dmg <percent>        damage other monsters deal you (0 = none)\n"
            + "  smm_combat god                  no damage from anything\n"
            + "  smm_combat reset                every dial back to 100%",
            (_, args) => CombatCommand(args));
        c.Add("smm_heal", "Fill your health and energy (needs Debug tools on).", (_, _) => { if (Ready(hostOnly: false)) { Heal(); monitor.Log("Healed.", LogLevel.Info); } });
        c.Add("smm_mine", "Go to a mine level (needs Debug tools on). Usage: smm_mine <level>, e.g. smm_mine 10", (_, args) =>
        {
            if (!Ready(hostOnly: false)) return;
            if (args.Length == 0 || !int.TryParse(args[0], out int level) || level < 1) { monitor.Log("Usage: smm_mine <level>", LogLevel.Warn); return; }
            Game1.enterMine(level);
        });
        c.Add("smm_spawn", $"Spawn monsters in front of you (needs Debug tools on). Usage: smm_spawn <kind> [count]. Kinds: {string.Join(", ", Kinds.Keys)}", (_, args) =>
        {
            if (!Ready()) return;
            if (args.Length == 0 || !Kinds.ContainsKey(args[0])) { monitor.Log($"Usage: smm_spawn <kind> [count]. Kinds: {string.Join(", ", Kinds.Keys)}", LogLevel.Warn); return; }
            int count = args.Length > 1 && int.TryParse(args[1], out int n) ? Math.Clamp(n, 1, 30) : 1;
            monitor.Log($"Spawned {Spawn(args[0], count).Count} {args[0]}.", LogLevel.Info);
        });
        c.Add("smm_clear", "Remove every monster here except bosses (needs Debug tools on).", (_, _) => { if (Ready()) monitor.Log($"Removed {ClearMonsters()} monster(s).", LogLevel.Info); });
        c.Add("smm_monsters", "List the monsters here: health, damage, boss tags and the dial applied.", (_, _) =>
        {
            if (!Context.IsWorldReady) return;
            var list = Game1.currentLocation.characters.OfType<Monster>().ToList();
            monitor.Log($"{list.Count} monster(s) in {Game1.currentLocation.NameOrUniqueName}:", LogLevel.Info);
            foreach (var m in list)
            {
                string applied = m.modData.TryGetValue(KeyApplied, out string? a) ? a + "%" : "100%";
                string tags = string.Join(" ", m.modData.Keys.Where(k => k.StartsWith(BaddiesId + "/")).Select(k => k[(BaddiesId.Length + 1)..] + "=" + m.modData[k]).Take(6));
                monitor.Log($"  {m.displayName} at {m.Tile}: {m.Health}/{m.MaxHealth} health, {m.DamageToFarmer} contact damage, dial {applied}{(tags.Length > 0 ? ", " + tags : "")}", LogLevel.Info);
            }
        });
        c.Add("smm_boss_health", "Set the nearest boss's health to a percent of its max (needs Debug tools on). Usage: smm_boss_health 50", (_, args) =>
        {
            if (!Ready()) return;
            SetBossHealth(args.Length > 0 && int.TryParse(args[0], out int pct) ? Math.Clamp(pct, 1, 100) : 50);
        });
        c.Add("smm_fight", "Show the report of the last boss fight (also saved in fight-log.csv in the Mod Master folder).", (_, _) =>
        {
            if (Last == null) { monitor.Log("No boss fight yet this session.", LogLevel.Info); return; }
            foreach (string line in Last.Lines())
                monitor.Log(line, LogLevel.Info);
        });
    }

    private void CombatCommand(string[] args)
    {
        if (args.Length > 0)
        {
            if (!config.DebugTools)
            {
                monitor.Log("Turn on Debug tools in the Mod Master settings first.", LogLevel.Warn);
                return;
            }
            string what = args[0].ToLowerInvariant().Replace("_", "-");
            int value = args.Length > 1 && int.TryParse(args[1].TrimEnd('%'), out int v) ? v : -1;
            switch (what)
            {
                case "reset":
                    config.BossHealthPercent = config.BossDamagePercent = config.MonsterHealthPercent = config.MonsterDamagePercent = 100;
                    break;
                case "god":
                    config.BossDamagePercent = config.MonsterDamagePercent = 0;
                    break;
                case "boss-hp" or "bosshp" when value >= 0:
                    SettingsCatalog.Get(nameof(ModConfig.BossHealthPercent)).SetNumber(config, value);
                    break;
                case "boss-dmg" or "bossdmg" when value >= 0:
                    SettingsCatalog.Get(nameof(ModConfig.BossDamagePercent)).SetNumber(config, value);
                    break;
                case "hp" when value >= 0:
                    SettingsCatalog.Get(nameof(ModConfig.MonsterHealthPercent)).SetNumber(config, value);
                    break;
                case "dmg" when value >= 0:
                    SettingsCatalog.Get(nameof(ModConfig.MonsterDamagePercent)).SetNumber(config, value);
                    break;
                default:
                    monitor.Log("Usage: smm_combat [boss-hp|boss-dmg|hp|dmg <percent>] | god | reset", LogLevel.Warn);
                    return;
            }
            save();
        }
        monitor.Log($"Combat lab {(Active ? "on" : "off (turn on Debug tools)")}: boss health {config.BossHealthPercent}%, boss damage {config.BossDamagePercent}%, "
            + $"monster health {config.MonsterHealthPercent}%, monster damage {config.MonsterDamagePercent}%, health numbers {(config.ShowMonsterHealth ? "on" : "off")}, "
            + $"fight reports {(config.FightReports ? "on" : "off")}. Stardew Baddies {(BaddiesLoaded(helper) ? "loaded" : "not installed")}.", LogLevel.Info);
    }
}
