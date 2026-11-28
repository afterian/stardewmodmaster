using System.Linq;
using StardewModdingAPI;
using StardewModMaster.Core;
using StardewModMaster.Tweaks;
using StardewValley;

namespace StardewModMaster.Testing;

/// <summary>SMAPI console commands (prefixed smm_) for debugging the pack.</summary>
internal sealed class DebugCommands
{
    private readonly IModHelper helper;
    private readonly IMonitor monitor;
    private readonly ModConfig config;
    private readonly PackInfo pack;
    private readonly Diagnostics diagnostics;

    public DebugCommands(IModHelper helper, IMonitor monitor, ModConfig config, PackInfo pack, Diagnostics diagnostics)
    {
        this.helper = helper;
        this.monitor = monitor;
        this.config = config;
        this.pack = pack;
        this.diagnostics = diagnostics;
    }

    public void Register()
    {
        helper.ConsoleCommands.Add("smm_report", "Write a debug report (game, SMAPI, how the game was started, online services, mods, logged errors) to debug-report.txt in the Mod Master folder.",
            (_, _) => diagnostics.WriteReport());
        helper.ConsoleCommands.Add("smm_mods", "List the mod pack and every loaded mod.", (_, _) =>
        {
            monitor.Log("Mod pack: " + string.Join(", ", pack.Lines()), LogLevel.Info);
            foreach (var m in helper.ModRegistry.GetAll().OrderBy(m => m.Manifest.Name))
                monitor.Log($"  {m.Manifest.Name} {m.Manifest.Version} ({m.Manifest.UniqueID})", LogLevel.Info);
        });
        helper.ConsoleCommands.Add("smm_online", "Show whether Steam started the game and whether its online services (co-op) connected.", (_, _) =>
            monitor.Log($"Started by Steam: {(Diagnostics.StartedBySteam ? "yes" : "no")}. Online services: {diagnostics.OnlineStatus().Detail}", LogLevel.Info));
        helper.ConsoleCommands.Add("smm_errors", "Show the errors (and with 'all', warnings) SMAPI logged this session. Usage: smm_errors [all] [mod name]", (_, args) =>
        {
            bool all = args.FirstOrDefault() == "all";
            string? mod = args.Skip(all ? 1 : 0).FirstOrDefault();
            var lines = diagnostics.LoggedProblems(all, mod);
            monitor.Log($"{lines.Count} logged problem(s){(mod != null ? " mentioning " + mod : "")}:", LogLevel.Info);
            foreach (string line in lines.TakeLast(40))
                monitor.Log("  " + line, LogLevel.Info);
        });
        helper.ConsoleCommands.Add("smm_give", "Give the current player any item by its qualified ID (needs Debug tools on). Usage: smm_give <id> [count], e.g. smm_give (O)388 50", Give);
    }

    private void Give(string command, string[] args)
    {
        if (!config.DebugTools)
        {
            monitor.Log("Turn on Debug tools in the Mod Master settings first.", LogLevel.Warn);
            return;
        }
        if (!Context.IsWorldReady || args.Length == 0)
        {
            monitor.Log(Context.IsWorldReady ? "Usage: smm_give <qualified id> [count]" : "Load a save first.", LogLevel.Warn);
            return;
        }
        string id = args[0].StartsWith("(") ? args[0] : "(O)" + args[0];
        if (ItemRegistry.GetData(id) == null)
        {
            monitor.Log($"No item '{id}'.", LogLevel.Warn);
            return;
        }
        int count = args.Length > 1 && int.TryParse(args[1], out int n) ? n : 1;
        Game1.player.addItemsByMenuIfNecessary(new() { ItemRegistry.Create(id, count) });
        monitor.Log($"Gave {count} x {ItemRegistry.GetData(id)!.DisplayName}.", LogLevel.Info);
    }
}
