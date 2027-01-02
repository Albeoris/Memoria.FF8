using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace Memoria.FF8.Runtime;

/// <summary>Accepted host facts, independent of effect working memory and persistence snapshots.</summary>
public sealed record BattleLiveObservation
{
    public int? EncounterId { get; init; }
    public bool NativeEntry { get; init; }
    public BattleOutcome? DebugOutcome { get; init; }
    public byte? NativeResult { get; init; }
    public NativeExamTimerState? Timer { get; init; }
    public NativeVibrationProcessState? Vibration { get; init; }
    public NativeGlobalSoundProcess? Sound { get; init; }
    public NativeBattleMusicProcessState? Music { get; init; }
    public ImmutableArray<BattleEnemyDefeat> EnemyDefeats { get; init; } = [];
    public ImmutableArray<BattleOriginalStockDrawOperation> StockDraws { get; init; } = [];
    public ImmutableArray<BattleLiveMaximumHp> MaximumHitPoints { get; init; } = [];
    public NativeCharacterVitals? Vitals { get; init; }
    public NativeCardInventory? Cards { get; init; }
    public ImmutableArray<NativeItemStock> Items { get; init; } = [];
    public ImmutableArray<BattleGuardianForceVital> GuardianForces { get; init; } = [];
    public bool OmegaProof { get; init; }

    internal BattleLiveObservation DetachMutableValues()
    {
        return this with { Timer = Timer is { } timer ? timer with { Alternatives = timer.Alternatives.ToArray() } : null, Vitals = Vitals?.DeepCopy(), Cards = Cards?.DeepCopy() };
    }

    internal static BattleLiveObservation FromSnapshot(BattleSnapshot snapshot)
    {
        int recordCount = snapshot.Definition.MagicVitals?.Records.Length ?? NativeCharacterVitals.NativeRecordCount;
        BattleLiveMaximumHp Observe(BattleCombatantSnapshot actor)
        {
            BattleCombatantDefinition? source = snapshot.Definition.Combatants.SingleOrDefault(candidate => candidate.Id == actor.Id)
                ?? snapshot.Definition.PartyReplacementCandidates.Values.SingleOrDefault(candidate => candidate.Id == actor.Id);
            bool transformed = snapshot.GuardianForms?.Forms.Any(form => form.ActorId == actor.Id && (form.Phase is BattleGuardianFormPhase.Active or BattleGuardianFormPhase.Finishing)) == true;
            return MaximumHp(actor.Id, actor.NativeParticipant, source, recordCount, transformed);
        }
        return new()
        {
            EncounterId = snapshot.Definition.EncounterId,
            NativeEntry = snapshot.Definition.NativeEntry is not null,
            DebugOutcome = snapshot.DebugOutcome,
            NativeResult = snapshot.Definition.NativeEntry is null ? null : BattleSession.ReadNativeResult(snapshot.Outcome),
            Timer = snapshot.NativeExamTimer,
            Vibration = snapshot.NativeVibrationProcess,
            Sound = snapshot.NativeGlobalSoundProcess,
            Music = snapshot.NativeMusicProcess,
            EnemyDefeats = [.. snapshot.EnemyDefeats],
            StockDraws = [.. snapshot.OriginalStockDrawOperations ?? []],
            MaximumHitPoints = [.. snapshot.Combatants.Select(Observe)],
            Vitals = snapshot.MagicVitals?.DeepCopy(),
            Cards = snapshot.NativeCards?.DeepCopy(),
            Items = [.. snapshot.NativeItemInventory ?? []],
            GuardianForces = [.. snapshot.GuardianForces],
            OmegaProof = snapshot.NativeScriptState?.UnlockedTutorials.Contains(127) == true
        };
    }

    private static BattleLiveMaximumHp MaximumHp(string id, NativeBattleParticipantSnapshot? participant, BattleCombatantDefinition? definition, int recordCount, bool transformed)
    {
        bool maximum = participant is { Active: true, Suspended: false, MaximumHitPoints: 9999 } && !transformed && definition is { IsPlayer: true, NativePlayerStatRules: not null };
        bool admittedAlly = definition is { IsPlayer: true };
        return MaximumHp(id, definition?.MagicRecordId, maximum, admittedAlly, recordCount);
    }

    internal static BattleLiveMaximumHp MaximumHp(string id, int? recordId, bool maximum, bool admittedAlly, int recordCount)
    {
        return new(id, recordId, maximum, maximum && admittedAlly && recordId is int row && (uint)row < recordCount);
    }
}

public sealed record BattleLiveMaximumHp(string Id, int? MagicRecordId, bool Maximum, bool Eligible);

public sealed partial class BattleSession
{
    /// <summary>Observes bounded host facts without capturing effect, task, staging or render storage.</summary>
    public BattleLiveObservation ObserveLiveState() => ReadLiveState(detachInventory: true);

    // The battle owns these inventory versions. Mutations publish new versions, as in its private battle forks.
    internal BattleLiveObservation ObserveLiveStateForPublication(BattleLiveObservation? previous = null) => ReadLiveState(detachInventory: false, previous);

    internal bool MatchesLivePublication(BattleLiveObservation accepted)
    {
        NativeExamTimerState? timer = NativeExamTimer;
        if (accepted.EncounterId != definition.EncounterId || accepted.NativeEntry != (definition.NativeEntry is not null) || accepted.DebugOutcome != DebugOutcome || accepted.NativeResult != NativeResult ||
            (timer is null ? accepted.Timer is not null : accepted.Timer is not { } previousTimer || !timer.HasSameSnapshot(previousTimer)) ||
            !ReferenceEquals(accepted.Vibration, NativeVibrationProcess) || !ReferenceEquals(accepted.Sound, NativeGlobalSoundProcess) || !ReferenceEquals(accepted.Music, NativeMusicProcess) ||
            !ReferenceEquals(accepted.Vitals, magicVitals) || !ReferenceEquals(accepted.Cards, nativeCards) || accepted.OmegaProof != nativeScriptState.UnlockedTutorials.Contains(127) ||
            !accepted.EnemyDefeats.AsSpan().SequenceEqual(CollectionsMarshal.AsSpan(enemyDefeats)) || !accepted.StockDraws.AsSpan().SequenceEqual(CollectionsMarshal.AsSpan(originalStockDrawOperations)) ||
            !accepted.Items.AsSpan().SequenceEqual(nativeItems))
        {
            return false;
        }
        return MatchesMaximumHitPoints(accepted.MaximumHitPoints) && MatchesGuardianForces(accepted.GuardianForces);
    }

    private bool MatchesMaximumHitPoints(ImmutableArray<BattleLiveMaximumHp> previous)
    {
        if (previous.Length != combatants.Count)
        {
            return false;
        }
        for (int index = 0; index < combatants.Count; index++)
        {
            BattleCombatant actor = combatants[index];
            BattleLiveMaximumHp remembered = previous[index];
            (bool maximum, bool eligible) = ReadMaximumHitPointEligibility(actor);
            if (remembered.Id != actor.Id || remembered.MagicRecordId != actor.MagicRecordId || remembered.Maximum != maximum || remembered.Eligible != eligible)
            {
                return false;
            }
        }
        return true;
    }

    private bool MatchesGuardianForces(ImmutableArray<BattleGuardianForceVital> previous)
    {
        if (previous.Length != guardianForces.Count)
        {
            return false;
        }
        foreach (BattleGuardianForceVital force in previous)
        {
            if (!guardianForces.TryGetValue(force.Id, out BattleGuardianForceVital? current) || force != current)
            {
                return false;
            }
        }
        return true;
    }

    private static ImmutableArray<T> PublishRows<T>(ReadOnlySpan<T> values, ImmutableArray<T> previous) where T : IEquatable<T>
    {
        return !previous.IsDefault && previous.AsSpan().SequenceEqual(values) ? previous : [.. values];
    }

    private BattleLiveObservation ReadLiveState(bool detachInventory, BattleLiveObservation? previous = null)
    {
        return new()
        {
            EncounterId = definition.EncounterId,
            NativeEntry = definition.NativeEntry is not null,
            DebugOutcome = DebugOutcome,
            NativeResult = NativeResult,
            Timer = NativeExamTimer is { } timer ? timer with { Alternatives = timer.Alternatives.ToArray() } : null,
            Vibration = NativeVibrationProcess,
            Sound = NativeGlobalSoundProcess,
            Music = NativeMusicProcess,
            EnemyDefeats = PublishRows(CollectionsMarshal.AsSpan(enemyDefeats), previous?.EnemyDefeats ?? default),
            StockDraws = PublishRows(CollectionsMarshal.AsSpan(originalStockDrawOperations), previous?.StockDraws ?? default),
            MaximumHitPoints = previous is not null && MatchesMaximumHitPoints(previous.MaximumHitPoints) ? previous.MaximumHitPoints : [.. combatants.Select(ObserveMaximumHitPoints)],
            Vitals = detachInventory ? magicVitals?.DeepCopy() : magicVitals,
            Cards = detachInventory ? nativeCards?.DeepCopy() : nativeCards,
            Items = PublishRows(nativeItems, previous?.Items ?? default),
            GuardianForces = previous is not null && MatchesGuardianForces(previous.GuardianForces) ? previous.GuardianForces : [.. GuardianForces],
            OmegaProof = nativeScriptState.UnlockedTutorials.Contains(127)
        };
    }

    private BattleLiveMaximumHp ObserveMaximumHitPoints(BattleCombatant actor)
    {
        (bool maximum, bool eligible) = ReadMaximumHitPointEligibility(actor);
        return new(actor.Id, actor.MagicRecordId, maximum, eligible);
    }

    private (bool Maximum, bool Eligible) ReadMaximumHitPointEligibility(BattleCombatant actor)
    {
        bool maximum = actor.IsActive && !actor.Suspended && actor.IsPlayer && actor.NativePlayerStatRules is not null && actor.GuardianFormVitals is null && actor.MaximumHp == 9999;
        int recordCount = definition.MagicVitals?.Records.Length ?? NativeCharacterVitals.NativeRecordCount;
        return (maximum, maximum && actor.Slot is { Side: BattleSide.Allies } && actor.MagicRecordId is int row && (uint)row < recordCount);
    }

    public byte EntrySeed => definition.NativeSeed;
    public ushort EntryFlags => definition.NativeFlags;
    public int? EntryStageId => definition.StageId;
    public long? EntryClockCalls => definition.NativeExamTimerAtEntry?.ClockCalls;
}
