using System.Collections.Generic;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewModdingAPI.Utilities;
using StardewModMaster.Core;
using StardewModMaster.Integrations;
using StardewModMaster.Testing;
using StardewModMaster.Tweaks;
using StardewModMaster.UI;
using StardewValley;
using StardewValley.Menus;

namespace StardewModMaster;

/// <summary>Mod entry point: loads the config, starts each tweak, the settings menus and the play-tester.</summary>
public sealed class ModEntry : Mod
{
    /// <summary>Debug button labels in the settings menu (the play-tester clicks them by name).</summary>
    internal const string ButtonPackCheck = "Check the mod pack now";
    internal const string ButtonReport = "Write a debug report";

    private ModConfig config = new();
    private KeybindList menuKey = new();
    private SpeedTweak speed = null!;
    private KrobusShop krobus = null!;
    private SkullElevator skull = null!;
    private KeepItemsOnDeath keepItems = null!;
    private CreativeCatalogs catalogs = null!;
    private PackInfo pack = null!;
    private Diagnostics diagnostics = null!;
    private TestRunner tester = null!;
    private readonly ScenarioRegistry playTests = new();
    private CombatLab combat = null!;
    private IGenericModConfigMenuApi? gmcm;

    public override void Entry(IModHelper helper)
    {
        config = helper.ReadConfig<ModConfig>();
        // Once per PC/Deck: the morning chores became off by default, so turn them off in older configs too.
        // The marker is kept outside the mod folder, which the Deck launcher replaces on every update.
        // (Not in a play-test session, whose separate Mods folder has its own config.)
        if (System.Environment.GetEnvironmentVariable("SMM_SELFTEST") != "1" && helper.Data.ReadGlobalData<string>(ModConfig.ChoresOffMarker) == null)
        {
            config.TurnChoresOff();
            helper.WriteConfig(config);
            helper.Data.WriteGlobalData(ModConfig.ChoresOffMarker, "done");
            Monitor.Log("Turned the morning chores off (new defaults); switch them back on in the Mod Master menu if you want them.", LogLevel.Info);
        }
        if (config.Normalize())
            helper.WriteConfig(config);
        ParseMenuKey();

        speed = new SpeedTweak(config);
        speed.Register(helper);
        krobus = new KrobusShop(helper, config);
        krobus.Register();
        skull = new SkullElevator(config);
        skull.Register(helper);
        keepItems = new KeepItemsOnDeath(config, Monitor);
        keepItems.Register(helper);
        catalogs = new CreativeCatalogs(helper, config, Monitor);
        var morning = new MorningTweaks(Monitor, config);
        morning.Register(helper);
        pack = new PackInfo(helper, Monitor, config);
        pack.Register();
        diagnostics = new Diagnostics(helper, Monitor, pack);
        Diagnostics.PreloadOnlineLibraries(Monitor);

        helper.Events.GameLoop.GameLaunched += OnGameLaunched;
        helper.Events.Input.ButtonsChanged += OnButtonsChanged;
        helper.ConsoleCommands.Add("modmaster", "Opens the Stardew Mod Master settings menu.", (_, _) => OpenMenu());
        new Testing.DebugCommands(helper, Monitor, config, pack, diagnostics).Register();
        combat = new CombatLab(helper, Monitor, config, Save);
        combat.Register();
        helper.Events.GameLoop.SaveLoaded += (_, _) => combat.AddKnownModBosses(); // after every mod's GameLaunched
        EventWatch.Register(helper, Monitor);

        tester = new TestRunner(helper, Monitor, new TestServices
        {
            Config = config,
            Speed = speed,
            Krobus = krobus,
            Skull = skull,
            KeepItems = keepItems,
            Catalogs = catalogs,
            Morning = morning,
            Pack = pack,
            Diagnostics = diagnostics,
            Combat = combat,
            OpenMenu = OpenMenu,
            Registry = playTests,
        });
        tester.Register();
        new CutsceneLab(helper, Monitor, () => tester.Running).Register();
    }

    /// <summary>
    /// The test API (Api/IModMasterTestApi.cs) other mods use to add and run their own play-tests. Each mod gets its
    /// own copy, so its scenarios are filed under its name.
    /// </summary>
    public override object? GetApi(IModInfo mod) => new ModMasterTestApi(mod.Manifest, playTests, tester, Monitor);

    private void OnGameLaunched(object? sender, GameLaunchedEventArgs e)
    {
        gmcm = ConfigMenu.Register(Helper, ModManifest, config, Applied);
        Monitor.Log(gmcm != null
            ? "Settings: Generic Mod Config Menu and the built-in menu."
            : "Settings: built-in menu (Generic Mod Config Menu isn't installed).", LogLevel.Trace);
    }

    private void OnButtonsChanged(object? sender, ButtonsChangedEventArgs e)
    {
        if (!menuKey.JustPressed())
            return;
        // Only from the world or the title screen, never on top of another menu or during a cutscene.
        if (Context.IsWorldReady ? !Context.IsPlayerFree : Game1.activeClickableMenu is not TitleMenu)
            return;
        OpenMenu();
    }

    private SettingsMenu? OpenMenu()
    {
        if (Game1.activeClickableMenu is SettingsMenu open)
            return open;
        var menu = new SettingsMenu(config, Save, pack.Lines(), gmcm != null, DebugActions(), combat.Actions(), () => catalogs.Actions());
        if (Game1.activeClickableMenu is TitleMenu)
            TitleMenu.subMenu = menu;
        else
            Game1.activeClickableMenu = menu;
        return menu;
    }

    /// <summary>The settings menu's Debug buttons (shown while Debug tools is on). They work with a controller, so a Deck needs no console.</summary>
    private List<(string Label, string Tooltip, System.Action Run)> DebugActions() => new()
    {
        (ButtonPackCheck, "Runs the pack, online and startup checks now and shows the result. Nothing is saved or changed.", () =>
        {
            if (!Context.IsWorldReady)
            {
                Game1.addHUDMessage(new HUDMessage("Load a save first, then run the pack check.", HUDMessage.error_type));
                return;
            }
            Game1.exitActiveMenu();
            if (!tester.StartNow("startup", "pack", "online"))
                Game1.addHUDMessage(new HUDMessage("A play-test is already running.", HUDMessage.error_type));
        }),
        (ButtonReport, "Writes debug-report.txt in the Mod Master folder: how the game started, online status, mods and errors. Send it when something's wrong.", () =>
        {
            string path = diagnostics.WriteReport();
            Game1.addHUDMessage(new HUDMessage("Debug report saved: " + path, HUDMessage.newQuest_type));
        }),
        ("Run the full play-test", "Runs every play-test scenario on this save in a scratch room, then puts your backpack and position back. Nothing is saved.", () =>
        {
            if (!Context.IsWorldReady)
            {
                Game1.addHUDMessage(new HUDMessage("Load a save first, then run the play-test.", HUDMessage.error_type));
                return;
            }
            Game1.exitActiveMenu();
            if (!tester.StartNow())
                Game1.addHUDMessage(new HUDMessage("A play-test is already running.", HUDMessage.error_type));
        }),
    };

    /// <summary>The built-in menu saves on every change.</summary>
    private void Save()
    {
        config.Normalize();
        Helper.WriteConfig(config);
        Applied();
    }

    /// <summary>Takes a saved change into effect right away.</summary>
    private void Applied()
    {
        ParseMenuKey();
        speed.Apply();
        krobus.Apply();
    }

    private void ParseMenuKey()
    {
        if (KeybindList.TryParse(config.MenuKey, out var parsed, out string[] errors))
            menuKey = parsed;
        else
            Monitor.Log($"MenuKey '{config.MenuKey}' isn't valid ({string.Join("; ", errors)}). Using the default.", LogLevel.Warn);
        if (menuKey.Keybinds.Length == 0)
            menuKey = KeybindList.Parse(new ModConfig().MenuKey);
    }
}
