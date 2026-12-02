using StardewValley;
using StardewValley.Monsters;

namespace StardewModMaster.Testing;

/// <summary>
/// Stardew Baddies' test hooks (its IStardewBaddiesApi), as Mod Master uses them. SMAPI maps this copy onto Baddies'
/// own interface by method names, so Mod Master still never references Baddies' code. Only add methods Baddies has;
/// if Baddies changes one, GetApi returns null and the boss trials say so.
/// </summary>
public interface IStardewBaddiesApi
{
    int ApiVersion { get; }
    string[] GetBossIds();
    string? GetBossJson(string bossId);
    string GetDifficulty();
    bool SetDifficulty(string level);
    Monster? SpawnBoss(string bossId, GameLocation location, int tileX, int tileY);
    Monster? SpawnWorldBoss(string bossId);
    void ResetKill(string bossId);
    bool IsKillRecorded(string bossId);
    bool KnowsRewards(string bossId);
    bool IsControlled(Monster boss);
    void SetFrozen(Monster boss, bool frozen);
    void SetCalm(Monster boss, bool calm);
    bool ForceNextAttack(Monster boss, string attackId);
    bool IsAttackAvailable(Monster boss, string attackId);
    string GetState(Monster boss);
    string GetAttack(Monster boss);
    string GetBeat(Monster boss);
    int GetPhase(Monster boss);
    double GetElapsedMs(Monster boss);
    double GetDamageTakenMultiplier(Monster boss);
    string[] GetZoneTiles(Monster boss);
    string GetExposedPart(Monster boss);
    int GetPartHitsLeft(Monster boss, string partId);
    int GetAddCount(Monster boss);
    double GetPoise(Monster boss);
    void ResetPoise(Monster boss);
    bool UseHuntersKit();
    void ClearGroundMarks(Monster boss);
    string[] GetConditions(Monster boss);
    void SetTidePaused(Monster boss, bool paused);
    string[] TakeEvents(Monster boss);
}
