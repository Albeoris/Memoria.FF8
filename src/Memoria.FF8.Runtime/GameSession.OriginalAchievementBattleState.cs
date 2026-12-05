namespace Memoria.FF8.Runtime;

public sealed partial class GameSession
{
    private GameState StageOriginalAchievementBattleState(GameState candidate, BattleLiveObservation owned)
    {
        if (candidate.PendingBattleEncounter is not { } encounter || !owned.NativeEntry || owned.EncounterId != encounter.Formation || owned.DebugOutcome is not null)
        {
            return candidate;
        }
        return StageOriginalAchievementStateObservation(candidate, OriginalAchievementState.ObserveBattle(candidate, owned));
    }
}
