using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using StardewModdingAPI;
using StardewModMaster.Tweaks;
using StardewValley;

namespace StardewModMaster.Testing;

/// <summary>
/// Pack-wide debugging: how the game was started, whether Steam's online services connected, which
/// mods loaded, and the errors mods logged. Written as a report (smm_report, or the settings menu's
/// Debug section) that's easy to send for help, and used by the play-tester's pack and online checks.
/// </summary>
internal sealed class Diagnostics
{
    private readonly IModHelper helper;
    private readonly IMonitor monitor;
    private readonly PackInfo pack;

    public Diagnostics(IModHelper helper, IMonitor monitor, PackInfo pack)
    {
        this.helper = helper;
        this.monitor = monitor;
        this.pack = pack;
    }

    public string ReportPath => Path.Combine(helper.DirectoryPath, "debug-report.txt");

    /// <summary>Steam's launch variables as they were when the mod loaded. Read once, early (the
    /// mod entry builds a Diagnostics before the game starts Steam): the game's own Steam start-up
    /// sets SteamAppId on itself afterwards, even when Steam didn't start it.</summary>
    private static readonly string? LaunchSteamAppId, LaunchSteamGameId;

    static Diagnostics()
    {
        LaunchSteamAppId = Environment.GetEnvironmentVariable("SteamAppId");
        LaunchSteamGameId = Environment.GetEnvironmentVariable("SteamGameId");
    }

    /// <summary>True when Steam started the game (it sets these for the game and everything it starts).</summary>
    public static bool StartedBySteam => !string.IsNullOrEmpty(LaunchSteamAppId) || !string.IsNullOrEmpty(LaunchSteamGameId);

    /// <summary>
    /// The game's online services (what the Co-op screen waits for), read from the game's SDK helper.
    /// Read by reflection, since it isn't public API and differs between platforms.
    /// </summary>
    public (bool? Finished, bool? Networking, string Detail) OnlineStatus()
    {
        try
        {
            var program = typeof(Game1).Assembly.GetType("StardewValley.Program");
            object? sdk = Get(program, null, "sdk");
            if (sdk == null)
                return (null, null, "no SDK helper (offline build?)");
            bool? finished = Get(sdk.GetType(), sdk, "ConnectionFinished") as bool?;
            object? net = Get(sdk.GetType(), sdk, "Networking");
            return (finished, net != null, $"{sdk.GetType().Name}: connection finished={finished?.ToString() ?? "?"}, networking={(net == null ? "none" : net.GetType().Name)}");
        }
        catch (Exception ex)
        {
            return (null, null, $"couldn't read: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static object? Get(Type? type, object? target, string name)
    {
        if (type == null)
            return null;
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        if (type.GetProperty(name, flags) is { } p)
            return p.GetValue(target);
        if (type.GetField(name, flags) is { } f)
            return f.GetValue(target);
        return null;
    }

    /// <summary>The game's native online libraries for this platform (Galaxy runs co-op invites; Steam the rest).</summary>
    public static string[] NativeLibraryNames =>
        OperatingSystem.IsWindows() ? new[] { "Galaxy64.dll", "GalaxyCSharpGlue.dll", "steam_api64.dll" }
        : OperatingSystem.IsMacOS() ? new[] { "libGalaxy64.dylib", "libGalaxyCSharpGlue.dylib", "libsteam_api.dylib" }
        : new[] { "libGalaxy64.so", "libGalaxyCSharpGlue.so", "libsteam_api.so" };

    /// <summary>
    /// For each native online library: is it in the game folder, and does it load? A load failure gives the
    /// system's own reason (a missing file, a missing dependency, wrong architecture), which is what tells
    /// "Connecting to online services" problems apart.
    /// </summary>
    public List<(string Name, bool Exists, bool Loads, string Detail)> NativeLibraries()
    {
        var list = new List<(string, bool, bool, string)>();
        foreach (string name in NativeLibraryNames)
        {
            string path = Path.Combine(Constants.GamePath, name);
            if (!File.Exists(path))
            {
                list.Add((name, false, false, "missing from the game folder"));
                continue;
            }
            try
            {
                System.Runtime.InteropServices.NativeLibrary.Load(path);
                list.Add((name, true, true, $"loads ({new FileInfo(path).Length} bytes)"));
            }
            catch (Exception ex)
            {
                list.Add((name, true, false, ex.Message));
            }
        }
        return list;
    }

    /// <summary>What <see cref="PreloadOnlineLibraries"/> did, for the debug report.</summary>
    public static readonly List<string> PreloadResults = new();

    /// <summary>
    /// Loads the game's Galaxy libraries (co-op) from the game folder by full path, on Linux and macOS.
    /// The game asks for them by bare name once Steam answers, a few seconds after start-up, and on the
    /// Steam Deck under SMAPI that lookup can miss the game folder ("libGalaxyCSharpGlue: cannot open
    /// shared object file"), leaving Co-op stuck on "Connecting to online services". A library that is
    /// already loaded is found by name, so loading them first (libGalaxy64 before the glue that needs it)
    /// makes the game's own lookup succeed. Called from the mod entry, before that happens.
    /// </summary>
    public static void PreloadOnlineLibraries(IMonitor monitor)
    {
        if (OperatingSystem.IsWindows())
            return;
        foreach (string name in NativeLibraryNames.Where(n => n.Contains("Galaxy")))
        {
            string path = Path.Combine(Constants.GamePath, name);
            string result;
            if (!File.Exists(path))
                result = $"{name}: missing from the game folder ({Constants.GamePath})";
            else
            {
                try
                {
                    System.Runtime.InteropServices.NativeLibrary.Load(path);
                    result = $"{name}: preloaded";
                }
                catch (Exception ex)
                {
                    result = $"{name}: couldn't load: {ex.Message}";
                }
            }
            PreloadResults.Add(result);
            monitor.Log("Online libraries: " + result, result.EndsWith("preloaded") ? LogLevel.Info : LogLevel.Warn);
        }
    }

    /// <summary>SMAPI's log for this session.</summary>
    public static string SmapiLogPath => Path.Combine(Constants.DataPath, "ErrorLogs", "SMAPI-latest.txt");

    /// <summary>ERROR lines (and WARN with <paramref name="warnings"/>) in this session's SMAPI log, optionally from one mod's name.</summary>
    public List<string> LoggedProblems(bool warnings = false, string? fromMod = null)
    {
        var lines = new List<string>();
        try
        {
            if (!File.Exists(SmapiLogPath))
                return lines;
            // SMAPI keeps the file open for writing; share it.
            using var stream = new FileStream(SmapiLogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            while (reader.ReadLine() is { } line)
            {
                bool error = line.Contains(" ERROR ");
                bool warn = warnings && line.Contains(" WARN ");
                if (!error && !warn)
                    continue;
                if (fromMod != null && !line.Contains(fromMod, StringComparison.OrdinalIgnoreCase))
                    continue;
                lines.Add(line.Length > 400 ? line[..400] + "..." : line);
            }
        }
        catch (Exception ex)
        {
            lines.Add($"(couldn't read the SMAPI log: {ex.Message})");
        }
        return lines;
    }

    /// <summary>Pack mods (by name) that logged an error this session.</summary>
    public List<string> PackModsWithErrors()
    {
        var errors = LoggedProblems();
        return helper.ModRegistry.GetAll()
            .Where(m => m.Manifest.UniqueID.StartsWith("afterian.", StringComparison.OrdinalIgnoreCase))
            .Select(m => m.Manifest.Name)
            .Where(name => errors.Any(e => e.Contains("[" + name + "]")))
            .ToList();
    }

    /// <summary>Writes debug-report.txt in the mod folder and returns its path.</summary>
    public string WriteReport()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Stardew Mod Master debug report, {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"Game {Game1.version}, SMAPI {Constants.ApiVersion}, {Constants.TargetPlatform} ({Environment.OSVersion}), .NET {Environment.Version}");
        sb.AppendLine($"Started by Steam: {(StartedBySteam ? "yes" : "no")} (at launch: SteamAppId={LaunchSteamAppId ?? "-"}, SteamGameId={LaunchSteamGameId ?? "-"})");
        sb.AppendLine($"Command line: {string.Join(" ", Environment.GetCommandLineArgs())}");
        sb.AppendLine($"Working folder: {Environment.CurrentDirectory}");
        sb.AppendLine($"Game folder: {Constants.GamePath}");
        sb.AppendLine($"Online services: {OnlineStatus().Detail}");
        foreach (var lib in NativeLibraries())
            sb.AppendLine($"  {lib.Name}: {lib.Detail}");
        foreach (string line in PreloadResults)
            sb.AppendLine($"  at start-up: {line}");
        sb.AppendLine($"LD_LIBRARY_PATH={Environment.GetEnvironmentVariable("LD_LIBRARY_PATH") ?? "-"}");
        sb.AppendLine($"LD_PRELOAD={Environment.GetEnvironmentVariable("LD_PRELOAD") ?? "-"}");
        sb.AppendLine($"Save loaded: {(Context.IsWorldReady ? Constants.SaveFolderName + (Context.IsMultiplayer ? ", multiplayer" : "") : "no")}");
        sb.AppendLine();
        sb.AppendLine("Mod pack:");
        foreach (string line in pack.Lines())
            sb.AppendLine("  " + line);
        sb.AppendLine("All mods:");
        foreach (var m in helper.ModRegistry.GetAll().OrderBy(m => m.Manifest.Name))
            sb.AppendLine($"  {m.Manifest.Name} {m.Manifest.Version} ({m.Manifest.UniqueID})");
        sb.AppendLine();
        var problems = LoggedProblems(warnings: true);
        sb.AppendLine($"Errors and warnings in the SMAPI log ({problems.Count}; full log: {SmapiLogPath}):");
        foreach (string line in problems.TakeLast(60))
            sb.AppendLine("  " + line);

        File.WriteAllText(ReportPath, sb.ToString(), new UTF8Encoding(false));
        monitor.Log($"Debug report written to {ReportPath}", LogLevel.Info);
        return ReportPath;
    }
}
