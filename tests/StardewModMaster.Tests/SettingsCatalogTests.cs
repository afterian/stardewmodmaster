using StardewModMaster.Core;

namespace StardewModMaster.Tests;

public class SettingsCatalogTests
{
    [Fact]
    public void EveryConfigPropertyIsInTheMenu()
    {
        var listed = SettingsCatalog.All.Select(s => s.Id).ToList();
        foreach (var p in typeof(ModConfig).GetProperties())
            Assert.Contains(p.Name, listed);
        Assert.Equal(listed.Count, listed.Distinct().Count());
    }

    [Fact]
    public void EverySettingHasTextAndWorks()
    {
        var c = new ModConfig();
        foreach (var s in SettingsCatalog.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(s.Name), s.Id);
            Assert.False(string.IsNullOrWhiteSpace(s.Tooltip), s.Id);
            Assert.False(string.IsNullOrWhiteSpace(s.Display(c)), s.Id);
            switch (s.Kind)
            {
                case SettingKind.Toggle:
                    bool b = s.GetToggle(c);
                    s.SetToggle(c, !b);
                    Assert.Equal(!b, s.GetToggle(c));
                    break;
                case SettingKind.Number:
                    Assert.InRange(s.GetNumber(c), s.Min, s.Max);
                    s.SetNumber(c, s.Max + 100);
                    Assert.Equal(s.Max, s.GetNumber(c));
                    s.SetNumber(c, s.Min - 100);
                    Assert.Equal(s.Min, s.GetNumber(c));
                    break;
            }
        }
    }

    [Fact]
    public void NormalizeClampsHandEditedValues()
    {
        var c = new ModConfig { SpeedBonus = 99, MenuKey = " " };
        Assert.True(c.Normalize());
        Assert.Equal(SettingsCatalog.Get(nameof(ModConfig.SpeedBonus)).Max, c.SpeedBonus);
        Assert.Equal(new ModConfig().MenuKey, c.MenuKey);
        Assert.False(c.Normalize());
    }

    [Fact]
    public void MorningChoresAreOffByDefault()
    {
        var c = new ModConfig();
        Assert.False(c.AutoPetAnimals || c.FillPetBowls || c.NoFenceDecay || c.WaterCropsEachMorning);
        c = new ModConfig { AutoPetAnimals = true, FillPetBowls = true, NoFenceDecay = true, WaterCropsEachMorning = true };
        c.TurnChoresOff();
        Assert.False(c.AutoPetAnimals || c.FillPetBowls || c.NoFenceDecay || c.WaterCropsEachMorning);
    }

    [Fact]
    public void ResetCopiesEveryDefault()
    {
        var c = new ModConfig { SpeedBonus = 4, AutoPetAnimals = true, WaterCropsEachMorning = true, MenuKey = "F2" };
        c.CopyFrom(new ModConfig());
        var d = new ModConfig();
        foreach (var p in typeof(ModConfig).GetProperties())
            Assert.Equal(p.GetValue(d), p.GetValue(c));
    }
}

public class PlayTestCoverageTests
{
    [Fact]
    public void EverySettingHasAPlayTest()
    {
        var features = PlayTestCoverage.Features.Select(f => f.Id).ToHashSet();
        foreach (var s in SettingsCatalog.All)
            Assert.Contains("setting:" + s.Id, features);
    }

    [Fact]
    public void CoverageNamesOnlyKnownScenarios()
    {
        foreach (var f in PlayTestCoverage.Features)
        {
            Assert.NotEmpty(f.Scenarios);
            foreach (string id in f.Scenarios)
                Assert.Contains(id, PlayTestCoverage.ScenarioIds);
        }
        Assert.Equal(PlayTestCoverage.ScenarioIds.Count, PlayTestCoverage.ScenarioIds.Distinct().Count());
    }
}
