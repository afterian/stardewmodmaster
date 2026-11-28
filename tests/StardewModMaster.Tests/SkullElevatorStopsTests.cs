using StardewModMaster.Core;

namespace StardewModMaster.Tests;

public class SkullElevatorStopsTests
{
    [Fact]
    public void NothingReachedIsJustTheTop() => Assert.Equal(new[] { 1 }, SkullElevatorStops.For(0));

    [Fact]
    public void EveryFiveUpTo100()
    {
        var stops = SkullElevatorStops.For(37);
        Assert.Equal(new[] { 1, 5, 10, 15, 20, 25, 30, 35 }, stops);
        Assert.Equal(21, SkullElevatorStops.For(149).Count);   // 1, then 5..100
    }

    [Fact]
    public void EveryFiftyPast100()
    {
        var stops = SkullElevatorStops.For(1234);
        Assert.Contains(100, stops);
        Assert.DoesNotContain(105, stops);
        Assert.Contains(150, stops);
        Assert.Contains(1200, stops);
        Assert.DoesNotContain(1250, stops);
        Assert.Equal(1200, stops[^1]);
    }
}
