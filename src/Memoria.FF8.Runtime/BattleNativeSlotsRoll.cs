namespace Memoria.FF8.Runtime;

public sealed record BattleNativeSlotsRoll(byte MagicId, byte Repetitions)
{
    public BattleTargetSelection? PreflightSelection { get; init; }
}

public static class NativeBattleSlotsRules
{
    //4847F0 packs at most three consecutive command16 target WORDs into one invocation.
    internal const int MaxQueuedRepetitions = 3;

    /// <summary>Native48CBB0 consumes exactly four48F020 bytes, including the final repetition draw.</summary>
    public static BattleNativeSlotsRoll Roll(BattleNativeLimitDefinition rules, int level, byte crisis, byte levelRoll, byte bucketRoll, byte spellRoll, byte repeatRoll, NativeSlotsPolicy? policy = null, int? weaponId = null)
    {
        if (level is < 1 or > GameplayLevelRules.HighestLevel || crisis is < 1 or > 4 || rules.SlotsSelectionBytes.IsDefaultOrEmpty || rules.SlotsSpellBytes.IsDefaultOrEmpty)
        {
            throw new InvalidDataException("Native Slots requires the actual level, crisis and contiguous kernel26/27 bytes.");
        }
        int bucket = (policy?.Thresholds(weaponId) ?? NativeSlotsBucketThresholds.Original).Select(bucketRoll);
        int levelIndex = policy?.LevelIndex(level, weaponId) ?? Math.Min(level, GameplayLevelRules.DefaultMaximumLevel) / 10;
        int selectionOffset = 12 * bucket + levelRoll % 5 + levelIndex + crisis - 1;
        if (selectionOffset >= rules.SlotsSelectionBytes.Length)
        {
            throw new InvalidDataException("Native Slots selection lies outside the preserved contiguous kernel tables.");
        }
        int spellOffset = 2 * ((spellRoll & 7) + 8 * rules.SlotsSelectionBytes[selectionOffset]);
        if (spellOffset + 1 >= rules.SlotsSpellBytes.Length || rules.SlotsSpellBytes[spellOffset + 1] == 0)
        {
            throw new InvalidDataException("Native Slots pair has no preserved spell or nonzero repetition bound.");
        }
        return new BattleNativeSlotsRoll(rules.SlotsSpellBytes[spellOffset], (byte)(repeatRoll % rules.SlotsSpellBytes[spellOffset + 1] + 1));
    }
}
