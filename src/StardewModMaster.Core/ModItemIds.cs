namespace StardewModMaster.Core;

/// <summary>Mods name their items after their own unique ID ("ModId_Item"); this matches an item to its mod.</summary>
public static class ModItemIds
{
    /// <summary>True when an unqualified item ID is named after a mod's unique ID ("ModId_Item", "ModId.Item" or "ModId/Item").</summary>
    public static bool OwnedBy(string itemId, string modId) =>
        itemId.Length > modId.Length + 1
        && itemId.StartsWith(modId, StringComparison.OrdinalIgnoreCase)
        && itemId[modId.Length] is '_' or '.' or '/';
}
