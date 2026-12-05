using System.Text.Json.Serialization;

namespace Memoria.FF7.Runtime;

public sealed record Ff7BattleGuestItemSelection(long RequestId, long SubmittedAt, int ActorSlot, int TargetSlot, ushort ItemId)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AutoPotion { get; init; }
}
public sealed record Ff7BattleGuestItemEffect(ushort HitPoints, uint RemoveStatuses = 0, byte ReviveDivisor = 0, byte MaximumHitPointFraction = 0, ushort FractionRecoveryLimit = 9999, byte RecoveryMultiplier = 1)
{
    [JsonIgnore]
    public Ff7BattleGuestPhysicalHit? OffensiveContact { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public byte SourceRecoveryRolls { get; init; }
    public uint RemoveParameterStatuses { get; init; }
    public ushort RemoveOriginSavedStatuses { get; init; }
}

/// <summary>Original guest items use a separate origin inventory and queue reservation.</summary>
public interface IFf7BattleGuestItems
{
    string? ItemUnsupportedReason(ushort item) => null;
    string? ItemTargetUnsupportedReason(ushort item, Ff7BattleGuestAttackTarget target) => SupportsItem(item, target) ? null : "The original item cannot be applied to this target.";
    bool IsItemTargetCapabilityPending(ushort item, Ff7BattleGuestAttackTarget target) => false;
    void PrioritizeItemTargetCapability(ushort item, Ff7BattleGuestAttackTarget target) { }
    string? PrepareItemUnsupportedReason(Ff7BattleGuestPhysicalHit prepared) => null;
    Task<string?>? PrepareItemUnsupportedReasonAsync(Ff7BattleGuestPhysicalHit prepared) => null;
    void PublishItemPreparationRefusal(Ff7BattleGuestPhysicalHit prepared, string reason) { }
    bool HasOriginItems { get; }
    IReadOnlyList<ushort> ItemIds { get; }
    int ItemStock(ushort item);
    bool ItemTargetsGroup(ushort item) => false;
    bool ItemTargetsBothSides(ushort item) => false;
    bool SupportsItem(ushort item, Ff7BattleGuestAttackTarget target);
    Ff7BattleGuestItemEffect DescribeItem(ushort item);
    void ReserveItem(Ff7BattleGuestItemSelection selection);
    void CancelItem(int target, ushort item);
    void CompleteCancelledAutoPotion(ushort item) { }
    void PrepareItem(Ff7BattleGuestPhysicalHit prepared);
}
