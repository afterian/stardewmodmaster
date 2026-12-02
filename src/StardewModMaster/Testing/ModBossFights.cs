using System;
using System.Collections.Generic;
using StardewModMaster.Core;

namespace StardewModMaster.Testing;

/// <summary>
/// What other mods add to the Combat lab through the test API (version 5): boss fights for the "Boss to test" picker
/// (the Hollow Wolf from Stardew Alchemy) and buttons of their own.
/// </summary>
internal static class ModBossFights
{
    private static readonly Dictionary<string, (Action Fight, Action? Spawn)> fights = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The buttons mods added, shown under Mod Master's own Combat lab buttons.</summary>
    public static readonly List<(string Label, string Tooltip, Action Run)> Tools = new();

    public static void Add(string id, string name, string modName, Action fight, Action? spawn)
    {
        TestBosses.AddFromMod(id, name, modName);
        fights[id] = (fight, spawn);
    }

    public static bool Has(string modName) => TestBosses.All is var all && System.Linq.Enumerable.Any(all, b => b.Mod == modName);

    public static (Action Fight, Action? Spawn)? For(string id) => fights.TryGetValue(id, out var f) ? f : null;

    public static void AddTool(string label, string tooltip, Action run)
    {
        Tools.RemoveAll(t => t.Label == label);
        Tools.Add((label, tooltip, run));
    }
}
