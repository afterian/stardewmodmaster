using System.Collections.Generic;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewModMaster.Core;
using StardewValley;

namespace StardewModMaster.Tweaks;

/// <summary>
/// Fainting doesn't cost items or gold: the backpack and money are remembered while the player is up,
/// and once the faint is over (woken up at the clinic or at home) whatever the game took is put back.
/// Works without patching the game, so it keeps working whatever the game does on a faint.
/// </summary>
internal sealed class KeepItemsOnDeath
{
    private readonly ModConfig config;
    private readonly IMonitor monitor;
    private Item?[] items = System.Array.Empty<Item?>();
    private int money;
    private bool fainted;

    /// <summary>How many items and how much gold the last faint gave back (for the play-tester).</summary>
    public (int Items, int Gold) LastRestored { get; private set; }

    public KeepItemsOnDeath(ModConfig config, IMonitor monitor)
    {
        this.config = config;
        this.monitor = monitor;
    }

    public void Register(IModHelper helper)
    {
        helper.Events.GameLoop.UpdateTicked += OnUpdateTicked;
        helper.Events.GameLoop.SaveLoaded += (_, _) => { fainted = false; items = System.Array.Empty<Item?>(); };
    }

    private static bool Down => Game1.killScreen || Game1.player.health <= 0;

    private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
    {
        if (!Context.IsWorldReady)
            return;
        var player = Game1.player;
        if (!fainted)
        {
            if (Down)
            {
                // Keep the snapshot from the last tick the player was up.
                fainted = config.KeepItemsOnDeath && items.Length > 0;
                return;
            }
            if (items.Length != player.Items.Count)
                items = new Item?[player.Items.Count];
            for (int i = 0; i < items.Length; i++)
                items[i] = player.Items[i];
            money = player.Money;
            return;
        }

        // Wait until the faint is over: awake, no event, free to move.
        if (Down || Game1.eventUp || Game1.CurrentEvent != null || !Context.IsPlayerFree)
            return;
        fainted = false;
        Restore();
    }

    private void Restore()
    {
        var player = Game1.player;
        var current = new HashSet<Item>();
        foreach (var it in player.Items)
            if (it != null)
                current.Add(it);

        int back = 0;
        var leftOver = new List<Item>();
        for (int i = 0; i < items.Length; i++)
        {
            var it = items[i];
            if (it == null || current.Contains(it))
                continue;
            if (i < player.Items.Count && player.Items[i] == null)
                player.Items[i] = it;
            else
                leftOver.Add(it);
            back++;
        }
        foreach (var it in leftOver)
        {
            if (player.addItemToInventoryBool(it))
                continue;
            Game1.createItemDebris(it, player.getStandingPosition(), player.FacingDirection);
        }
        // Don't let Marlon sell back what was already returned.
        player.itemsLostLastDeath.Clear();

        int gold = money > player.Money ? money - player.Money : 0;
        if (gold > 0)
            player.Money = money;
        LastRestored = (back, gold);
        if (back > 0 || gold > 0)
        {
            Game1.addHUDMessage(new HUDMessage($"You kept your things ({back} item{(back == 1 ? "" : "s")}, {gold}g)."));
            monitor.Log($"Fainted: gave back {back} items and {gold}g.", LogLevel.Info);
        }
    }
}
