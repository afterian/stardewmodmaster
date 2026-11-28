using StardewModdingAPI;
using StardewModMaster.Core;
using StardewValley;
using StardewValley.Buffs;

namespace StardewModMaster.Tweaks;

/// <summary>Extra movement speed, as a hidden endless buff that is kept in step with the setting.</summary>
internal sealed class SpeedTweak
{
    private const string BuffId = "afterian.StardewModMaster_Speed";
    private readonly ModConfig config;
    private int applied;

    public SpeedTweak(ModConfig config) => this.config = config;

    public void Register(IModHelper helper)
    {
        helper.Events.GameLoop.SaveLoaded += (_, _) => applied = 0;
        helper.Events.GameLoop.DayStarted += (_, _) => applied = 0;   // buffs are cleared overnight
        helper.Events.GameLoop.OneSecondUpdateTicked += (_, _) => Apply();
    }

    /// <summary>Called every second and right after the settings change.</summary>
    public void Apply()
    {
        if (!Context.IsWorldReady)
            return;
        Farmer player = Game1.player;
        int want = config.SpeedBonus;
        bool has = player.hasBuff(BuffId);
        if (want == applied && has == (want > 0))
            return;

        if (has)
            player.buffs.Remove(BuffId);
        if (want > 0)
        {
            var effects = new BuffEffects();
            effects.Speed.Value = want;
            player.applyBuff(new Buff(BuffId, source: "Stardew Mod Master", duration: Buff.ENDLESS, effects: effects) { visible = false });
        }
        applied = want;
    }
}
