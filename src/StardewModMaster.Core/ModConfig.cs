namespace StardewModMaster.Core;

/// <summary>
/// Player settings, saved as config.json in the mod folder (the Deck launcher keeps it across updates).
/// Every setting here must also be listed in <see cref="SettingsCatalog"/>, which is what the in-game
/// menus show; a test fails if one is missing.
/// </summary>
public sealed class ModConfig
{
    /// <summary>Key(s) that open the Mod Master settings menu, in SMAPI keybind format.</summary>
    public string MenuKey { get; set; } = "F8, LeftStick + RightStick";

    /// <summary>Extra walking/running speed, 0 = off. 1 is about a coffee.</summary>
    public int SpeedBonus { get; set; } = 1;

    /// <summary>An elevator in the Skull Cavern, like the Mines one: every 5 levels up to 100, then every 50.</summary>
    public bool SkullCavernElevator { get; set; } = true;

    /// <summary>Fainting (in the mines or anywhere) doesn't cost any items or gold.</summary>
    public bool KeepItemsOnDeath { get; set; } = true;

    /// <summary>Every morning, pet all farm animals that nobody has petted yet (like the Auto-Petter).</summary>
    public bool AutoPetAnimals { get; set; } = false;

    /// <summary>Every morning, fill every pet water bowl.</summary>
    public bool FillPetBowls { get; set; } = false;

    /// <summary>Fences never fall apart: every morning they are repaired to full health.</summary>
    public bool NoFenceDecay { get; set; } = false;

    /// <summary>Every morning, water every tilled tile that has a crop.</summary>
    public bool WaterCropsEachMorning { get; set; } = false;

    /// <summary>Krobus sells the Auto-Petter (200,000g) in his shop in the sewers.</summary>
    public bool AutoPetterAtKrobus { get; set; } = true;

    /// <summary>Creative mode: the settings menu shows a free catalog for every mod that adds items, and the base game.</summary>
    public bool CreativeMode { get; set; } = false;

    /// <summary>Show a short message with the mod pack's builds when a save loads.</summary>
    public bool ShowPackOnLoad { get; set; } = true;

    /// <summary>
    /// Debug tools for fixing the pack: the Debug section in the settings menu (pack check, debug report,
    /// play-tester) and the smm_give cheat. Off by default; the console's smm_report and smm_selftest always work.
    /// </summary>
    public bool DebugTools { get; set; } = false;

    // ---- Combat lab: play-test dials for combat mods (Stardew Baddies). They only work while Debug tools is on. ----

    /// <summary>Boss health, in percent of what the boss mod gives it (Stardew Baddies bosses).</summary>
    public int BossHealthPercent { get; set; } = 100;

    /// <summary>Damage bosses deal to you, in percent. 0 = they can't hurt you.</summary>
    public int BossDamagePercent { get; set; } = 100;

    /// <summary>Health of every other monster (vanilla monsters, elites, a boss's adds), in percent.</summary>
    public int MonsterHealthPercent { get; set; } = 100;

    /// <summary>Damage every other monster deals to you, in percent. 0 = they can't hurt you.</summary>
    public int MonsterDamagePercent { get; set; } = 100;

    /// <summary>The Stardew Baddies boss the Combat lab's fight and spawn buttons use (its boss file Id).</summary>
    public string TestBoss { get; set; } = "Mudmaw";

    /// <summary>Health numbers over every monster, and a boss's state and attack.</summary>
    public bool ShowMonsterHealth { get; set; } = false;

    /// <summary>After each boss fight: a summary on screen and a line in fight-log.csv.</summary>
    public bool FightReports { get; set; } = true;

    /// <summary>
    /// The 2026-11-28 change of defaults: the morning chores (pet animals, fill pet bowls, fences never
    /// break, water crops) start off. Applied once to configs made before it (see ModEntry).
    /// </summary>
    public const string ChoresOffMarker = "defaults-2026-11-28-chores-off";

    public void TurnChoresOff()
    {
        AutoPetAnimals = FillPetBowls = NoFenceDecay = WaterCropsEachMorning = false;
    }

    /// <summary>Puts every value back inside its allowed range (a hand-edited config.json can hold anything).</summary>
    public bool Normalize()
    {
        bool changed = false;
        foreach (var s in SettingsCatalog.All)
        {
            if (s.Kind != SettingKind.Number)
                continue;
            int v = s.GetNumber(this);
            int clamped = Math.Clamp(v, s.Min, s.Max);
            if (clamped != v)
            {
                s.SetNumber(this, clamped);
                changed = true;
            }
        }
        if (string.IsNullOrWhiteSpace(MenuKey))
        {
            MenuKey = new ModConfig().MenuKey;
            changed = true;
        }
        return changed;
    }

    /// <summary>Copies every setting from <paramref name="from"/> (used by "reset to defaults").</summary>
    public void CopyFrom(ModConfig from)
    {
        foreach (var s in SettingsCatalog.All)
            s.CopyValue(from, this);
    }
}
