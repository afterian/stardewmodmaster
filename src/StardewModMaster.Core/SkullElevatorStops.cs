namespace StardewModMaster.Core;

/// <summary>
/// The Skull Cavern elevator's stops, like the Mines elevator: one every 5 levels you've reached, up to
/// level 100. Past 100 there's one every 50 levels, so it can go down 1000+ levels without a huge list.
/// </summary>
public static class SkullElevatorStops
{
    public const int FineUntil = 100;
    public const int FineStep = 5;
    public const int CoarseStep = 50;

    /// <summary>Levels the elevator can take you to, from level 1 (the top) down to the deepest stop reached.</summary>
    public static List<int> For(int deepestLevel)
    {
        var stops = new List<int> { 1 };
        for (int level = FineStep; level <= Math.Min(deepestLevel, FineUntil); level += FineStep)
            stops.Add(level);
        for (int level = FineUntil + CoarseStep; level <= deepestLevel; level += CoarseStep)
            stops.Add(level);
        return stops;
    }
}
