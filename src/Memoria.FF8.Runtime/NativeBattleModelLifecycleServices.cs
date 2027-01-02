using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

internal sealed record NativeBattleModelActorFacts(string ActorId, bool IsParty, int OriginalModelId, short DoomTimer, short PetrifyTimer)
{
    internal bool UsesWeaponTrigger { get; init; }
    internal IReadOnlyList<string>? EnemyMessages { get; init; }
    internal uint? RawBattleStatuses { get; init; }
    internal int? CurrentHp { get; init; }
    internal int? MaximumHp { get; init; }
    internal byte? Information246 { get; init; }
    internal ushort InnateSavedStatuses { get; init; }
    internal ushort SavedStatus { get; init; }
    internal ushort? PresentationSavedStatus { get; init; }
    internal uint? PresentationBattleStatus { get; init; }
    internal bool PendingAllocationStatistics { get; init; }
}

internal sealed record HostedNativeAllocationFrame(BattleEnemyActorModel Owner, byte SceneSlot, bool Hidden);
internal sealed record HostedShotFrameOwner(BattleModelOwner Owner, string ActorId, long ActionToken, uint Callback, BattleNativeShotPhase? Phase, BattleNativeShotState? State = null);
internal sealed record NativeBattleShotWidgetFacts(BattleModelOwner Owner, string ActorId, BattleNativeShotState State);
internal sealed record NativeBattleShotWidgetUpdated(NativeBattleShotWidgetFacts Facts, NativeBattleShotWidgetStep Step) : NativeBattlePresentationReceipt;
internal enum NativeBattleContactOrigin
{
    Ordinary,
    SourceModelSequence,
    BombGlowDirector
}
internal readonly record struct NativeBattleModelSequenceContact(BattleActionHeaderReference Header, BattleModelOwner HeaderSource, BattleModelOwner Owner, BattleModelOwner? ReflectedCaster = null)
{
    internal bool OwnsContacts(ImmutableArray<NativeBattleContactPacket> contacts)
    {
        BattleModelOwner model = Owner;
        return model == HeaderSource || model == ReflectedCaster || contacts.Any(packet =>
            model == packet.Primary.Recipient || model == packet.Primary.CoverSource ||
            model == packet.Secondary?.Recipient || model == packet.Secondary?.CoverSource);
    }
}

internal abstract record NativeBattlePresentationReceipt;
internal sealed record NativeBattlePresentationContactReceived(NativeBattleContactPacket Packet, HostedRenzokukenContact? Renzokuken = null, BattlePresentationProcess.HostedPresentationInvocation? Invocation = null, bool PrimaryPopupReached = true) : NativeBattlePresentationReceipt;
internal sealed record NativeBattlePresentationCompletionRequested(long Token, uint Callback, BattleModelOwner Owner, string ActorId) : NativeBattlePresentationReceipt;
internal sealed record NativeBattlePresentationSoundCommitted(NativeBattleModuleSound Sound, string? ActorId, NativeBattleSequenceSound? Sequence) : NativeBattlePresentationReceipt;
internal sealed record NativeBattlePresentationStopAllSoundsRequested(string Message) : NativeBattlePresentationReceipt;
internal sealed record NativeBattlePresentationFileAudioRequested(NativeBattleFileAudioRequest Request) : NativeBattlePresentationReceipt;
internal sealed record NativeBattlePresentationMusicCommandCommitted(NativeBattleMusicCommandReceipt Command) : NativeBattlePresentationReceipt;
internal sealed record NativeBattlePresentationHostEvent(BattleEvent Event) : NativeBattlePresentationReceipt;
internal sealed record NativeBattlePresentationDescriptorText(BattleEvent Message) : NativeBattlePresentationReceipt;
internal abstract record NativeBattleModelLifecycleReceipt(BattleModelOwner Owner, string ActorId) : NativeBattlePresentationReceipt;
internal sealed record NativeBattleAllocationStatisticsRequested(BattleEnemyActorModel Model, byte SceneSlot) : NativeBattleModelLifecycleReceipt(Model, Model.Actor.ActorId);
internal sealed record NativeBattleAllocationGateReached : NativeBattlePresentationReceipt;
internal sealed record NativeBattleModelParticipantReleased(BattleModelOwner Owner, string ActorId) : NativeBattleModelLifecycleReceipt(Owner, ActorId);
internal sealed record NativeBattleModelParticipantActivated(BattleModelOwner Owner, string ActorId) : NativeBattleModelLifecycleReceipt(Owner, ActorId)
{
    internal NativeBattleModelSlot? OriginalSlot { get; init; }
}
internal sealed record NativeBattleModelParticipantSuspended(BattleModelOwner Owner, string ActorId, byte Sequence) : NativeBattleModelLifecycleReceipt(Owner, ActorId)
{
    internal NativeBattleActionHeaderSlot? ActiveHeader { get; init; }
}
internal sealed record NativeBattleModelTextPublished(BattleModelOwner Owner, string ActorId, string Text, int Value, BattleTextIdentity? TextIdentity) : NativeBattleModelLifecycleReceipt(Owner, ActorId);
internal sealed record NativeBattleModelTurnAdvanceStopRequested(BattleModelOwner Owner, string ActorId) : NativeBattleModelLifecycleReceipt(Owner, ActorId);
internal sealed record NativeBattleShotReadinessReached(HostedShotFrameOwner Shot) : NativeBattleModelLifecycleReceipt(Shot.Owner, Shot.ActorId);
internal sealed record NativeBattleModelTriggerRegistered(BattleModelOwner Owner, string ActorId, NativeBattleTriggerWidget Widget) : NativeBattleModelLifecycleReceipt(Owner, ActorId);
internal sealed record NativeBattleGuardianFormLanded(BattlePresentationProcess.HostedGuardianFormVisualOwner Form) : NativeBattleModelLifecycleReceipt(Form.Actor, Form.ActorId);

internal sealed class NativeBattleModelLifecycleServices(ImmutableDictionary<BattleModelOwner, NativeBattleModelActorFacts> facts)
{
    private readonly record struct ModelSequenceDelivery(NativeBattleModelSequenceContact Producer, NativeBattleContactPacket Packet, bool Shared = false);

    private readonly ImmutableArray<NativeBattlePresentationReceipt>.Builder receipts = ImmutableArray.CreateBuilder<NativeBattlePresentationReceipt>();
    private NativeBattleContactPacket? bombDirectorContact;
    private Dictionary<(BattleActionHeaderReference, BattleContactOccurrence), ModelSequenceDelivery>? modelSequenceContacts;

    internal ImmutableDictionary<BattleModelOwner, NativeBattleModelActorFacts> Facts { get; } = facts ?? throw new ArgumentNullException(nameof(facts));
    internal HostedNativeAllocationFrame? Allocation { get; init; }
    internal BattlePresentationProcess.HostedGuardianFormFrameFacts? GuardianForm { get; init; }
    internal ImmutableDictionary<string, float>? ActorOpacities { get; init; }
    internal HostedShotFrameOwner? Shot { get; init; }
    internal HostedDuelFrameOwner? Duel { get; init; }
    internal HostedRenzokukenFrame? Renzokuken { get; init; }
    internal Func<BattleModelOwner, NativeBattleScanByteOwner>? ReadScanDescriptor { get; init; }
    internal Func<BattleModelOwner, int>? ReadScanLevel { get; init; }
    internal Func<BattleModelOwner, NativeBattleScanByteOwner>? ReadScanExtra { get; init; }

    internal ImmutableArray<NativeBattleModelLifecycleReceipt> ReadReceipts() => receipts.OfType<NativeBattleModelLifecycleReceipt>().ToImmutableArray();

    internal ImmutableArray<NativeBattlePresentationReceipt> ReadOrderedReceipts() => receipts.ToImmutable();

    internal void Emit(NativeBattleModelLifecycleReceipt receipt) => receipts.Add(receipt);
    internal void EmitPartyReplacement(NativeBattlePartyReplacementReached receipt) => receipts.Add(receipt);

    internal void EmitShotWidget(NativeBattleShotWidgetUpdated update) => receipts.Add(update);

    internal void EmitAllocationGate() => receipts.Add(new NativeBattleAllocationGateReached());

    internal void EmitContact(NativeBattleContactPacket packet, HostedRenzokukenContact? renzokuken = null, NativeBattleContactOrigin origin = NativeBattleContactOrigin.Ordinary, BattlePresentationProcess.HostedPresentationInvocation? invocation = null, NativeBattleModelSequenceContact? sequenceContact = null, bool primaryPopupReached = true)
    {
        // Bomb's director and the caster's AA both run the same physical contact in one frame.
        if (origin == NativeBattleContactOrigin.SourceModelSequence && packet.Occurrence is { } occurrence && occurrence == bombDirectorContact?.Occurrence && packet == bombDirectorContact)
        {
            bombDirectorContact = null;
            return;
        }
        if (origin == NativeBattleContactOrigin.BombGlowDirector)
        {
            bombDirectorContact = packet;
        }
        if (sequenceContact is { } sequence && packet.Occurrence is { } physical && SharesModelSequenceDelivery(sequence, physical, packet))
        {
            return;
        }
        receipts.Add(new NativeBattlePresentationContactReceived(packet, renzokuken, invocation, primaryPopupReached));
    }

    private bool SharesModelSequenceDelivery(NativeBattleModelSequenceContact producer, BattleContactOccurrence occurrence, NativeBattleContactPacket packet)
    {
        // AA traverses the active header in both models. Only the hosted receipt is shared.
        modelSequenceContacts ??= new();
        var key = (producer.Header, occurrence);
        if (!modelSequenceContacts.TryGetValue(key, out ModelSequenceDelivery first))
        {
            modelSequenceContacts.Add(key, new(producer, packet));
            return false;
        }
        if (first.Shared || first.Producer.Owner == producer.Owner || first.Producer.HeaderSource != producer.HeaderSource ||
            first.Producer.Owner != producer.HeaderSource && producer.Owner != producer.HeaderSource || first.Packet != packet)
        {
            return false;
        }
        modelSequenceContacts[key] = first with { Shared = true };
        return true;
    }

    internal void EmitCompletion(NativeBattlePresentationCompletionRequested request) => receipts.Add(request);
    internal void EmitSound(NativeBattleModuleSound sound, string? actorId, NativeBattleSequenceSound? sequence) => receipts.Add(new NativeBattlePresentationSoundCommitted(sound, actorId, sequence));
    internal void EmitStopAllSounds(string message) => receipts.Add(new NativeBattlePresentationStopAllSoundsRequested(message));
    internal void EmitHostEvent(BattleEvent message) => receipts.Add(new NativeBattlePresentationHostEvent(message));
    internal void EmitFileAudio(NativeBattleFileAudioRequest request) => receipts.Add(new NativeBattlePresentationFileAudioRequested(request));
    internal void EmitMusicCommand(NativeBattleMusicCommandReceipt command) => receipts.Add(new NativeBattlePresentationMusicCommandCommitted(command));
    internal void EmitDescriptorText(BattleEvent message) => receipts.Add(new NativeBattlePresentationDescriptorText(message));
    internal void EmitTerminal(NativeBattleTerminalEntered receipt) => receipts.Add(receipt);
    internal void EmitTerminal(NativeBattleTerminalFinished receipt) => receipts.Add(receipt);
    internal void EmitActionOutcomeEntry(NativeBattleActionOutcomeEntry receipt)
    {
        receipts.Add(receipt);
    }

    internal void Validate(BattleModelRoster roster, NativeBattleGraphicsState graphics)
    {
        ArgumentNullException.ThrowIfNull(roster);
        if (Facts.Count != roster.Count)
        {
            throw new InvalidDataException("Hosted model lifecycle requires actor facts for its complete planned roster.");
        }
        ValidateCurrentModels(roster, graphics);
    }

    internal void ValidateCurrentModels(BattleModelRoster roster, NativeBattleGraphicsState graphics)
    {
        ArgumentNullException.ThrowIfNull(roster);
        ArgumentNullException.ThrowIfNull(graphics);
        // The current frame can still carry receipts from a model retired by 102 earlier in that frame.
        foreach (BattleModelOwner owner in roster.Owners)
        {
            (string actorId, bool isParty) = owner switch
            {
                BattlePartyActorModel party => (party.Actor.ActorId, true),
                BattleEnemyActorModel enemy => (enemy.Actor.ActorId, false),
                _ => throw new InvalidDataException("A foreign model owner cannot supply hosted logical actor facts.")
            };
            if (!Facts.TryGetValue(owner, out NativeBattleModelActorFacts? fact) || fact is null || !StringComparer.Ordinal.Equals(fact.ActorId, actorId) || fact.IsParty != isParty)
            {
                throw new InvalidDataException("Hosted model lifecycle actor facts must match the planned model owner.");
            }
        }
        foreach (BattleModelOwner owner in graphics.ActorModels.Owners)
        {
            if (!roster.Contains(owner))
            {
                throw new InvalidDataException("Hosted model lifecycle graphics contains a model outside the planned roster.");
            }
        }
    }
}
