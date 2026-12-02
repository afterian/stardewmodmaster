using StardewModMaster.Core;

namespace StardewModMaster.Tests;

public class ModItemIdsTests
{
    [Theory]
    [InlineData("afterian.StardewMeow_CatBed", "afterian.StardewMeow", true)]
    [InlineData("AFTERIAN.stardewmeow.Toy", "afterian.StardewMeow", true)]
    [InlineData("afterian.StardewMeowPlus_Toy", "afterian.StardewMeow", false)]
    [InlineData("afterian.StardewMeow", "afterian.StardewMeow", false)]
    [InlineData("72", "afterian.StardewMeow", false)]
    public void MatchesItemsToTheirMod(string itemId, string modId, bool owned) =>
        Assert.Equal(owned, ModItemIds.OwnedBy(itemId, modId));
}
