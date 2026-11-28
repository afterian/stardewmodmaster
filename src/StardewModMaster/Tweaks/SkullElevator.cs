using System;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewModMaster.Core;
using StardewModMaster.UI;
using StardewValley;
using StardewValley.Locations;

namespace StardewModMaster.Tweaks;

/// <summary>
/// An elevator for the Skull Cavern, like the Mines one: going in from the desert opens it, with a stop
/// for every level reached (every 5 up to 100, then every 50). Picking one rides straight down.
/// </summary>
internal sealed class SkullElevator
{
    /// <summary>The deepest Skull Cavern level this player reached, kept in the save with the player.</summary>
    public const string DeepestKey = "afterian.StardewModMaster/SkullCavernDeepest";
    /// <summary>Mine levels above this are the Skull Cavern (level 1 = mine level 121).</summary>
    public const int Offset = 120;
    private const int QuarryMineLevel = 77377;

    private readonly ModConfig config;
    private bool pending;

    public SkullElevator(ModConfig config) => this.config = config;

    public void Register(IModHelper helper)
    {
        helper.Events.Player.Warped += OnWarped;
        helper.Events.GameLoop.UpdateTicked += OnUpdateTicked;
    }

    /// <summary>The Skull Cavern level of a location, or 0 if it isn't one.</summary>
    public static int SkullLevel(GameLocation? location) =>
        location is MineShaft m && m.mineLevel > Offset && m.mineLevel != QuarryMineLevel ? m.mineLevel - Offset : 0;

    /// <summary>The deepest level reached: this player's own record, or the farm's (the game tracks that, like for the Mines elevator).</summary>
    public int Deepest()
    {
        int own = Game1.player.modData.TryGetValue(DeepestKey, out string? v) && int.TryParse(v, out int n) ? n : 0;
        return Math.Max(0, Math.Max(own, MineShaft.lowestLevelReached - Offset));
    }

    private void OnWarped(object? sender, WarpedEventArgs e)
    {
        if (!e.IsLocalPlayer)
            return;
        int level = SkullLevel(e.NewLocation);
        if (level <= 0)
            return;
        int own = Game1.player.modData.TryGetValue(DeepestKey, out string? v) && int.TryParse(v, out int n) ? n : 0;
        if (level > own)
            Game1.player.modData[DeepestKey] = level.ToString();
        // Going in from the desert, like stepping into the Mines: offer the elevator.
        if (level == 1 && e.OldLocation?.Name == "SkullCave" && config.SkullCavernElevator && SkullElevatorStops.For(Deepest()).Count > 1)
            pending = true;
    }

    private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
    {
        if (!pending || !Context.IsWorldReady)
            return;
        if (SkullLevel(Game1.currentLocation) != 1)
        {
            pending = false;
            return;
        }
        if (!Context.IsPlayerFree || Game1.isWarping || Game1.globalFade)
            return;
        pending = false;
        Open();
    }

    /// <summary>Opens the elevator where the player is.</summary>
    public SkullElevatorMenu Open()
    {
        var menu = new SkullElevatorMenu(SkullElevatorStops.For(Deepest()), Math.Max(1, SkullLevel(Game1.currentLocation)),
            level => Game1.enterMine(Offset + level));
        Game1.activeClickableMenu = menu;
        return menu;
    }
}
