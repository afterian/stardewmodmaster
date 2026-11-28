using System;
using System.Collections.Generic;
using System.Linq;
using StardewModMaster.Core;

namespace StardewModMaster.Testing;

/// <summary>
/// Every scenario a run can pick: Mod Master's own (<see cref="Scenarios.All"/>) and the ones other mods add through
/// the test API (Api/IModMasterTestApi.cs), filed under "&lt;mod prefix&gt;:&lt;id&gt;".
/// </summary>
internal sealed class ScenarioRegistry
{
    private readonly List<Scenario> added = new();
    private readonly List<object> inputHandlers = new();
    private readonly List<(string Mod, string Feature, string What, string[] ScenarioIds)> coverage = new();

    /// <summary>Mod Master's own scenarios, then each mod's in the order they were added.</summary>
    public IEnumerable<Scenario> All => Scenarios.All.Concat(added);

    /// <summary>Only the scenarios other mods added.</summary>
    public IReadOnlyList<Scenario> Added => added;

    public IReadOnlyList<object> InputHandlers => inputHandlers;

    public IReadOnlyList<(string Mod, string Feature, string What, string[] ScenarioIds)> Coverage => coverage;

    public Scenario? Find(string id) => All.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Adds a mod's scenario. Returns why it was refused, or null.</summary>
    public string? Add(string modId, string prefix, string localId, string title, Func<TestContext, IEnumerable<object?>> run, bool launchedOnly, bool onlyWhenNamed)
    {
        if (!PlayTestIds.IsValidLocal(localId))
            return $"'{localId}' isn't a valid scenario id: use lower case letters, digits and dashes, like \"pet-cat\" (your prefix '{prefix}:' is added for you).";
        string id = PlayTestIds.Full(prefix, localId);
        if (Find(id) != null)
            return $"there is already a scenario '{id}'.";
        added.Add(new Scenario(id, string.IsNullOrWhiteSpace(title) ? id : title, run, launchedOnly, onlyWhenNamed) { Mod = modId });
        return null;
    }

    public void AddInputHandler(object handler)
    {
        if (!inputHandlers.Contains(handler))
            inputHandlers.Add(handler);
    }

    public void AddCoverage(string modId, string feature, string what, string[] scenarioIds) =>
        coverage.Add((modId, feature, what, scenarioIds));

    /// <summary>The scenarios a selection names, in list order. Empty selection: every scenario not marked "only when named".</summary>
    public List<Scenario> Pick(ScenarioSelector selector) =>
        All.Where(s => selector.IsEmpty ? !s.OnlyWhenNamed : selector.Picks(s.Id, s.OnlyWhenNamed)).ToList();
}
