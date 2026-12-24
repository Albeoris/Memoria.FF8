using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleVictoryModelSection(byte Model, byte Section);

public sealed record NativeBattleGraphicsRules(string ExecutableSha256, ImmutableArray<sbyte> SavedStatusMap, ImmutableArray<sbyte> BattleStatusMap)
{
    public ImmutableArray<NativeBattleVictoryModelSection>? VictoryModelSections { get; init; }
    public uint? UiPublicationDuration { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ShowStatusDuringEffects { get; init; }
    public NativeBattleSummonColors? SummonColors { get; init; }
    public NativeBattleShadowSource? ShadowSource { get; init; }
    public ImmutableArray<uint>? ActorSounds1120 { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NativeBattleStatusIconResources? StatusIcons { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NativeBattleStageMotion? StageMotion { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? PresentationHostRate { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NativeGunbladeTriggerProfile? GunbladeTriggers { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<NativeBattleStatusBarrier> StatusBarriers { get; init; }

    public NativeBattleGraphicsRules WithStatusBarriers(ImmutableArray<NativeBattleStatusBarrier> barriers)
    {
        if (barriers.IsDefaultOrEmpty)
        {
            return this;
        }
        var map = BattleStatusMap.ToBuilder();
        HashSet<byte> statuses = [];
        HashSet<byte> impactResources = [];
        foreach (NativeBattleStatusBarrier barrier in barriers)
        {
            barrier.Validate();
            sbyte bit = (sbyte)barrier.ModelStatusBit;
            if (!statuses.Add(barrier.BattleStatusBit) || !impactResources.Add(barrier.ImpactResource) ||
                SavedStatusMap.Contains(bit) || map.Where((value, index) => index != barrier.BattleStatusBit).Contains(bit) ||
                map[barrier.BattleStatusBit] >= 0 && map[barrier.BattleStatusBit] != bit)
            {
                throw new InvalidDataException("A battle status barrier conflicts with an existing status or impact visual.");
            }
            map[barrier.BattleStatusBit] = bit;
        }
        return this with { BattleStatusMap = map.ToImmutable(), StatusBarriers = barriers };
    }

    public void Validate()
    {
        StatusIcons?.Validate();
        StageMotion?.Validate();
        if (PresentationHostRate is not (null or 30))
        {
            throw new InvalidDataException("The selected battle presentation host rate must be 30 Hz.");
        }
        if (VictoryModelSections is { } victory && (victory.IsDefault || victory.Length != 6 || victory.Any(row => row is null || row.Model >= 16 || row.Section is < 2 or > 7) || victory.Select(row => row.Model).Distinct().Count() != 6))
        {
            throw new InvalidDataException("Native503040 requires its six authenticated model/section BYTE pairs.");
        }
        if (ActorSounds1120 is { } sounds && (!NativeBattleActorSounds.IsValid(sounds)))
        {
            throw new InvalidDataException("Native5015A0 requires seven sound IDs for each supported actor identity.");
        }
        if ((ExecutableSha256 != NativeFieldRuntimeProfile.FF8EnExecutableHash && ExecutableSha256 != NativeFieldRuntimeProfile.RemasteredEnImageHash) || SavedStatusMap.IsDefault || SavedStatusMap.Length != 16 || BattleStatusMap.IsDefault || BattleStatusMap.Length != 32 || SavedStatusMap.Concat(BattleStatusMap).Any(value => value is < -1 or > 31))
        {
            throw new InvalidDataException("Native graphics status projection requires the authenticated16/32-byte executable maps.");
        }
    }

    public uint RefreshPresentationStatus50A070(uint previous, ushort saved, uint battle)
    {
        return (previous & 0x1800000) | Project(saved, battle);
    }

    public uint Project(ushort saved, uint battle)
    {
        Validate();
        uint result = 0;
        for (int bit = 0; bit < 16; bit++)
        {
            if ((saved & (1 << bit)) != 0 && SavedStatusMap[bit] >= 0)
            {
                result |= 1u << SavedStatusMap[bit];
            }
        }
        for (int bit = 0; bit < 32; bit++)
        {
            if ((battle & (1u << bit)) != 0 && BattleStatusMap[bit] >= 0)
            {
                result |= 1u << BattleStatusMap[bit];
            }
        }
        return result;
    }
}
