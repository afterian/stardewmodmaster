using System.Linq;
using StardewModdingAPI;
using StardewModMaster.Core;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;

namespace StardewModMaster.Tweaks;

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
        helper.Events.GameLoop.DayStarted += (_, _) => OnDayStarted();
    }

    private void OnDayStarted()
    {
        if (!Context.IsMainPlayer)
            return;
        if (!config.AutoPetAnimals && !config.FillPetBowls && !config.NoFenceDecay && !config.WaterCropsEachMorning)
            return;

        int petted = 0, bowls = 0, fences = 0, watered = 0;
        Utility.ForEachLocation(location =>
        {
            try
            {
                if (config.AutoPetAnimals)
                {
                    foreach (FarmAnimal animal in location.animals.Values.ToList())
                    {
                        if (animal.wasPet.Value)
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
            return true;
        });

        monitor.Log($"Morning tweaks: petted {petted} animals, filled {bowls} pet bowls, repaired {fences} fences, watered {watered} crops.", LogLevel.Trace);
    }

    private static int Water(HoeDirt? dirt)
    {
        if (dirt?.crop == null || dirt.state.Value == HoeDirt.watered)
            return 0;
        dirt.state.Value = HoeDirt.watered;
        return 1;
    }
}
