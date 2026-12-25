using System.Collections.Immutable;
using Memoria.FF7.Runtime;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverGuestHostActions
{
    private ImmutableArray<Ff7BattleGuestCompositeContact> preparedComposite = [];

    public Ff7BattleGuestCompositeAction? DescribeCompositeAction(ushort ability)
    {
        if (IsTargetOperation(ability))
        {
            return null;
        }
        BattleNativeAction original = NativeAbility(ability);
        Ff7BattleGuestCompositeTargetPolicy policy = (original.TargetFlags.GetValueOrDefault() & 2) != 0 ? Ff7BattleGuestCompositeTargetPolicy.RandomSelected : Ff7BattleGuestCompositeTargetPolicy.Selected;
        return new([new(DescribeMagic(ability), original.HitCount, policy)]);
    }

    public bool UsesLiveOrdinaryMagicTargets(ushort ability)
    {
        return !ProcessActive && !IsTargetOperation(ability) && kit.Spells.Any(action => action.ActionId == ability && action.HitCount == 1 && action.AttackType is not (5 or 6) && action.TargetFlags is byte flags && (flags & 3) == 0);
    }

    public bool CanPrepareConfirmedComposite(ushort ability)
    {
        return CanScheduleCompositeProbe() && attack.Visual is not null && !IsTargetOperation(ability) && !IsDrawCast(ability) &&
            ReadOriginAbilities().SingleOrDefault(choice => choice.Key == ability) is { RuleUnsupportedReason: null, NativeAction: { PresentationOnly: false } action } &&
            CrossoverBattleAbilityRules.UnsupportedReason(action) is null && TargetingUnsupportedReason(action) is null;
    }

    private bool CanScheduleCompositeProbe()
    {
        return capabilityPreparation is not null && selectedContinuation is null && !roster.Guests.Any(guest => encounter.GuestAt(guest.HostSlot)?.ProcessActive == true);
    }

    public IFf7BattleGuestPreparationTransaction BeginCompositePreparation(ushort ability) => new SourcePreparation(this);

    public Task<string?>? PrepareCompositeUnsupportedReasonAsync(Ff7BattleGuestCompositeAction action, IReadOnlyList<Ff7BattleGuestCompositeContact> contacts)
    {
        if (!CanScheduleCompositeProbe() || preparedSearch is not null)
        {
            return null;
        }
        if (contacts.Count == 0 || contacts.Where((contact, index) => contact.Ordinal != index || contact.HitDescription.PreparedContact is null).Any())
        {
            return Task.FromResult<string?>("The native process requires an ordered, prepared contact stream.");
        }
        if (attack.Visual is not { } visual)
        {
            return Task.FromResult<string?>("The original caster model is not ready.");
        }
        try
        {
            BattleNativeAction original = NativeAbility(contacts[0].HitDescription.PreparedContact!.Invocation.GuestAbility);
            foreach (Ff7BattleGuestCompositeContact contact in contacts)
            {
                if (SourceStatusTargetUnsupportedReason(original, contact.HitDescription.PreparedContact!.Invocation.TargetSlot) is { } unsupported)
                {
                    return Task.FromResult<string?>(unsupported);
                }
            }
            if (UsesOrdinaryPresentationBridge(original))
            {
                return Task.FromResult<string?>(null);
            }
            (ImmutableArray<CrossoverNativeMagicTarget> targets, ImmutableArray<CrossoverNativeMagicTarget> stream) = ReadCompositePresentationContacts(contacts, original);
            return ScheduleDispatchProbe(original, visual.Model, targets, stream);
        }
        catch (Exception error) when (IsProbeFailure(error))
        {
            return Task.FromResult<string?>(error.Message);
        }
    }

    public string? PrepareCompositeUnsupportedReason(Ff7BattleGuestCompositeAction action, IReadOnlyList<Ff7BattleGuestCompositeContact> contacts)
    {
        if (contacts.Count == 0 || contacts.Where((contact, index) => contact.Ordinal != index || contact.HitDescription.PreparedContact is null).Any())
        {
            return "The native process requires an ordered, prepared contact stream.";
        }
        if (attack.Visual is not { } visual)
        {
            return "The original caster model is not ready.";
        }
        try
        {
            Ff7BattleGuestInvocation invocation = contacts[0].HitDescription.PreparedContact!.Invocation;
            BattleNativeAction original = NativeAbility(invocation.GuestAbility);
            foreach (Ff7BattleGuestCompositeContact contact in contacts)
            {
                if (SourceStatusTargetUnsupportedReason(original, contact.HitDescription.PreparedContact!.Invocation.TargetSlot) is { } unsupported)
                {
                    return unsupported;
                }
            }
            if (UsesOrdinaryPresentationBridge(original))
            {
                return null;
            }
            CrossoverGunbladeHostPlacement placement = new(Ff7BattlePosition.FromVector(host.VisualPlacement(ActorSlot).Position), host.VisualPlacement(ActorSlot).Yaw);
            CrossoverNativeMagicPresentationState state = BeginCompositePresentation(visual.Model, invocation, original, contacts, placement);
            return fireProgram.TryPreflight(state, () => ReadAbilityAnchor(placement, state.HostTarget), () => ReadAbilityTransform(placement, state.HostTarget), CrossoverNativeSpriteRenderer.Camera(host.RenderCameraOutput, placement.Matrix), null, out string? reason,
                readGroupForeign: readForeignGeometry is null && state.BoundTargets.Any(target => encounter.GuestAt(target.HostSlot) is null) ? null : slot => ReadAbilityForeign(placement, slot)) ? null : reason;
        }
        catch (Exception error) when (error is NotSupportedException or InvalidDataException or InvalidOperationException or ArgumentException or OverflowException)
        {
            return error.Message;
        }
    }

    public void PrepareComposite(Ff7BattleGuestCompositeAction action, IReadOnlyList<Ff7BattleGuestCompositeContact> contacts)
    {
        if (prepared is not null || !preparedComposite.IsEmpty || !preparedGroup.IsEmpty || Invocation is not null || contacts.Count == 0)
        {
            throw new InvalidOperationException("The native process already owns a prepared invocation.");
        }
        preparedComposite = contacts.ToImmutableArray();
        prepared = preparedComposite[0].HitDescription;
    }

    private CrossoverNativeMagicPresentationState BeginCompositePresentation(NativeBattleGraphicsModel source, Ff7BattleGuestInvocation invocation, BattleNativeAction original, IReadOnlyList<Ff7BattleGuestCompositeContact> contacts, CrossoverGunbladeHostPlacement placement)
    {
        (ImmutableArray<CrossoverNativeMagicTarget> targets, ImmutableArray<CrossoverNativeMagicTarget> stream) = ReadCompositePresentationContacts(contacts, original);
        return fireProgram.Begin(source, stream[0].HostSlot, preparedSearch?.Crt ?? encounter.CrtRandom, stream[0].Contact, original, encounter.GlobalRandom, CreateArena(placement), RetainedProcessOwner(original), ProcessParticipantBindings, RetainedProcessState(original), sourceTextures: selectedContinuation?.Source.Effect.Frame.Memory.Textures, sourceMemory: selectedContinuation?.Source.Effect.Frame.Memory, targets: targets, contacts: stream, hostCameraPose: CrossoverBattleCamera.CaptureSummonPose(original, host.RenderCameraOutput, placement), sourceLimitFamily: RetainedCastFamily(original));
    }

    private (ImmutableArray<CrossoverNativeMagicTarget> Targets, ImmutableArray<CrossoverNativeMagicTarget> Stream) ReadCompositePresentationContacts(IReadOnlyList<Ff7BattleGuestCompositeContact> contacts, BattleNativeAction original)
    {
        int[] slots = contacts.Select(contact => contact.HitDescription.PreparedContact!.Invocation.TargetSlot).Distinct().Order().ToArray();
        ImmutableArray<CrossoverNativeMagicTarget> targets = BindPresentationTargets(slots, (slot, index) => NativeContact(contacts.First(contact => contact.HitDescription.PreparedContact!.Invocation.TargetSlot == slot), index));
        ImmutableArray<CrossoverNativeMagicTarget> stream = contacts.Select(contact =>
        {
            int slot = contact.HitDescription.PreparedContact!.Invocation.TargetSlot;
            BattleModelOwner owner = targets.Single(target => target.HostSlot == slot).Contact.Recipient;
            return new CrossoverNativeMagicTarget(slot, NativeContact(contact, owner));
        }).ToImmutableArray();
        return (targets, stream);

        NativeBattleContactHalf NativeContact(Ff7BattleGuestCompositeContact contact, BattleModelOwner owner)
        {
            Ff7BattleGuestPreparedContact preparedContact = contact.HitDescription.PreparedContact!;
            if (contact.HitDescription.Attack.GuestSupportEject && !preparedContact.Receipt.Damage.Missed)
            {
                return NativeBattleContactHalf.FromScratch(owner, 3, 9, 0, 1, 0, 0);
            }
            return PreparedPresentationContact(original, preparedContact, owner);
        }
    }

    private void ReplaceBoostedGuardianContacts(ImmutableArray<Ff7BattleGuestCompositeContact> contacts)
    {
        if (fire is not { Presentation: { Action: { SplitOnDefeat: true } action, Effect: { } effect } } current)
        {
            throw new InvalidDataException("The boosted Guardian Force lost its active presentation.");
        }
        (ImmutableArray<CrossoverNativeMagicTarget> targets, ImmutableArray<CrossoverNativeMagicTarget> stream) = ReadCompositePresentationContacts(contacts, action);
        effect.ReplaceHostedContacts(stream.Select(target => new NativeBattleContactPacket(target.Contact, null)));
        fire = current with
        {
            Prepared = contacts[0].HitDescription,
            CompositePrepared = contacts,
            Presentation = current.Presentation with { Contact = stream[0].Contact, Targets = targets, Contacts = stream }
        };
    }

    private sealed class SourcePreparation : IFf7BattleGuestDeferredPreparationTransaction
    {
        private readonly CrossoverGuestHostActions owner;
        private readonly NativeCharacterVitals originalWorking;
        private readonly NativeCharacterVitals working;
        private readonly CrossoverDrawCastReceipt? draw;
        private NativeCharacterVitals? stagedWorking;
        private CrossoverDrawCastReceipt? stagedDraw;
        private bool suspended;
        private bool committed;

        public SourcePreparation(CrossoverGuestHostActions owner)
        {
            this.owner = owner;
            originalWorking = owner.encounter.Working;
            working = originalWorking.DeepCopy();
            draw = owner.preparedDrawCast;
        }

        public void Commit() => committed = true;

        public bool CanResume => suspended && ReferenceEquals(originalWorking, owner.encounter.Working) && owner.preparedDrawCast == draw;

        public void Suspend()
        {
            stagedWorking = owner.encounter.Working;
            stagedDraw = owner.preparedDrawCast;
            owner.encounter.Working = originalWorking;
            owner.preparedDrawCast = draw;
            owner.preparedSearch = null;
            suspended = true;
        }

        public void Resume()
        {
            if (!CanResume || stagedWorking is not { } prepared)
            {
                throw new InvalidOperationException("The original guest source changed while its prepared action was being checked.");
            }
            owner.encounter.Working = prepared;
            owner.preparedDrawCast = stagedDraw;
            stagedWorking = null;
            stagedDraw = null;
            suspended = false;
        }

        public void Dispose()
        {
            if (committed || suspended)
            {
                return;
            }
            owner.encounter.Working = working;
            owner.preparedDrawCast = draw;
            owner.preparedSearch = null;
            owner.prepared = null;
            owner.preparedComposite = [];
            owner.preparedGroup = [];
        }
    }
}
