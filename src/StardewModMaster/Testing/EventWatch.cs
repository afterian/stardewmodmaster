using System;
using HarmonyLib;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;

namespace StardewModMaster.Testing;

/// <summary>
/// The Harmony hooks for story testing (test API v4), registered once at startup like the Combat lab's: which event
/// command runs, script errors, and the end of an event. They do nothing unless a play-test scenario or the cutscene
/// lab has set <see cref="Watch"/>, so normal play pays nothing for them.
/// </summary>
internal static class EventWatch
{
    private static IMonitor? monitor;

    /// <summary>The scenario's (or cutscene lab's) story log; null when nothing is watching.</summary>
    public static StoryWatch? Watch { get; set; }

    /// <summary>The flipbook recording now (RecordEvent or mm_cutscene record), if any.</summary>
    public static EventRecorder? Recorder { get; set; }

    public static void Register(IModHelper helper, IMonitor log)
    {
        monitor = log;
        var harmony = new Harmony(helper.ModRegistry.ModID + ".story");
        Patch(harmony, AccessTools.Method(typeof(Event), nameof(Event.tryEventCommand)), prefix: nameof(BeforeCommand));
        Patch(harmony, AccessTools.Method(typeof(Event), nameof(Event.LogCommandError)), postfix: nameof(AfterCommandError));
        Patch(harmony, AccessTools.Method(typeof(Event), nameof(Event.LogErrorAndHalt), new[] { typeof(string), typeof(Exception) }), postfix: nameof(AfterHalt));
        Patch(harmony, AccessTools.Method(typeof(Event), nameof(Event.exitEvent)), postfix: nameof(AfterExit));
        Patch(harmony, AccessTools.Method(typeof(Event), nameof(Event.endBehaviors), new[] { typeof(string[]), typeof(GameLocation) }), postfix: nameof(AfterExit));
        helper.Events.GameLoop.UpdateTicked += OnUpdateTicked;
        helper.Events.GameLoop.ReturnedToTitle += (_, _) =>
        {
            Watch = null;
            Recorder?.Stop("returned to the title screen");
            Recorder = null;
        };
    }

    private static void Patch(Harmony harmony, System.Reflection.MethodBase? method, string? prefix = null, string? postfix = null)
    {
        if (method == null)
        {
            monitor?.Log($"Story testing: a game method to watch wasn't found ({prefix ?? postfix}); the story log will miss it.", LogLevel.Warn);
            return;
        }
        try
        {
            harmony.Patch(method,
                prefix: prefix == null ? null : new HarmonyMethod(typeof(EventWatch), prefix),
                postfix: postfix == null ? null : new HarmonyMethod(typeof(EventWatch), postfix));
        }
        catch (Exception e)
        {
            monitor?.Log($"Story testing couldn't watch {method.Name}: {e.Message}", LogLevel.Warn);
        }
    }

    private static void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
    {
        if (Watch == null && Recorder == null)
            return;
        try
        {
            Watch?.Update();
            Recorder?.Tick();
        }
        catch (Exception ex)
        {
            monitor?.Log($"[self-test] story watch: {ex}", LogLevel.Trace);
        }
    }

    private static void BeforeCommand(Event __instance, string[] args)
    {
        if (Watch == null)
            return;
        try
        {
            Watch.OnCommand(__instance, __instance.CurrentCommand, args ?? Array.Empty<string>());
        }
        catch
        {
            // never break the game's event
        }
    }

    private static void AfterCommandError(Event __instance, string[] args, string error)
    {
        if (Watch == null)
            return;
        try
        {
            Watch.OnError(__instance, $"{string.Join(" ", args ?? Array.Empty<string>())}: {error}");
        }
        catch
        {
        }
    }

    private static void AfterHalt(Event __instance, string error)
    {
        if (Watch == null)
            return;
        try
        {
            Watch.OnHalt(__instance, error ?? "the event stopped with an error");
        }
        catch
        {
        }
    }

    private static void AfterExit(Event __instance)
    {
        if (Watch == null)
            return;
        try
        {
            Watch.OnFinished(__instance);
        }
        catch
        {
        }
    }
}
