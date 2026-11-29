using System;
using System.Collections.Generic;
using StardewModMaster.Core;
using StardewModMaster.Tweaks;
using StardewModMaster.UI;

namespace StardewModMaster.Testing;

/// <summary>
/// One end-to-end scenario. A scenario is a coroutine: it yields waits (<see cref="Wait"/>) and the runner
/// steps it one game tick at a time, so it can let the game react between actions.
/// <see cref="ThrowawayOnly"/> ones change the real world (the whole farm), so they only run in a session
/// launched for the play-tester, which is never saved. <see cref="OnlyWhenNamed"/> ones are left out of a plain run.
/// </summary>
internal sealed record Scenario(string Id, string Title, Func<TestContext, IEnumerable<object?>> Run, bool ThrowawayOnly = false, bool OnlyWhenNamed = false)
{
    /// <summary>The unique ID of the mod that added it through the test API; "" for Mod Master's own.</summary>
    public string Mod { get; init; } = "";
}

/// <summary>Mod Master's live parts, handed to the play-tester by ModEntry.</summary>
internal sealed class TestServices
{
    public ModConfig Config { get; init; } = null!;
    public SpeedTweak Speed { get; init; } = null!;
    public KrobusShop Krobus { get; init; } = null!;
    public SkullElevator Skull { get; init; } = null!;
    public KeepItemsOnDeath KeepItems { get; init; } = null!;
    public CreativeCatalogs Catalogs { get; init; } = null!;
    public MorningTweaks Morning { get; init; } = null!;
    public PackInfo Pack { get; init; } = null!;
    public Diagnostics Diagnostics { get; init; } = null!;
    public CombatLab Combat { get; init; } = null!;

    /// <summary>Opens the settings menu the way the menu key does; returns it.</summary>
    public Func<SettingsMenu?> OpenMenu { get; init; } = () => null;

    /// <summary>Mod Master's own scenarios plus the ones other mods added through the test API.</summary>
    public ScenarioRegistry Registry { get; init; } = new();

    /// <summary>Objects with an OnButtonPressed handler, for <see cref="SyntheticInput"/>.</summary>
    public IReadOnlyList<object> InputHandlers { get; init; } = Array.Empty<object>();
}

/// <summary>One check's outcome.</summary>
internal sealed record CheckResult(string Scenario, string Name, bool Passed, string Detail);

/// <summary>A number a scenario recorded (IPlayTest.Metric).</summary>
internal sealed record MetricResult(string Scenario, string Name, double Value, string Unit);

/// <summary>Thrown by <see cref="TestContext.Require"/> to stop a scenario whose later steps depend on a failed check.</summary>
internal sealed class ScenarioAbort : Exception
{
    public ScenarioAbort(string message) : base(message) { }
}

/// <summary>Thrown by <see cref="TestContext.Skip"/> when a scenario can't apply here (e.g. not started from Steam).</summary>
internal sealed class ScenarioSkip : Exception
{
    public ScenarioSkip(string message) : base(message) { }
}

/// <summary>Waits the runner understands when a scenario yields them.</summary>
internal static class Wait
{
    /// <summary>Wait this many update ticks (60 a second).</summary>
    public static object Ticks(int n) => n;

    /// <summary>Wait until the condition is true (fails the scenario after <paramref name="timeoutTicks"/>).</summary>
    public static object Until(Func<bool> condition, string what, int timeoutTicks = 600) => new WaitUntil(condition, what, timeoutTicks);
}

internal sealed record WaitUntil(Func<bool> Condition, string What, int TimeoutTicks);

/// <summary>Slow-run step: wait for the screen to settle, take a screenshot, then pause so a person can follow.</summary>
internal sealed record ShotStep(string Caption, int SettleTicks, int PauseTicks)
{
    /// <summary>Save here (IPlayTest.Screenshot: the run's files folder) instead of the slow-run shots folder.</summary>
    public string? Folder { get; init; }

    public string? FileName { get; init; }

    /// <summary>Window size for the shot (0: as it is); put back after.</summary>
    public int Width { get; init; }

    public int Height { get; init; }
}
