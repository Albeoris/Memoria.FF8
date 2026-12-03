namespace Memoria.FF8.Runtime;

public sealed record BattleNativeSlotsRoll(byte MagicId, byte Repetitions)
{
    public BattleTargetSelection? PreflightSelection { get; init; }
}

public static class NativeBattleSlotsRules
{
    //4847F0 packs at most three consecutive command16 target WORDs into one invocation.
    internal const int MaxQueuedRepetitions = 3;

    public static BattleNativeSlotsRoll Roll(BattleNativeLimitDefinition rules, int level, byte crisis, NativeBattleRandomState random, out NativeBattleRandomState next, NativeSlotsPolicy? policy = null, int? weaponId = null)
    {
        next = random.Draw(out byte levelRoll).Draw(out byte bucketRoll).Draw(out byte spellRoll).Draw(out byte repeatRoll);
        return Roll(rules, level, crisis, levelRoll, bucketRoll, spellRoll, repeatRoll, policy, weaponId);
    }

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

    public static T SelectPriorityTarget<T>(BattleNativeAction action, bool enemy, T preferred, IEnumerable<T> candidates, Func<T, bool> absorbs, Func<T, int> statusPriority, Func<T, long> hitPoints, Func<T, int> position)
    {
        bool healing = !enemy && action.AttackType is 3 or 4 or 21 or 25 or 32;
        bool statuses = action.AttackType is not (3 or 4 or 5 or 6 or 13 or 16 or 21 or 25 or 32) && (action.Statuses0 != 0 || action.Statuses1 != 0);
        bool damaging = enemy && action.AttackType is 2 or 8 or 11 or 15 or 20 or 22 or 26 or 33;
        if (!healing && !statuses && !damaging)
        {
            return preferred;
        }

        int preferredPosition = position(preferred);
        return candidates.OrderBy(candidate => damaging && absorbs(candidate))
            .ThenBy(candidate => statuses ? statusPriority(candidate) : 0)
            .ThenBy(candidate => healing ? hitPoints(candidate) : 0)
            .ThenBy(candidate => position(candidate) != preferredPosition)
            .ThenBy(position)
            .First();
    }

    public static int StatusPriority(BattleNativeAction action, bool considerImmunity, ushort saved, uint battle, Func<ushort, uint, bool> hasSusceptibleStatus)
    {
        bool checkResistance = considerImmunity && action.StatusAttack != 255;
        if (checkResistance && !hasSusceptibleStatus(action.Statuses0, action.Statuses1))
        {
            return 2;
        }
        ushort missingSaved = (ushort)(action.Statuses0 & ~saved & 0x7F);
        uint missingBattle = action.Statuses1 & ~battle;
        if (missingSaved == 0 && missingBattle == 0)
        {
            return 1;
        }
        return !checkResistance || hasSusceptibleStatus(missingSaved, missingBattle) ? 0 : 2;
    }
}
