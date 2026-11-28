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
        "coverage", "startup", "pack", "online", "settings-menu", "speed", "morning", "morning-farm", "krobus-shop", "skull-elevator", "report",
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
        F("setting:WaterCropsEachMorning", "Dry crops get watered in the morning; off (default) leaves them", "morning"),
        F("setting:AutoPetterAtKrobus", "Krobus's shop sells the Auto-Petter for 200,000g, and buying one works; off takes it out", "krobus-shop"),
        F("setting:SkullCavernElevator", "Going into the Skull Cavern opens the elevator with every stop reached (every 5 to 100, then every 50); a stop rides down to that level; off opens nothing", "skull-elevator"),
        F("setting:DebugTools", "Debug report is written with the pack, online and error details", "report"),
        F("pack-loads", "Every mod in the test Mods folder loads, and no pack mod logged an error", "pack"),
        F("online-services", "Steam's online services connect (co-op), when started from Steam", "online"),
        F("config", "config.json loads, is in range and every setting has a menu line", "startup"),
    };
}
