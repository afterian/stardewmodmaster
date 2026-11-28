using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewModMaster.Core;
using StardewModMaster.Tweaks;

namespace StardewModMaster.Testing;

/// <summary>
/// Launched with SMM_SELFTEST=1 (deploy/pc/selftest.ps1) it checks Mod Master and the pack at the
/// title screen, writes the report and quits the game. No save is loaded or written.
/// </summary>
internal sealed class SelfTest
{
    public const string Marker = "SMM-SELFTEST";
    private readonly IModHelper helper;
    private readonly IMonitor monitor;
    private readonly ModConfig config;
    private readonly PackInfo pack;
    private int ticks;

    public SelfTest(IModHelper helper, IMonitor monitor, ModConfig config, PackInfo pack)
    {
        this.helper = helper;
        this.monitor = monitor;
        this.config = config;
        this.pack = pack;
    }

    public void Register()
    {
        if (Environment.GetEnvironmentVariable("SMM_SELFTEST") != "1")
            return;
        monitor.Log($"{Marker}: running; the game closes by itself when it's done.", LogLevel.Info);
        // A few seconds after launch, so every mod's GameLaunched has run.
        helper.Events.GameLoop.UpdateTicked += (_, _) =>
        {
            if (++ticks == 300)
                Run();
        };
    }

    private void Run()
    {
        var checks = new List<(string Name, bool Ok, string Detail)>();
        void Check(string name, Func<string?> body)
        {
            try
            {
                string? problem = body();
                checks.Add((name, problem == null, problem ?? "ok"));
            }
            catch (Exception ex)
            {
                checks.Add((name, false, ex.GetType().Name + ": " + ex.Message));
            }
        }

        Check("config loads and is in range", () => config.Normalize() ? "config.json had values out of range" : null);
        Check("every setting has a menu entry", () =>
        {
            var listed = SettingsCatalog.All.Select(s => s.Id).ToHashSet();
            var missing = typeof(ModConfig).GetProperties().Select(p => p.Name).Where(n => !listed.Contains(n)).ToList();
            return missing.Count == 0 ? null : "missing: " + string.Join(", ", missing);
        });
        Check("menu key parses", () => KeybindList.TryParse(config.MenuKey, out _, out string[] e) ? null : string.Join("; ", e));
        Check("settings menu opens", () =>
        {
            _ = new UI.SettingsMenu(config, () => { }, pack.Lines(), false);
            return null;
        });
        foreach (string id in (Environment.GetEnvironmentVariable("SMM_SELFTEST_EXPECT") ?? "")
                     .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string modId = id;
            Check($"mod loaded: {modId}", () => helper.ModRegistry.IsLoaded(modId) ? null : "not loaded (see the SMAPI log for why)");
        }

        bool pass = checks.All(c => c.Ok);
        var text = new StringBuilder();
        text.AppendLine($"{Marker} RESULT: {(pass ? "PASS" : "FAIL")} ({checks.Count(c => c.Ok)}/{checks.Count} checks passed)");
        text.AppendLine($"Mod Master {helper.ModRegistry.Get("afterian.StardewModMaster")?.Manifest.Version}, {DateTime.Now:yyyy-MM-dd HH:mm}");
        text.AppendLine("Mod pack: " + string.Join(", ", pack.Lines()));
        foreach (var c in checks)
            text.AppendLine($"  [{(c.Ok ? "pass" : "FAIL")}] {c.Name}{(c.Ok ? "" : ": " + c.Detail)}");

        string path = Environment.GetEnvironmentVariable("SMM_SELFTEST_REPORT") is { Length: > 0 } p ? p : Path.Combine(helper.DirectoryPath, "selftest-report.txt");
        try
        {
            File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            monitor.Log($"{Marker}: couldn't write the report to {path}: {ex.Message}", LogLevel.Error);
        }
        monitor.Log(text.ToString(), pass ? LogLevel.Info : LogLevel.Error);
        Environment.Exit(pass ? 0 : 1);
    }
}
