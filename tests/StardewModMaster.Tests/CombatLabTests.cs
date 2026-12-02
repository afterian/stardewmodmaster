using StardewModMaster.Core;

namespace StardewModMaster.Tests;

public class CombatDialsTests
{
    [Theory]
    [InlineData(225, 100, 225)]
    [InlineData(225, 50, 113)]
    [InlineData(225, 10, 23)]
    [InlineData(24, 500, 120)]
    [InlineData(1, 10, 1)]
    public void ScaledMaxIsAPercentOfTheBase(int baseMax, int percent, int expected) =>
        Assert.Equal(expected, CombatDials.ScaledMax(baseMax, percent));

    [Fact]
    public void RescaleKeepsTheHealthFractionAndNeverKills()
    {
        Assert.Equal(50, CombatDials.Rescaled(100, 200, 100));   // half stays half
        Assert.Equal(400, CombatDials.Rescaled(200, 200, 400));  // full stays full
        Assert.Equal(1, CombatDials.Rescaled(1, 1000, 10));      // never 0
        Assert.Equal(10, CombatDials.Rescaled(50, 10, 10));      // never above max
    }

    [Theory]
    [InlineData(20, 100, 20)]
    [InlineData(20, 50, 10)]
    [InlineData(20, 300, 60)]
    [InlineData(1, 10, 1)]   // a hit stays at least 1
    [InlineData(20, 0, 0)]   // 0% = no damage
    [InlineData(0, 200, 0)]
    public void ScaledDamage(int damage, int percent, int expected) =>
        Assert.Equal(expected, CombatDials.ScaledDamage(damage, percent));

    [Fact]
    public void PercentArrowsStepByTenAndSnap()
    {
        var s = SettingsCatalog.Get(nameof(ModConfig.BossHealthPercent));
        Assert.Equal(10, s.Step);
        Assert.Equal(110, s.Stepped(100, 1));
        Assert.Equal(90, s.Stepped(100, -1));
        Assert.Equal(110, s.Stepped(105, 1));
        Assert.Equal(100, s.Stepped(105, -1));
        Assert.Equal(s.Min, s.Stepped(s.Min, -1));
        Assert.Equal(s.Max, s.Stepped(s.Max, 1));
        Assert.Equal("100%", s.Display(new ModConfig()));

        var dmg = SettingsCatalog.Get(nameof(ModConfig.BossDamagePercent));
        Assert.Equal("No damage", dmg.DisplayNumber(0));
        Assert.Equal(0, dmg.Stepped(10, -1));

        var speed = SettingsCatalog.Get(nameof(ModConfig.SpeedBonus));
        Assert.Equal(3, speed.Stepped(2, 1));
        Assert.Equal("Off", speed.DisplayNumber(0));
    }

    [Fact]
    public void CombatLabSettingsAreDebugOnlyAndDefaultToNoChange()
    {
        var d = new ModConfig();
        var lab = SettingsCatalog.All.Where(s => s.DebugOnly).ToList();
        Assert.Equal(7, lab.Count);
        Assert.All(lab.Where(s => s.Kind == SettingKind.Number && s.Choices == null), s => Assert.Equal(100, s.GetNumber(d)));
        Assert.Equal("Mudmaw", d.TestBoss);
        Assert.DoesNotContain(SettingsCatalog.All, s => s.DebugOnly && s.Id == nameof(ModConfig.DebugTools));
    }
}

public class FightRecordTests
{
    private const string Mudmaw = """
        {
          // Mudmaw, the floor 10 tutorial boss.
          "Id": "Mudmaw",
          "Health": 225,
          "ContactDamage": 6,
          "Attacks": [
            { "Id": "belly-flop", "Damage": 20, "Zone": { "Shape": "Circle" } },
            { "Id": "mud-spit", "Damage": 10 },
          ],
          "Phases": [ { "Roar": { "Id": "phase-roar", "Damage": 0 } } ]
        }
        """;

    [Fact]
    public void ReadsABossFileWithComments()
    {
        Assert.Equal("Mudmaw", BossFileReader.IdOf(Mudmaw));
        var f = BossFileReader.Read("assets/bosses/mudmaw.json", Mudmaw)!;
        Assert.Equal(225, f.Health);
        Assert.Equal(6, f.ContactDamage);
        Assert.Equal(20, f.AttackDamage["belly-flop"]);
        Assert.Equal(10, f.AttackDamage["mud-spit"]);
        Assert.Null(BossFileReader.Read("x.json", "{ not json"));
    }

    private static FightRecord Sample()
    {
        var r = new FightRecord
        {
            BossId = "Mudmaw", BossName = "Mudmaw, the Bog Slime", Location = "UndergroundMine10", Difficulty = "Relaxed",
            BossHealthPercent = 70, BossDamagePercent = 50, PlayerMaxHealth = 100, Weapon = "Rusty Sword",
            BossMaxHealth = 126, Seconds = 92.4, DamageDealt = 126, HitsLanded = 21, Result = "Defeated",
            File = BossFileReader.Read("assets/bosses/mudmaw.json", Mudmaw),
        };
        r.Hits.Add(new FightHit(10, "belly-flop", 8, 8, false));
        r.Hits.Add(new FightHit(30, "belly-flop", 8, 7, false));
        r.Hits.Add(new FightHit(40, "mud-spit", 4, 4, false));
        r.Hits.Add(new FightHit(50, "adds (Green Slime)", 5, 0, true));
        return r;
    }

    [Fact]
    public void FightJsonRoundTrips()
    {
        var r = Sample();
        string json = r.ToJson();
        var back = FightRecord.FromJson(json)!;
        Assert.Equal(json, back.ToJson());
        Assert.Equal("Mudmaw", back.BossId);
        Assert.Equal("Defeated", back.Result);
        Assert.Equal(92.4, back.Seconds);
        Assert.Equal(126, back.DamageDealt);
        Assert.Equal(70, back.BossHealthPercent);
        Assert.Equal(4, back.Hits.Count);
        Assert.Equal(19, back.DamageTaken);
        Assert.Null(FightRecord.FromJson("{ nope"));
    }

    [Fact]
    public void FightJsonGroupsHitsByAttackWithRawAndTaken()
    {
        using var doc = System.Text.Json.JsonDocument.Parse(Sample().ToJson());
        var root = doc.RootElement;
        Assert.Equal("Mudmaw", root.GetProperty("bossId").GetString());
        Assert.Equal(19, root.GetProperty("damageTaken").GetInt32());
        var flop = root.GetProperty("hitsByAttack").EnumerateArray().First(a => a.GetProperty("attack").GetString() == "belly-flop");
        Assert.Equal(2, flop.GetProperty("count").GetInt32());
        Assert.Equal(16, flop.GetProperty("raw").GetInt32());
        Assert.Equal(15, flop.GetProperty("taken").GetInt32());
        var adds = root.GetProperty("hitsByAttack").EnumerateArray().First(a => a.GetProperty("attack").GetString() == "adds (Green Slime)");
        Assert.Equal(1, adds.GetProperty("blocked").GetInt32());
        Assert.Equal(50, root.GetProperty("dials").GetProperty("bossDamage").GetInt32());
    }

    [Fact]
    public void ReportSaysWhatHappened()
    {
        var r = Sample();
        Assert.Equal(19, r.DamageTaken);
        Assert.Equal("Mudmaw, the Bog Slime: Defeated in 1:32. You dealt 126, took 19 in 4 hit(s).", r.Headline());
        var lines = r.Lines();
        Assert.Contains(lines, l => l.Contains("belly-flop 2x (15)") && l.Contains("mud-spit 1x (4)") && l.Contains("adds (Green Slime) 1x (5 blocked)"));
        Assert.Contains(lines, l => l.Contains("Difficulty Relaxed") && l.Contains("boss health 70%"));
    }

    [Fact]
    public void ReportSaysWhichBossFileValuesTheDialsAddUpTo()
    {
        string bake = Sample().Lines().Last();
        Assert.StartsWith("To make these dials the default, in assets/bosses/mudmaw.json:", bake);
        Assert.Contains("Health 225 -> 158", bake);
        Assert.Contains("ContactDamage 6 -> 3", bake);
        Assert.Contains("belly-flop Damage 20 -> 10", bake);
        Assert.Contains("mud-spit Damage 10 -> 5", bake);

        var plain = Sample();
        var at100 = new FightRecord { BossName = "X", File = plain.File };
        Assert.DoesNotContain(at100.Lines(), l => l.StartsWith("To make"));
    }

    [Fact]
    public void CsvLineMatchesTheHeaderAndQuotesCommas()
    {
        string line = Sample().CsvLine(new DateTime(2026, 11, 28, 20, 15, 0));
        Assert.StartsWith("2026-11-28 20:15:00,\"Mudmaw, the Bog Slime\",UndergroundMine10,Defeated,92.4,Relaxed,70,50,", line);
        // Same number of columns as the header once quoted cells are taken into account.
        int columns = 0;
        bool quoted = false;
        foreach (char ch in line)
        {
            if (ch == '"') quoted = !quoted;
            else if (ch == ',' && !quoted) columns++;
        }
        Assert.Equal(FightRecord.CsvHeader.Count(ch => ch == ','), columns);
    }
}

public class TestBossPickerTests
{
    private static BossFileValues File(string id, string name, int level, string world = "") =>
        new("assets/bosses/" + id.ToLowerInvariant() + ".json", 100, 1, new Dictionary<string, int>(), level, 0, id, name, world);

    [Fact]
    public void ReadsTheIdNameAndWorldSpotFromABossFile()
    {
        var f = BossFileReader.Read("assets/bosses/bartholomew.json", """
            { "Id": "Bartholomew", "Name": "Bartholomew, the Unreasonably Large Moose", "Health": 8000,
              "World": { "Location": "Forest", "UnlockMineLevel": 40 } }
            """)!;
        Assert.Equal("Bartholomew", f.Id);
        Assert.Equal("Forest", f.WorldLocation);
        Assert.Equal(0, f.MineLevel);
        Assert.Equal("World: Bartholomew", TestBosses.LabelFor(f));
    }

    [Fact]
    public void ListsMineBossesByFloorThenWorldBosses()
    {
        try
        {
            TestBosses.Set(new[]
            {
                File("Tidebeast", "The Thing Beneath the Tide", 0, "Beach"),
                File("Rootmother", "Rootmother, the Beetle Queen", 20),
                File("Mudmaw", "Mudmaw, the Bog Slime", 10),
                File("Deepheart", "The Deep Heart", 120),
                File("Bartholomew", "Bartholomew, the Unreasonably Large Moose", 0, "Forest"),
            });
            Assert.Equal(new[] { "Floor 10: Mudmaw", "Floor 20: Rootmother", "Floor 120: The Deep Heart", "World: Bartholomew", "World: The Thing Beneath the Tide" }, TestBosses.Labels);

            // The menu row: arrows step through the list and the config keeps the boss Id.
            var row = SettingsCatalog.Get(nameof(ModConfig.TestBoss));
            var cfg = new ModConfig();
            Assert.Equal(4, row.Max);
            Assert.Equal("Floor 10: Mudmaw", row.Display(cfg));
            row.SetNumber(cfg, row.Stepped(row.GetNumber(cfg), 1));
            Assert.Equal("Rootmother", cfg.TestBoss);
            row.SetNumber(cfg, row.Stepped(row.GetNumber(cfg), -1));
            row.SetNumber(cfg, row.Stepped(row.GetNumber(cfg), -1));
            Assert.Equal("Mudmaw", cfg.TestBoss);   // stops at the first
            row.SetNumber(cfg, 99);
            Assert.Equal("Tidebeast", cfg.TestBoss); // and the last
            Assert.True(TestBosses.Find("Tidebeast").IsWorld);

            cfg.TestBoss = "NotABoss";
            Assert.Equal("Floor 10: Mudmaw", row.Display(cfg));
        }
        finally
        {
            TestBosses.Set(Array.Empty<BossFileValues>());
        }
        Assert.Equal(new[] { "Floor 10: Mudmaw" }, TestBosses.Labels);
    }

    [Fact]
    public void Boss_fights_from_other_mods_come_after_baddies_and_stay_when_the_list_reloads()
    {
        try
        {
            var wolf = TestBosses.AddFromMod("alchemy:hollow-wolf", "Hollow Wolf", "Stardew Alchemy");
            Assert.True(wolf.FromMod);
            Assert.False(wolf.IsWorld);
            TestBosses.Set(new[] { File("Mudmaw", "Mudmaw, the Bog Slime", 10), File("Bartholomew", "Bartholomew, the Unreasonably Large Moose", 0, "Forest") });
            Assert.Equal(new[] { "Floor 10: Mudmaw", "World: Bartholomew", "Hollow Wolf (Stardew Alchemy)" }, TestBosses.Labels);

            var row = SettingsCatalog.Get(nameof(ModConfig.TestBoss));
            var cfg = new ModConfig();
            row.SetNumber(cfg, 2);
            Assert.Equal("alchemy:hollow-wolf", cfg.TestBoss);
            Assert.Equal("Hollow Wolf (Stardew Alchemy)", row.Display(cfg));

            // Added twice (a mod reloading): one entry, the new name.
            TestBosses.AddFromMod("alchemy:hollow-wolf", "The Hollow Wolf", "Stardew Alchemy");
            Assert.Single(TestBosses.All, b => b.FromMod);
            Assert.Equal("The Hollow Wolf (Stardew Alchemy)", TestBosses.Find("alchemy:hollow-wolf").Label);
        }
        finally
        {
            TestBosses.ClearModsForTests();
            TestBosses.Set(Array.Empty<BossFileValues>());
        }
    }
}
