using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public enum AngelWingSpellSlot
{
    EnemyUtility,
    AllyUtility,
    ElementalAttack,
    Attack,
    UtilityOrAttack,
    AttackOrUtility
}

[Flags]
public enum AngelWingElement : byte
{
    Fire = 1,
    Ice = 2,
    Lightning = 4,
    Earth = 8,
    Poison = 16,
    Wind = 32,
    Water = 64,
    Holy = 128
}

public sealed record AngelWingSequence(
    [property: JsonRequired] ImmutableArray<NativeStatusId> RequiredStatuses,
    [property: JsonRequired] ImmutableArray<AngelWingSpellSlot> Slots)
{
    public bool FillMissingUtility { get; init; }
}

public sealed record AngelWingPolicy(
    [property: JsonRequired] ImmutableArray<AngelWingSequence> Sequences,
    [property: JsonRequired] ImmutableArray<AngelWingElement> Elements,
    [property: JsonRequired] int EnemyStatusResistanceBelowPercent,
    [property: JsonRequired] int AllyMissingHpAbovePercent,
    [property: JsonRequired] bool PreferDifferentEnemies,
    [property: JsonRequired] ImmutableArray<NativeStatusId> BlockedIncomingStatuses)
{
    private const int MaxSlots = 6;

    public ImmutableArray<NativeStatusId> ExcludedUtilityStatuses { get; init; } = [];

    [JsonIgnore]
    public uint BlockedBattleStatusMask => (uint)(StatusMask(BlockedIncomingStatuses) >> 16);

    [JsonIgnore]
    public ushort BlockedSavedStatusMask => (ushort)StatusMask(BlockedIncomingStatuses);

    public void Validate()
    {
        if (EnemyStatusResistanceBelowPercent is < 0 or > 100 || AllyMissingHpAbovePercent is < 0 or > 100)
        {
            throw new InvalidDataException("Angel Wing thresholds must be integers from 0 through 100.");
        }
        if (Elements.IsDefault || Elements.Any(element => !Enum.IsDefined(element)) || Elements.Distinct().Count() != Elements.Length)
        {
            throw new InvalidDataException("Angel Wing elements must be distinct supported elemental families.");
        }
        RequireStatuses(BlockedIncomingStatuses, "blockedIncomingStatuses");
        RequireStatuses(ExcludedUtilityStatuses, "excludedUtilityStatuses");
        if (Sequences.IsDefaultOrEmpty)
        {
            throw new InvalidDataException("Angel Wing requires at least one sequence.");
        }

        HashSet<ulong> seen = [];
        foreach (AngelWingSequence sequence in Sequences)
        {
            if (sequence is null || sequence.Slots.IsDefaultOrEmpty || sequence.Slots.Length > MaxSlots || sequence.Slots.Any(slot => !Enum.IsDefined(slot)))
            {
                throw new InvalidDataException($"Each Angel Wing sequence must declare one through {MaxSlots} supported spell slots.");
            }
            RequireStatuses(sequence.RequiredStatuses, "requiredStatuses");
            if (!seen.Add(StatusMask(sequence.RequiredStatuses)))
            {
                throw new InvalidDataException("Angel Wing sequences must have distinct required status sets.");
            }
        }
        if (!seen.Contains(0))
        {
            throw new InvalidDataException("Angel Wing requires a fallback sequence with an empty required status set.");
        }
    }

    private static void RequireStatuses(ImmutableArray<NativeStatusId> statuses, string property)
    {
        if (statuses.IsDefault || statuses.Any(status => !Enum.IsDefined(status)) || statuses.Distinct().Count() != statuses.Length)
        {
            throw new InvalidDataException($"Angel Wing {property} must contain distinct supported statuses.");
        }
    }

    private static ulong StatusMask(ImmutableArray<NativeStatusId> statuses)
    {
        ulong mask = 0;
        foreach (NativeStatusId status in statuses)
        {
            mask |= 1UL << (int)status;
        }
        return mask;
    }
}
