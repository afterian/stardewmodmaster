namespace StardewModMaster.Core;

public enum SettingKind { Toggle, Number, Keybind }

/// <summary>One setting as the menus show it. Getters and setters work on a <see cref="ModConfig"/>.</summary>
public sealed class SettingDef
{
    private readonly Func<ModConfig, object> get;
    private readonly Action<ModConfig, object> set;

    private SettingDef(string id, string section, string name, string tooltip, SettingKind kind, int min, int max,
        Func<ModConfig, object> get, Action<ModConfig, object> set, int step = 1, string suffix = "", string zeroText = "Off",
        Func<IReadOnlyList<string>>? choices = null)
    {
        Id = id; Section = section; Name = name; Tooltip = tooltip; Kind = kind; Min = min; this.max = max;
        Step = step; Suffix = suffix; ZeroText = zeroText;
        this.get = get; this.set = set; this.choices = choices;
    }

    private readonly int max;
    private readonly Func<IReadOnlyList<string>>? choices;

    /// <summary>For a pick-one-of-a-list setting (the number is the position in the list): the names, else null.</summary>
    public IReadOnlyList<string>? Choices => choices?.Invoke();

    /// <summary>The <see cref="ModConfig"/> property name.</summary>
    public string Id { get; }
    public string Section { get; }
    public string Name { get; }
    public string Tooltip { get; }
    public SettingKind Kind { get; }
    public int Min { get; }
    public int Max => choices != null ? Math.Max(0, choices().Count - 1) : max;

    /// <summary>How much one arrow click changes a number.</summary>
    public int Step { get; }

    /// <summary>Shown after a number, e.g. "%".</summary>
    public string Suffix { get; }

    /// <summary>Shown instead of 0 when 0 is allowed.</summary>
    public string ZeroText { get; }

    /// <summary>Only shown in the built-in menu while Debug tools is on (the Combat lab).</summary>
    public bool DebugOnly => Section == SettingsCatalog.CombatLab;

    /// <summary>The value one arrow click away (delta -1 or +1), snapped to the step and kept in range.</summary>
    public int Stepped(int value, int delta)
    {
        int next = delta > 0 ? (value / Step + 1) * Step : ((value + Step - 1) / Step - 1) * Step;
        return Math.Clamp(next, Min, Max);
    }

    public bool GetToggle(ModConfig c) => (bool)get(c);
    public void SetToggle(ModConfig c, bool v) => set(c, v);
    public int GetNumber(ModConfig c) => (int)get(c);
    public void SetNumber(ModConfig c, int v) => set(c, Math.Clamp(v, Min, Max));
    public string GetText(ModConfig c) => (string)get(c);
    public void SetText(ModConfig c, string v) => set(c, v);
    public void CopyValue(ModConfig from, ModConfig to) => set(to, get(from));

    /// <summary>The value as the menu shows it.</summary>
    public string Display(ModConfig c) => Kind switch
    {
        SettingKind.Toggle => GetToggle(c) ? "On" : "Off",
        SettingKind.Number => DisplayNumber(GetNumber(c)),
        _ => GetText(c),
    };

    public string DisplayNumber(int v)
    {
        if (Choices is { } names)
            return names.Count == 0 ? "-" : names[Math.Clamp(v, 0, names.Count - 1)];
        return v == 0 && Min == 0 ? ZeroText : v + Suffix;
    }

    internal static SettingDef Toggle(string id, string section, string name, string tooltip, Func<ModConfig, bool> get, Action<ModConfig, bool> set)
        => new(id, section, name, tooltip, SettingKind.Toggle, 0, 1, c => get(c), (c, v) => set(c, (bool)v));

    internal static SettingDef Number(string id, string section, string name, string tooltip, int min, int max, Func<ModConfig, int> get, Action<ModConfig, int> set)
        => new(id, section, name, tooltip, SettingKind.Number, min, max, c => get(c), (c, v) => set(c, (int)v));

    internal static SettingDef Percent(string id, string section, string name, string tooltip, int min, int max, string zeroText, Func<ModConfig, int> get, Action<ModConfig, int> set)
        => new(id, section, name, tooltip, SettingKind.Number, min, max, c => get(c), (c, v) => set(c, (int)v), step: 10, suffix: "%", zeroText: zeroText);

    /// <summary>Pick one name from a list with the arrows; get and set work on the position in the list.</summary>
    internal static SettingDef Choice(string id, string section, string name, string tooltip, Func<IReadOnlyList<string>> choices, Func<ModConfig, int> get, Action<ModConfig, int> set)
        => new(id, section, name, tooltip, SettingKind.Number, 0, 0, c => get(c), (c, v) => set(c, (int)v), choices: choices);

    internal static SettingDef Keybind(string id, string section, string name, string tooltip, Func<ModConfig, string> get, Action<ModConfig, string> set)
        => new(id, section, name, tooltip, SettingKind.Keybind, 0, 0, c => get(c), (c, v) => set(c, (string)v));
}

/// <summary>
/// Every Mod Master setting, in menu order. Both the built-in settings menu and Generic Mod Config
/// Menu are built from this list, so a new tweak only needs a config property and one line here.
/// </summary>
public static class SettingsCatalog
{
    public const string General = "General";
    public const string Farm = "Farm (host only in multiplayer)";
    public const string Player = "Player";
    public const string Shops = "Shops";
    public const string Creative = "Creative";
    public const string Debug = "Debug";
    public const string CombatLab = "Combat lab (play-testing, needs Debug tools)";

    public static IReadOnlyList<SettingDef> All { get; } = new[]
    {
        SettingDef.Keybind(nameof(ModConfig.MenuKey), General, "Open this menu",
            "Key or button combo that opens the Mod Master settings. Change it in Generic Mod Config Menu or config.json.",
            c => c.MenuKey, (c, v) => c.MenuKey = v),
        SettingDef.Toggle(nameof(ModConfig.ShowPackOnLoad), General, "Show mod pack on load",
            "When a save loads, show which mods of the pack are installed and their build numbers.",
            c => c.ShowPackOnLoad, (c, v) => c.ShowPackOnLoad = v),

        SettingDef.Number(nameof(ModConfig.SpeedBonus), Player, "Speed bonus",
            "Extra walking and running speed. 0 turns it off; 1 is about the same as a coffee.",
            0, 5, c => c.SpeedBonus, (c, v) => c.SpeedBonus = v),
        SettingDef.Toggle(nameof(ModConfig.KeepItemsOnDeath), Player, "Keep items when you faint",
            "Fainting doesn't cost any items or gold: whatever the game takes is given back when you wake up.",
            c => c.KeepItemsOnDeath, (c, v) => c.KeepItemsOnDeath = v),
        SettingDef.Toggle(nameof(ModConfig.SkullCavernElevator), Player, "Skull Cavern elevator",
            "Going into the Skull Cavern opens an elevator like the Mines one: a stop every 5 levels up to 100, then every 50, down to the deepest level you've reached.",
            c => c.SkullCavernElevator, (c, v) => c.SkullCavernElevator = v),

        SettingDef.Toggle(nameof(ModConfig.AutoPetAnimals), Farm, "Pet animals each morning",
            "Every morning, pets every farm animal nobody has petted yet, like an Auto-Petter in every building.",
            c => c.AutoPetAnimals, (c, v) => c.AutoPetAnimals = v),
        SettingDef.Toggle(nameof(ModConfig.FillPetBowls), Farm, "Fill pet bowls each morning",
            "Every morning, fills every pet water bowl.",
            c => c.FillPetBowls, (c, v) => c.FillPetBowls = v),
        SettingDef.Toggle(nameof(ModConfig.NoFenceDecay), Farm, "Fences never break",
            "Every morning, repairs every fence and gate to full health.",
            c => c.NoFenceDecay, (c, v) => c.NoFenceDecay = v),
        SettingDef.Toggle(nameof(ModConfig.WaterCropsEachMorning), Farm, "Water crops each morning",
            "Every morning, waters every tilled tile that has a crop, everywhere.",
            c => c.WaterCropsEachMorning, (c, v) => c.WaterCropsEachMorning = v),

        SettingDef.Toggle(nameof(ModConfig.AutoPetterAtKrobus), Shops, "Auto-Petter at Krobus",
            "Krobus sells the Auto-Petter in his shop in the sewers, for 200,000g.",
            c => c.AutoPetterAtKrobus, (c, v) => c.AutoPetterAtKrobus = v),

        SettingDef.Toggle(nameof(ModConfig.CreativeMode), Creative, "Creative mode",
            "Shows a free catalog here for every mod that adds items, and one for the base game. Everything in them costs 0g.",
            c => c.CreativeMode, (c, v) => c.CreativeMode = v),

        SettingDef.Toggle(nameof(ModConfig.DebugTools), Debug, "Debug tools",
            "Shows buttons here to check the mod pack, write a debug report and run the play-tester, and turns on the smm_give cheat.",
            c => c.DebugTools, (c, v) => c.DebugTools = v),

        SettingDef.Percent(nameof(ModConfig.BossHealthPercent), CombatLab, "Boss health",
            "Health of Stardew Baddies bosses, in percent of what the boss file gives them. Applies to live bosses too. Only while Debug tools is on.",
            10, 500, "Off", c => c.BossHealthPercent, (c, v) => c.BossHealthPercent = v),
        SettingDef.Percent(nameof(ModConfig.BossDamagePercent), CombatLab, "Boss damage to you",
            "Damage bosses deal you, in percent. 0 = no damage (hits are still counted in the fight report). Only while Debug tools is on.",
            0, 500, "No damage", c => c.BossDamagePercent, (c, v) => c.BossDamagePercent = v),
        SettingDef.Percent(nameof(ModConfig.MonsterHealthPercent), CombatLab, "Monster health",
            "Health of every other monster: vanilla ones, elites and a boss's adds, in percent. Only while Debug tools is on.",
            10, 500, "Off", c => c.MonsterHealthPercent, (c, v) => c.MonsterHealthPercent = v),
        SettingDef.Percent(nameof(ModConfig.MonsterDamagePercent), CombatLab, "Monster damage to you",
            "Damage every other monster deals you, in percent. 0 = no damage. Only while Debug tools is on.",
            0, 500, "No damage", c => c.MonsterDamagePercent, (c, v) => c.MonsterDamagePercent = v),
        SettingDef.Choice(nameof(ModConfig.TestBoss), CombatLab, "Boss to test",
            "Which Stardew Baddies boss the buttons below fight or spawn: every mine boss (floors 10-120) and every world boss. Only while Debug tools is on.",
            () => TestBosses.Labels, c => TestBosses.IndexOf(c.TestBoss), (c, v) => c.TestBoss = TestBosses.IdAt(v)),
        SettingDef.Toggle(nameof(ModConfig.ShowMonsterHealth), CombatLab, "Show monster health",
            "Health numbers over every monster; over a boss also what it's doing (asleep, attack name, staggered). Only while Debug tools is on.",
            c => c.ShowMonsterHealth, (c, v) => c.ShowMonsterHealth = v),
        SettingDef.Toggle(nameof(ModConfig.FightReports), CombatLab, "Fight reports",
            "After each boss fight: time, damage dealt and taken, every hit by attack, and the boss file values your dials add up to. Shown on screen and saved to fight-log.csv in the Mod Master folder.",
            c => c.FightReports, (c, v) => c.FightReports = v),
    };

    public static SettingDef Get(string id) => All.First(s => s.Id == id);
}
