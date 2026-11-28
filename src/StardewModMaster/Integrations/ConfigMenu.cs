using System;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewModMaster.Core;

namespace StardewModMaster.Integrations;

/// <summary>
/// Adds every Mod Master setting to Generic Mod Config Menu, if it's installed. GMCM is also the
/// one place that shows the settings of the other pack mods that register with it.
/// </summary>
internal static class ConfigMenu
{
    public static IGenericModConfigMenuApi? Register(IModHelper helper, IManifest manifest, ModConfig config, Action saved)
    {
        var api = helper.ModRegistry.GetApi<IGenericModConfigMenuApi>("spacechase0.GenericModConfigMenu");
        if (api == null)
            return null;

        api.Register(manifest,
            reset: () => config.CopyFrom(new ModConfig()),
            save: () => { config.Normalize(); helper.WriteConfig(config); saved(); });

        string? section = null;
        foreach (var s in SettingsCatalog.All)
        {
            if (s.Section != section)
            {
                section = s.Section;
                string title = section;
                api.AddSectionTitle(manifest, () => title);
            }
            var def = s;
            switch (def.Kind)
            {
                case SettingKind.Toggle:
                    api.AddBoolOption(manifest, () => def.GetToggle(config), v => def.SetToggle(config, v), () => def.Name, () => def.Tooltip, def.Id);
                    break;
                case SettingKind.Number:
                    api.AddNumberOption(manifest, () => def.GetNumber(config), v => def.SetNumber(config, v), () => def.Name, () => def.Tooltip,
                        def.Min, def.Max, 1, v => def.Min == 0 && v == 0 ? "Off" : v.ToString(), def.Id);
                    break;
                case SettingKind.Keybind:
                    api.AddKeybindList(manifest, () => KeybindList.Parse(def.GetText(config)), v => def.SetText(config, v.ToString()), () => def.Name, () => def.Tooltip, def.Id);
                    break;
            }
        }
        return api;
    }
}
