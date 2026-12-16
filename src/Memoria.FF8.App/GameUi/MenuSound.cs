namespace Memoria.FF8.GameUi;

/// <summary>Device-only feedback; never a saved game or event-VM audio command.</summary>
public enum MenuSound
{
    Move = 1,
    Confirm = 2,
    Cancel = 3,
    BattleCommandCursor = 4,
    Error = 5,
    ItemUsed = 8,
    LevelUp = 9,
    Recovery = 10,
    StatusRecovery = 11,
    GuardianForceAbilityLearned = 16,
    SaveBlocksReady = GuardianForceAbilityLearned,
    Junction = 17,
    SaveLoadComplete = 19,
    BattleLimitCursor = 21,
    WeaponRemodelComplete = 25,
    RefinementComplete = 29
}
