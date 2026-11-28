using System;
using System.Reflection;
using StardewModdingAPI;

namespace StardewModMaster.Testing;

/// <summary>
/// Runs another mod's SMAPI console command from code, so a settings-menu button can do what a typed command does
/// (a Steam Deck has no console). SMAPI has no public API for this, so it reads SMAPI's own command list by
/// reflection; if a SMAPI update moves it, <see cref="Has"/> is false and the buttons say so instead of crashing.
/// </summary>
internal static class ConsoleBridge
{
    private static object? Manager()
    {
        try
        {
            var core = typeof(IModHelper).Assembly.GetType("StardewModdingAPI.Framework.SCore");
            object? instance = core?.GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null);
            return instance == null ? null : core!.GetField("CommandManager", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(instance);
        }
        catch
        {
            return null;
        }
    }

    private static Action<string, string[]>? Callback(string name)
    {
        try
        {
            object? manager = Manager();
            object? command = manager?.GetType().GetMethod("Get", new[] { typeof(string) })?.Invoke(manager, new object?[] { name });
            return command?.GetType().GetProperty("Callback")?.GetValue(command) as Action<string, string[]>;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>True if a console command with this name is registered (by any mod).</summary>
    public static bool Has(string name) => Callback(name) != null;

    /// <summary>Runs a console command as if typed. False if it doesn't exist; its own errors are logged.</summary>
    public static bool Run(IMonitor? monitor, string name, params string[] args)
    {
        var callback = Callback(name);
        if (callback == null)
            return false;
        monitor?.Log($"Running console command: {name} {string.Join(" ", args)}", LogLevel.Info);
        try
        {
            callback(name, args);
        }
        catch (Exception ex)
        {
            monitor?.Log($"{name} failed: {ex}", LogLevel.Error);
        }
        return true;
    }
}
