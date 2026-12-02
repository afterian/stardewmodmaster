using System;
using System.Collections.Generic;
using System.Linq;
using StardewModdingAPI;
using StardewModMaster.Core;
using StardewValley;
using StardewValley.Menus;

namespace StardewModMaster.Tweaks;

/// <summary>
/// Creative mode: a free catalog (a shop where everything costs 0g) for every installed mod that adds
/// items, and one for the base game. Mods name their items after their own ID (e.g.
/// "afterian.StardewMeow_CatBed"), which is how each item is matched to its mod.
/// </summary>
internal sealed class CreativeCatalogs
{
    public const string BaseGame = "Base game";
    public const string ShopIdPrefix = "afterian.StardewModMaster_Catalog_";

    private readonly IModHelper helper;
    private readonly ModConfig config;
    private readonly IMonitor monitor;

    public CreativeCatalogs(IModHelper helper, ModConfig config, IMonitor monitor)
    {
        this.helper = helper;
        this.config = config;
        this.monitor = monitor;
    }

    /// <summary>Every catalog: a mod's name (or <see cref="BaseGame"/>) and its items' qualified IDs, mods first by name.</summary>
    public List<(string Name, string ModId, List<string> Items)> Catalogs()
    {
        var mods = helper.ModRegistry.GetAll()
            .Select(m => (m.Manifest.UniqueID, m.Manifest.Name))
            .OrderByDescending(m => m.UniqueID.Length)   // the longest matching ID wins
            .ToList();
        var byMod = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var baseGame = new List<string>();
        foreach (var type in ItemRegistry.ItemTypes)
        {
            IEnumerable<string> ids;
            try { ids = type.GetAllIds().ToList(); }
            catch (Exception ex) { monitor.Log($"Creative mode: couldn't list {type.Identifier} items: {ex.Message}", LogLevel.Trace); continue; }
            foreach (string id in ids)
            {
                string qualified = type.Identifier + id;
                string? owner = mods.FirstOrDefault(m => ModItemIds.OwnedBy(id, m.UniqueID)).UniqueID;
                if (owner == null)
                    baseGame.Add(qualified);
                else
                {
                    if (!byMod.TryGetValue(owner, out var list))
                        byMod[owner] = list = new List<string>();
                    list.Add(qualified);
                }
            }
        }
        var result = byMod
            .Select(kv => (Name: mods.First(m => m.UniqueID.Equals(kv.Key, StringComparison.OrdinalIgnoreCase)).Name, ModId: kv.Key, Items: kv.Value))
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (baseGame.Count > 0)
            result.Add((BaseGame, "", baseGame));
        return result;
    }

    /// <summary>The settings menu buttons: one per catalog, shown while Creative mode is on.</summary>
    public List<(string Label, string Tooltip, Action Run)> Actions()
    {
        if (!config.CreativeMode)
            return new();
        return Catalogs()
            .Select(c => ($"Catalog: {c.Name} ({c.Items.Count})", $"Everything {c.Name} adds, free.", (Action)(() => Open(c.Name, c.Items))))
            .ToList();
    }

    /// <summary>Opens a catalog as a shop where everything is free and never runs out. Returns it.</summary>
    public ShopMenu? Open(string name, IEnumerable<string> items)
    {
        if (!Context.IsWorldReady)
        {
            Game1.addHUDMessage(new HUDMessage("Load a save first, then open a catalog.", HUDMessage.error_type));
            return null;
        }
        var stock = new Dictionary<ISalable, ItemStockInformation>();
        foreach (string id in items)
        {
            try
            {
                var item = ItemRegistry.Create(id, allowNull: true);
                if (item != null && !item.Name.Contains("Error Item", StringComparison.OrdinalIgnoreCase))
                    stock[item] = new ItemStockInformation(0, ShopMenu.infiniteStock);
            }
            catch (Exception ex)
            {
                monitor.Log($"Creative mode: skipped {id}: {ex.Message}", LogLevel.Trace);
            }
        }
        var menu = new ShopMenu(ShopIdPrefix + name.Replace(' ', '_'), stock);
        Game1.activeClickableMenu = menu;
        return menu;
    }
}
