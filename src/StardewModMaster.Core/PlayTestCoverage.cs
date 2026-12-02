namespace StardewModMaster.Core;

/// <summary>One thing a player can do or get, and the in-game play-test scenarios that exercise it.</summary>
public sealed record PlayTestFeature(string Id, string What, IReadOnlyList<string> Scenarios);

/// <summary>
/// The play-tester's coverage list. Like unit tests for code, every feature ships with a simulated play test:
/// `dotnet test` fails if a setting in <see cref="SettingsCatalog"/> has no entry here, and the in-game
/// `coverage` scenario fails if a scenario named here doesn't exist in the play-tester.
/// <para>Ids: <c>setting:&lt;ModConfig property&gt;</c>, and feature names.</para>
/// </summary>
public static class PlayTestCoverage
{
    /// <summary>Every scenario id the play-tester has (kept in step with Scenarios.All by the `coverage` scenario).</summary>
    public static readonly IReadOnlyList<string> ScenarioIds = new[]
    {
        "coverage", "startup", "pack", "online", "settings-menu", "speed", "morning", "morning-farm", "krobus-shop", "skull-elevator", "keep-items", "creative", "combat-lab", "report", "test-api", "render-api", "boss-trials",
        "baddies-floor10", "baddies-dodge", "baddies-hits", "baddies-kill",
        "test-api-v4-progress", "test-api-v4-progress-back", "test-api-v4-event", "test-api-v4-event-errors", "test-api-v4-talk", "test-api-v4-time", "test-api-v4-record", "test-api-v4-export", "cutscene", "cutscene-lab",
    };

    private static PlayTestFeature F(string id, string what, params string[] scenarios) => new(id, what, scenarios);

    public static IReadOnlyList<PlayTestFeature> Features { get; } = new[]
    {
        F("setting:MenuKey", "Settings menu opens, toggles and number arrows change and save the config", "settings-menu"),
        F("setting:ShowPackOnLoad", "Pack summary lists the loaded pack mods", "pack"),
        F("setting:SpeedBonus", "Speed buff follows the setting: on, changed, off", "speed"),
        F("setting:AutoPetAnimals", "Unpetted animals get petted in the morning; off leaves them", "morning", "morning-farm"),
        F("setting:FillPetBowls", "Every pet bowl on the farm is full after the morning pass", "morning-farm"),
        F("setting:NoFenceDecay", "A worn fence is repaired to full in the morning; off leaves it", "morning", "morning-farm"),
        F("setting:WaterCropsEachMorning", "Dry crops get watered in the morning; off leaves them", "morning"),
        F("setting:AutoPetterAtKrobus", "Krobus's shop sells the Auto-Petter for 200,000g, and buying one works; off takes it out", "krobus-shop"),
        F("setting:CreativeMode", "Creative mode shows a catalog per mod and the base game; a catalog opens with everything free and taking an item costs nothing; off hides them", "creative"),
        F("setting:KeepItemsOnDeath", "Fainting in the mines keeps every item and all the gold; nothing is left for Marlon to sell back", "keep-items"),
        F("setting:SkullCavernElevator", "Going into the Skull Cavern opens the elevator with every stop reached (every 5 to 100, then every 50); a stop rides down to that level; off opens nothing", "skull-elevator"),
        F("setting:DebugTools", "Debug report is written with the pack, online and error details", "report"),
        F("setting:BossHealthPercent", "A boss's max health follows the dial (and the boss bar's); the monster dial leaves it alone", "combat-lab"),
        F("setting:BossDamagePercent", "A boss's hit at 0% takes nothing but is counted in the fight report", "combat-lab"),
        F("setting:MonsterHealthPercent", "A monster's max health follows the dial from its own max; Debug tools off puts it back", "combat-lab"),
        F("setting:MonsterDamagePercent", "The same hit hurts more at 300% than 100%, nothing at 0%; Debug tools off ignores the dial", "combat-lab"),
        F("setting:TestBoss", "The boss picker lists every Baddies boss file (mine by floor, then world); the arrows change the pick; the fight and spawn buttons use it", "combat-lab"),
        F("setting:ShowMonsterHealth", "The overlay label shows a monster's health; off hides it", "combat-lab"),
        F("setting:FightReports", "A boss kill writes a report (damage dealt, hits by source, dials) and a fight-log.csv line", "combat-lab"),
        F("combat-lab-menu", "Debug tools shows the Combat lab settings and buttons; percent arrows step by 10", "settings-menu"),
        F("boss-trials", "Every Stardew Baddies boss in its real home: wakes, every act's roar and adds, every attack hits a player in its zone (damage, push, slow, mud, adds, charge) and misses one who stepped out, openings, stagger, the tree, lure and snare tricks, rests, parts breaking and what that weakens, the finisher once, the kill with drops, record, recipes and chest", "boss-trials"),
        F("baddies-mudmaw", "Stardew Baddies' floor 10 boss: sealed chest, wake range, every attack dodgeable at walking speed on every difficulty, file damage per hit, second phase, kill, loot and respawn", "baddies-floor10", "baddies-dodge", "baddies-hits", "baddies-kill"),
        F("pack-loads", "Every mod in the test Mods folder loads, and no pack mod logged an error", "pack"),
        F("online-services", "Steam's online services connect (co-op), when started from Steam", "online"),
        F("config", "config.json loads, is in range and every setting has a menu line", "startup"),
        F("test-api", "The test API other mods use: SetDials puts everything back, Screenshot saves on every run, Bot styles, NewDay moves the date without saving", "test-api"),
        F("render-api", "The render API other mods use to see their own drawing: Render, RenderWorld and RenderMenu draw offscreen with the game's code and put its draw state back; Capture and CaptureFrames keep what the player sees; pictures compare, save, load and match baselines", "render-api"),
        F("story-progress", "Test API v4 story progress: KeepProgress puts flags, mail, quests, friendship and items back; ProgressChanges and ExpectProgress see what an event or talk changed", "test-api-v4-progress", "test-api-v4-progress-back"),
        F("story-events", "Test API v4 cutscenes: PlayEvent plays an event to its end (answers, skip, timeout), StoryLog records commands, lines, choices and errors; Talk reads a villager's dialogue", "test-api-v4-event", "test-api-v4-event-errors", "test-api-v4-talk"),
        F("story-world", "Test API v4 world setup: PlaceNpc, SetFriendship, SetDate, SetClock and SetWeather, all put back after the scenario", "test-api-v4-talk", "test-api-v4-time"),
        F("story-preview", "Test API v4 previews: RecordEvent writes a flipbook and contact sheet; ExportLocation writes a map grid (picture kept on the PC)", "test-api-v4-record", "test-api-v4-export"),
        F("cutscene-lab", "Cutscene lab: mm_cutscene plays, reloads, records and stops an event file; mm_export_map; the cutscene scenario plays a script from a play-test issue", "cutscene-lab", "cutscene"),
    };
}
