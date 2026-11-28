using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewModdingAPI.Utilities;
using StardewModMaster.Core;
using StardewModMaster.Integrations;
using StardewModMaster.Testing;
using StardewModMaster.Tweaks;
using StardewModMaster.UI;
using StardewValley;

namespace StardewModMaster;

/// <summary>Mod entry point: loads the config, starts each tweak and the settings menus.</summary>
public sealed class ModEntry : Mod
{
    private ModConfig config = new();
    private KeybindList menuKey = new();
    private SpeedTweak speed = null!;
    private PackInfo pack = null!;
    private IGenericModConfigMenuApi? gmcm;

    public override void Entry(IModHelper helper)
    {
        config = helper.ReadConfig<ModConfig>();
        if (config.Normalize())
            helper.WriteConfig(config);
        ParseMenuKey();

        speed = new SpeedTweak(config);
        speed.Register(helper);
        new MorningTweaks(Monitor, config).Register(helper);
        pack = new PackInfo(helper, Monitor, config);
        pack.Register();

        helper.Events.GameLoop.GameLaunched += OnGameLaunched;
        helper.Events.Input.ButtonsChanged += OnButtonsChanged;
        helper.ConsoleCommands.Add("modmaster", "Opens the Stardew Mod Master settings menu.", (_, _) => OpenMenu());

        new SelfTest(helper, Monitor, config, pack).Register();
    }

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
        if (Context.IsWorldReady ? !Context.IsPlayerFree : Game1.activeClickableMenu is not StardewValley.Menus.TitleMenu)
            return;
        OpenMenu();
    }

    private void OpenMenu()
    {
        if (Game1.activeClickableMenu is SettingsMenu)
            return;
        var menu = new SettingsMenu(config, Save, pack.Lines(), gmcm != null);
        if (Game1.activeClickableMenu is StardewValley.Menus.TitleMenu)
            StardewValley.Menus.TitleMenu.subMenu = menu;
        else
            Game1.activeClickableMenu = menu;
    }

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
