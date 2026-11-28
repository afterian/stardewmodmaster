using System.Collections.Generic;
using System.Linq;
using StardewModdingAPI;
using StardewModMaster.Core;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;

namespace StardewModMaster.Tweaks;

/// <summary>What one morning pass did.</summary>
internal readonly record struct MorningResult(int Petted, int Bowls, int Fences, int Watered);

/// <summary>
/// The farm chores Mod Master can do at the start of each day. Only the host changes the world
/// (in multiplayer the changes sync to everyone else).
/// </summary>
internal sealed class MorningTweaks
{
    private readonly IMonitor monitor;
    private readonly ModConfig config;

    public MorningTweaks(IMonitor monitor, ModConfig config)
    {
        this.monitor = monitor;
        this.config = config;
    }

    public void Register(IModHelper helper)
    {
        helper.Events.GameLoop.DayStarted += (_, _) =>
        {
            if (Context.IsMainPlayer)
                Run();
        };
    }

    /// <summary>
    /// Does the enabled chores in every location, or only in <paramref name="only"/> (the play-tester's scratch room).
    /// </summary>
    public MorningResult Run(IEnumerable<GameLocation>? only = null)
    {
        if (!config.AutoPetAnimals && !config.FillPetBowls && !config.NoFenceDecay && !config.WaterCropsEachMorning)
            return default;

        int petted = 0, bowls = 0, fences = 0, watered = 0;
        void Do(GameLocation location)
        {
            try
            {
                if (config.AutoPetAnimals)
                {
                    foreach (FarmAnimal animal in location.animals.Values.ToList())
                    {
                        // Auto-petting (like the Auto-Petter) sets wasAutoPet in 1.6, not wasPet.
                        if (animal.wasPet.Value || animal.wasAutoPet.Value)
                            continue;
                        animal.pet(Game1.player, is_auto_pet: true);
                        petted++;
                    }
                }

                if (config.FillPetBowls)
                {
                    foreach (PetBowl bowl in location.buildings.OfType<PetBowl>())
                    {
                        if (!bowl.watered.Value)
                        {
                            bowl.watered.Value = true;
                            bowls++;
                        }
                    }
                }

                if (config.NoFenceDecay)
                {
                    foreach (Fence fence in location.objects.Values.OfType<Fence>())
                    {
                        if (fence.health.Value < fence.maxHealth.Value)
                        {
                            fence.health.Value = fence.maxHealth.Value;
                            fences++;
                        }
                    }
                }

                if (config.WaterCropsEachMorning)
                {
                    foreach (HoeDirt dirt in location.terrainFeatures.Values.OfType<HoeDirt>())
                        watered += Water(dirt);
                    foreach (IndoorPot pot in location.objects.Values.OfType<IndoorPot>())
                        watered += Water(pot.hoeDirt.Value);
                }
            }
            catch (System.Exception ex)
            {
                monitor.Log($"Morning tweaks skipped {location.NameOrUniqueName}: {ex.Message}", LogLevel.Warn);
            }
        }

        if (only != null)
        {
            foreach (var location in only)
                Do(location);
        }
        else
        {
            Utility.ForEachLocation(location =>
            {
                Do(location);
                return true;
            });
        }

        monitor.Log($"Morning tweaks: petted {petted} animals, filled {bowls} pet bowls, repaired {fences} fences, watered {watered} crops.", LogLevel.Trace);
        return new MorningResult(petted, bowls, fences, watered);
    }

    private static int Water(HoeDirt? dirt)
    {
        if (dirt?.crop == null || dirt.state.Value == HoeDirt.watered)
            return 0;
        dirt.state.Value = HoeDirt.watered;
        return 1;
    }
}
