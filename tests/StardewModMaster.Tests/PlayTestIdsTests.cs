using StardewModMaster.Core;

namespace StardewModMaster.Tests;

public class PlayTestIdsTests
{
    [Theory]
    [InlineData("afterian.StardewMeow", "meow")]
    [InlineData("afterian.StardewBaddies", "baddies")]
    [InlineData("afterian.StardewFoodTime", "foodtime")]
    [InlineData("someone.Tractor_Mod", "tractor-mod")]
    [InlineData("afterian.Stardew", "stardew")]
    [InlineData("NoDots", "nodots")]
    [InlineData("", "mod")]
    public void PrefixComesFromTheLastPartOfTheUniqueId(string uniqueId, string expected) =>
        Assert.Equal(expected, PlayTestIds.PrefixFor(uniqueId));

    [Theory]
    [InlineData("pet-cat", true)]
    [InlineData("floor10", true)]
    [InlineData("Pet-Cat", false)]
    [InlineData("-pet", false)]
    [InlineData("meow:pet", false)]
    [InlineData("pet cat", false)]
    [InlineData("pet.cat", false)]
    [InlineData("", false)]
    public void LocalIdsAreLowerCaseWordsWithDashes(string id, bool valid) =>
        Assert.Equal(valid, PlayTestIds.IsValidLocal(id));

    [Fact]
    public void FullIdsCarryTheModPrefix()
    {
        Assert.Equal("meow:pet-cat", PlayTestIds.Full("meow", "pet-cat"));
        Assert.Equal("meow", PlayTestIds.PrefixOf("meow:pet-cat"));
        Assert.Equal("", PlayTestIds.PrefixOf("speed"));
    }

    private static readonly string[] Ids = { "startup", "pack", "speed", "meow:pet-cat", "meow:feed", "fisherman:cast" };

    [Fact]
    public void SelectorPicksExactIdsAndModWildcards()
    {
        var s = ScenarioSelector.Parse("startup, meow:*");
        Assert.Equal(new[] { "startup", "meow:pet-cat", "meow:feed" }, Ids.Where(id => s.Picks(id)));
        Assert.Empty(s.Unmatched(Ids));
    }

    [Fact]
    public void StarPicksEverythingButNotOnlyWhenNamedOnes()
    {
        var s = ScenarioSelector.Parse("*");
        Assert.True(s.Picks("speed"));
        Assert.False(s.Picks("boss-trials", onlyWhenNamed: true));
        Assert.False(ScenarioSelector.Parse("meow:*").Picks("meow:slow-walk", onlyWhenNamed: true));
        Assert.True(ScenarioSelector.Parse("meow:slow-walk").Picks("meow:slow-walk", onlyWhenNamed: true));
    }

    [Fact]
    public void SelectorReportsPatternsThatMatchNothing()
    {
        var s = ScenarioSelector.Parse("speed,sped,thaumaturge:*");
        Assert.Equal(new[] { "sped", "thaumaturge:*" }, s.Unmatched(Ids));
    }

    [Fact]
    public void EmptySelectorMeansAPlainRun()
    {
        Assert.True(ScenarioSelector.Parse("").IsEmpty);
        Assert.True(ScenarioSelector.Parse(null).IsEmpty);
        Assert.True(ScenarioSelector.Parse(" , ").IsEmpty);
    }

    [Fact]
    public void SelectorIgnoresCaseAndRepeats()
    {
        var s = ScenarioSelector.Parse("Meow:Pet-Cat,meow:pet-cat");
        Assert.Single(s.Patterns);
        Assert.True(s.Picks("meow:pet-cat"));
    }

    [Fact]
    public void ArgsForOneScenarioWinOverSharedOnes()
    {
        var a = PlayTestArgs.Parse("cats=3; meow:pet-cat.cats=5 ;slow");
        Assert.Equal("5", a.Get("meow:pet-cat", "cats"));
        Assert.Equal("3", a.Get("meow:feed", "cats"));
        Assert.Equal("1", a.Get("speed", "slow"));
        Assert.Null(a.Get("speed", "dogs"));
    }

    [Fact]
    public void ArgValuesMayHoldCommasAndEquals()
    {
        var a = PlayTestArgs.Parse("bosses=Mudmaw,Guest;expr=a=b");
        Assert.Equal("Mudmaw,Guest", a.Get("boss-trials", "bosses"));
        Assert.Equal("a=b", a.Get("x", "expr"));
        Assert.Equal(0, PlayTestArgs.Parse("").Count);
    }

    private static readonly string[] Baddies =
    {
        "baddies:mine-mudmaw", "baddies:mine-rootmother", "baddies:mudmaw-spawn", "baddies:rootmother-spawn",
        "baddies:mudmaw-kill", "baddies:world-bartholomew", "baddies-floor10",
    };

    [Theory]
    [InlineData("baddies:mine-*", "baddies:mine-mudmaw,baddies:mine-rootmother")]
    [InlineData("baddies:*-spawn", "baddies:mudmaw-spawn,baddies:rootmother-spawn")]
    [InlineData("baddies:mudmaw-*", "baddies:mudmaw-spawn,baddies:mudmaw-kill")]
    [InlineData("*mudmaw*", "baddies:mine-mudmaw,baddies:mudmaw-spawn,baddies:mudmaw-kill")]
    [InlineData("baddies*", "baddies:mine-mudmaw,baddies:mine-rootmother,baddies:mudmaw-spawn,baddies:rootmother-spawn,baddies:mudmaw-kill,baddies:world-bartholomew,baddies-floor10")]
    [InlineData("baddies:*-*-*", "")]
    public void StarAnywhereIsAGlob(string pattern, string expected)
    {
        var s = ScenarioSelector.Parse(pattern);
        Assert.Equal(expected, string.Join(",", Baddies.Where(id => s.Picks(id))));
    }

    [Fact]
    public void GlobsStillNeedExactNamesForOnlyWhenNamedOnes()
    {
        Assert.False(ScenarioSelector.Parse("baddies:mine-*").Picks("baddies:mine-deepheart", onlyWhenNamed: true));
        Assert.True(ScenarioSelector.Parse("baddies:mine-deepheart").Picks("baddies:mine-deepheart", onlyWhenNamed: true));
    }

    [Fact]
    public void GlobsThatMatchNothingAreReported()
    {
        var s = ScenarioSelector.Parse("baddies:mine-*,baddies:elite-*,baddies:*-wake");
        Assert.Equal(new[] { "baddies:elite-*", "baddies:*-wake" }, s.Unmatched(Baddies));
    }

    [Fact]
    public void GlobCharactersOtherThanStarAreLiteral()
    {
        Assert.False(ScenarioSelector.Matches("baddies:mine.mudmaw", "baddies:mine-mudmaw"));
        Assert.False(ScenarioSelector.Matches("baddies:mine-?", "baddies:mine-a"));
        Assert.True(ScenarioSelector.Matches("BADDIES:MINE-*", "baddies:mine-mudmaw"));
    }

    [Theory]
    [InlineData(3, 0, 0, 0, "PASS")]
    [InlineData(3, 0, 0, 2, "PASS")]
    [InlineData(3, 1, 0, 0, "FAIL")]
    [InlineData(3, 0, 1, 0, "FAIL")]
    [InlineData(0, 0, 0, 4, "SKIP")]
    [InlineData(0, 1, 0, 4, "FAIL")]
    [InlineData(0, 0, 0, 0, "FAIL")]
    public void RunResultRule(int passed, int failed, int crashed, int skipped, string expected) =>
        Assert.Equal(expected, PlayTestResult.Of(passed, failed, crashed, skipped));
}
