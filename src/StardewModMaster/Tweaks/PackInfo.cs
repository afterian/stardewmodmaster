using System.Collections.Generic;
using System.Linq;
using StardewModdingAPI;
using StardewModMaster.Core;
using StardewValley;

namespace StardewModMaster.Tweaks;

/// <summary>Logs the installed mods of the pack at start, and can show them when a save loads.</summary>
internal sealed class PackInfo
{
    /// <summary>Mods of afterian's pack (deploy/mods.json) are recognised by this author prefix.</summary>
    private const string PackPrefix = "afterian.";
    private readonly IModHelper helper;
    private readonly IMonitor monitor;
    private readonly ModConfig config;

    public PackInfo(IModHelper helper, IMonitor monitor, ModConfig config)
    {
        this.helper = helper;
        this.monitor = monitor;
        this.config = config;
    }

    public void Register()
    {
        helper.Events.GameLoop.GameLaunched += (_, _) =>
            monitor.Log("Mod pack: " + string.Join(", ", Lines()), LogLevel.Info);
        helper.Events.GameLoop.SaveLoaded += (_, _) =>
        {
            if (config.ShowPackOnLoad)
                Game1.addHUDMessage(new HUDMessage($"Mod pack: {Lines().Count} mods loaded. {MenuHint()} for settings.", HUDMessage.newQuest_type));
        };
    }

    private string MenuHint()
    {
        string first = config.MenuKey.Split(',')[0].Trim();
        return first.Length > 0 ? $"Press {first}" : "Open Mod Master";
    }

    public List<string> Lines() => helper.ModRegistry.GetAll()
        .Where(m => m.Manifest.UniqueID.StartsWith(PackPrefix, System.StringComparison.OrdinalIgnoreCase))
        .OrderBy(m => m.Manifest.Name)
        .Select(m => $"{m.Manifest.Name} {m.Manifest.Version}")
        .ToList();
}
