using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    public bool SubmitGuestItem(int slot, int targetSlot, ushort item)
    {
        if (targetSlot is < 0 or 3 or > 9 || GetGuestAttack(slot) is not IFf7BattleGuestItems { HasOriginItems: true } items || items.ItemStock(item) == 0)
        {
            return false;
        }
        ushort targets = (ushort)(1 << targetSlot);
        if (items.ItemTargetsGroup(item))
        {
            ushort group = GuestItemGroupSide(items, item, targets);
            targets = Mask(state.Actors.Where(actor => (group & 1 << actor.Actor.Slot) != 0 && GuestItemTarget(items, item, actor)));
            if ((targets & 1 << targetSlot) == 0)
            {
                return false;
            }
        }
        return SubmitGuestItemTargets(slot, targets, item, group: false);
    }

    private bool SubmitGuestItemTargets(int slot, ushort targets, ushort item, bool group)
    {
        if (Outcome != Ff7BattleOutcome.Fighting || GetGuestAttack(slot) is not IFf7BattleGuestItems { HasOriginItems: true } items || ReadyPlayer != slot || !CanAct(Actor(slot)) || items.ItemStock(item) <= 0 || targets == 0)
        {
            return false;
        }
        bool grouped = items.ItemTargetsGroup(item);
        if (grouped)
        {
            ushort side = GuestItemGroupSide(items, item, targets);
            ushort eligible = Mask(state.Actors.Where(actor => (side & 1 << actor.Actor.Slot) != 0 && GuestItemTarget(items, item, actor)));
            if (GetGuestAttack(slot) is not IFf7BattleGuestGroupMagic || targets != eligible)
            {
                return false;
            }
        }
        else if (group || !BitOperations.IsPow2(targets) || !state.Actors.Any(actor => targets == 1 << actor.Actor.Slot && GuestItemTarget(items, item, actor)))
        {
            return false;
        }
        int targetSlot = BitOperations.TrailingZeroCount(targets);
        Ff7BattleCommandQueueState queue = Ff7BattleCommandQueue.StageReady(state.Queue, slot, (byte)Ff7BattleCommand.Item, item, targets, groupTarget: grouped, guestAttack: true, guestAbility: item);
        items.ReserveItem(new(RequestId, Tick, slot, targetSlot, item));
        state = state with { Queue = queue };
        Replace(Actor(slot) with { AwaitingTurn = false });
        return true;
    }

    private static ushort GuestItemGroupSide(IFf7BattleGuestItems items, ushort item, ushort selected)
    {
        return items.ItemTargetsBothSides(item) ? (ushort)0x3F7 : (selected & 7) != 0 ? (ushort)7 : (ushort)0x3F0;
    }

    private void CancelGuestItem(Ff7BattleQueuedCommand command)
    {
        if (command is { GuestAttack: true, CommandId: (byte)Ff7BattleCommand.Item })
        {
            IFf7BattleGuestItems items = RequireGuestAttack(command) as IFf7BattleGuestItems ?? throw new InvalidDataException("The cancelled guest item lost its origin inventory owner.");
            if (command.GuestReaction == Ff7BattleGuestReaction.AutoPotion)
            {
                items.CompleteCancelledAutoPotion(command.GuestAbility);
            }
            else
            {
                items.CancelItem(BitOperations.TrailingZeroCount(command.TargetMask), command.GuestAbility);
            }
        }
    }

    private IEnumerable<Ff7BattleCommandOption> GuestItemOptions(IFf7BattleGuestItems items, bool autoPlay)
    {
        foreach (ushort item in items.ItemIds)
        {
            int stock = items.ItemStock(item);
            if (stock <= 0)
            {
                continue;
            }
            bool grouped = items.ItemTargetsGroup(item);
            ushort targets = Mask(state.Actors.Where(actor => GuestItemTarget(items, item, actor)));
            ushort pending = Mask(state.Actors.Where(actor => (!autoPlay || actor.Actor.Slot < 3) && items.IsItemTargetCapabilityPending(item, DescribeGuestTarget(actor.Actor.Slot)) && GuestItemTargetLifeIsLegal(items, item, actor)));
            if (autoPlay && (targets | pending) != 0)
            {
                Ff7BattleGuestItemEffect effect = items.DescribeItem(item);
                if (effect.ReviveDivisor == 0 && effect.HitPoints <= 0 && effect.MaximumHitPointFraction <= 0)
                {
                    continue;
                }
            }
            if ((targets | pending) != 0)
            {
                yield return new(Ff7BattleCommand.Item, item, targets, !grouped, ((targets | pending) & 7) == 0, stock) { CandidateTargets = (ushort)(targets | pending), CapabilityPending = targets == 0, AllTargets = items.ItemTargetsBothSides(item) };
            }
            else
            {
                yield return new(Ff7BattleCommand.Item, item, 0, true, false, stock) { UnsupportedReason = items.ItemUnsupportedReason(item) ?? "No supported target is available for this item." };
            }
        }
    }

    private bool GuestItemTarget(IFf7BattleGuestItems items, ushort item, Ff7BattleActorState target)
    {
        return items.SupportsItem(item, DescribeGuestTarget(target.Actor.Slot)) && GuestItemTargetLifeIsLegal(items, item, target);
    }

    private bool GuestItemTargetLifeIsLegal(IFf7BattleGuestItems items, ushort item, Ff7BattleActorState target)
    {
        Ff7BattleGuestItemEffect effect = items.DescribeItem(item);
        bool revive = effect.ReviveDivisor != 0;
        bool knockedOut = target.Actor.HitPoints == 0 || (target.Actor.Statuses & Ff7NativeBattleActionResolver.Death) != 0;
        bool zombie = Ff7OriginSavedStatusRules.IsZombie(GetOriginSavedStatuses(target.Actor.Slot));
        bool legalLifeState = revive ? knockedOut && target.Actor.Slot < 3 || !knockedOut && zombie : Ff7GuestBattleStatuses.IsLivingTarget(target.Actor, (effect.RemoveStatuses & 0x4000) != 0);
        return legalLifeState && ((target.Actor.Conditions & 8) != 0 || revive && knockedOut && target.Actor.Slot < 3);
    }

    private void DispatchGuestItem(Ff7BattleQueuedCommand command, IFf7BattleGuestAttack guest, IFf7BattleGuestItems items, Ff7BattleGuestInvocation invocation)
    {
        ushort item = command.GuestAbility;
        bool grouped = command.GroupTarget;
        ushort targets = grouped ? GuestItemGroupSide(items, item, command.TargetMask) : command.TargetMask;
        Ff7BattleActorState[] selected = state.Actors.Where(actor => (targets & 1 << actor.Actor.Slot) != 0).OrderBy(actor => actor.Actor.Slot).ToArray();
        bool Pending() => selected.Any(actor => IsGuestTargetCapabilityPending(command.ActorSlot, Ff7BattleCommand.Item, item, actor.Actor.Slot));
        void Retry() => DispatchGuestItem(command, guest, items, GuestInvocation(command, Tick));
        if (CanAct(Actor(command.ActorSlot)) && Pending())
        {
            foreach (Ff7BattleActorState candidate in selected)
            {
                PrioritizeGuestTargetCapability(command.ActorSlot, Ff7BattleCommand.Item, item, candidate.Actor.Slot);
            }
            deferredGuestTarget = new(Pending, Retry, () => CancelGuestItem(command));
            return;
        }
        Ff7BattleActorState[] recipients = selected.Where(target => GuestItemTarget(items, item, target)).ToArray();
        if (!CanAct(Actor(command.ActorSlot)) || recipients.Length == 0)
        {
            CancelGuestItem(command);
            if (command.GuestReaction is null)
            {
                FinishTurn(command.ActorSlot);
            }
            return;
        }
        Ff7BattleGuestItemEffect effect = items.DescribeItem(item);
        Ff7BattleActionVitals sourceVitals = BattleContactVitals(Actor(invocation.ActorSlot));
        Ff7BattleRng? candidateRandom = effect.OffensiveContact is null && effect.SourceRecoveryRolls == 0 ? null : new(kernel[2].Data.Span, random.Capture());
        Ff7BattleGuestPhysicalHit[] contacts = recipients.Select(PrepareContact).ToArray();
        Ff7BattleGuestPhysicalHit hit = contacts[0];
        if (grouped)
        {
            IFf7BattleGuestGroupMagic groupOwner = guest as IFf7BattleGuestGroupMagic ?? throw new InvalidDataException("A grouped origin Item requires a presentation contact group.");
            Finish(groupOwner.PrepareGroupUnsupportedReason(contacts));
            return;
        }
        if (items.PrepareItemUnsupportedReasonAsync(hit) is { } proof)
        {
            void FinishPreparedProof(string? reason)
            {
                if (reason is not null)
                {
                    items.PublishItemPreparationRefusal(hit, reason);
                }
                Finish(reason);
            }
            if (proof.IsCompletedSuccessfully)
            {
                FinishPreparedProof(proof.Result);
            }
            else
            {
                deferredGuestDispatch = new(proof, FinishPreparedProof, null, (Ff7BattleActorState[])state.Actors.Clone(), random.Capture(), Retry, () => CancelGuestItem(command));
            }
            return;
        }
        Finish(items.PrepareItemUnsupportedReason(hit));

        void Finish(string? reason)
        {
            if (reason is not null)
            {
                CancelGuestItem(command);
                RejectGuestAbility(command, reason);
                return;
            }
            Ff7BattleGuestInvocation start = invocation with { StartedAt = Tick };
            ImmutableArray<Ff7BattleGuestCompositeContact> groupContacts = [];
            if (grouped)
            {
                Ff7BattleGuestPhysicalHit[] prepared = contacts.Select(contact => contact with { PreparedContact = contact.PreparedContact! with { Invocation = start with { TargetSlot = contact.PreparedContact!.Invocation.TargetSlot } } }).ToArray();
                ((IFf7BattleGuestGroupMagic)guest).PrepareGroup(prepared);
                groupContacts = [.. prepared.Select((contact, index) => new Ff7BattleGuestCompositeContact(index, 0, 0, contact))];
            }
            else
            {
                items.PrepareItem(hit with { PreparedContact = hit.PreparedContact! with { Invocation = start } });
            }
            guest.Begin(start, VisualPlacement(command.ActorSlot), DescribeGuestTarget(recipients[0].Actor.Slot));
            if (candidateRandom is not null)
            {
                random.Adopt(candidateRandom);
            }
            Ff7BattleActionState active = new(command, Tick, -1);
            if (grouped)
            {
                active = active with { GuestComposite = new(groupContacts, 0) { GroupPublication = true } };
            }
            state = state with { Action = active, GuestAttackUsed = true };
        }

        Ff7BattleGuestPhysicalHit PrepareContact(Ff7BattleActorState target)
        {
            int slot = target.Actor.Slot;
            Ff7BattleGuestInvocation contact = invocation with { TargetSlot = slot };
            Ff7BattleActionVitals targetVitals = BattleContactVitals(target);
            if (effect.OffensiveContact is { } offensive)
            {
                ValidateGuestAction(item, offensive);
                Ff7BattleDamageAction attack = ProjectGuestOutgoingAttack(slot, offensive) with { IsItem = true };
                Ff7BattleActionReceipt receipt = Ff7NativeBattleActionResolver.ResolveGuestContact(ProjectGuestSourceStatusStats(command.ActorSlot, offensive.Source), sourceVitals, Stats(target), targetVitals, attack, offensive.StatusRecord, candidateRandom!, sameActor: command.ActorSlot == slot, originStatusResistances: GetGuestProjection(slot)?.OriginStatusResistances, originBattleStatuses: GetOriginBattleStatuses(slot), originSourceStatuses: sourceVitals.OriginSavedStatuses, originTargetStatuses: targetVitals.OriginSavedStatuses);
                return offensive with { Attack = attack, PreparedContact = new(contact, sourceVitals, targetVitals, receipt) };
            }
            for (int roll = 0; roll < effect.SourceRecoveryRolls; roll++)
            {
                candidateRandom!.NextByte();
            }
            Ff7BattleActionReceipt recovery = Ff7NativeBattleActionResolver.ApplyGuestItem(sourceVitals, targetVitals, effect, nullifyRecovery: (target.Actor.Conditions & 0x200) != 0);
            return new(default, new(0, 0, 255, Healing: true) { IsItem = true }, 0) { PreparedContact = new(contact, sourceVitals, targetVitals, recovery), ItemEffect = effect };
        }
    }

    private void PublishGuestItem(Ff7BattleQueuedCommand command, Ff7BattleActorState source, Ff7BattleActorState target, Ff7BattleGuestPhysicalHit hit)
    {
        Ff7BattleGuestPreparedContact prepared = hit.PreparedContact ?? throw new InvalidDataException("The guest item lost its prepared native recovery receipt.");
        Ff7BattleGuestItemEffect effect = hit.ItemEffect ?? throw new InvalidDataException("The guest item lost its original recovery contract.");
        Ff7BattleActionVitals currentSource = BattleContactVitals(source);
        Ff7BattleActionVitals currentTarget = BattleContactVitals(target);
        if (prepared.Invocation != (GuestInvocation(command, state.Action!.StartedAt) with { TargetSlot = target.Actor.Slot }) || prepared.TargetBefore.MaxHp != currentTarget.MaxHp || prepared.TargetBefore.MaxMp != currentTarget.MaxMp)
        {
            throw new InvalidDataException("The guest item receipt no longer matches its host recipient.");
        }
        Ff7BattleActionReceipt receipt = Ff7NativeBattleActionResolver.ApplyGuestItem(currentSource, currentTarget, effect, prepared.Receipt.Damage, nullifyRecovery: (target.Actor.Conditions & 0x200) != 0);
        PublishHit(command, target, hit.Attack, receipt);
        if (effect.ReviveDivisor != 0 && (receipt.RemovedStatuses & Ff7NativeBattleActionResolver.Death) != 0 && state.ActorModels.Length != 0)
        {
            Ff7BattleActorModelState model = ActorModelState(target.Actor.Slot);
            ReplaceActorModel(model with { PresentedKnockedOut = false });
        }
    }

    private Ff7BattleActionVitals BattleContactVitals(Ff7BattleActorState actor)
        => new(actor.Actor.HitPoints, actor.Actor.MaxHitPoints, actor.Actor.MagicPoints, actor.Actor.MaxMagicPoints, actor.Actor.Statuses, BattleStatusImmunities(actor)) { OriginSavedStatuses = GetOriginSavedStatuses(actor.Actor.Slot), AbsoluteAddStatusImmunities = GuestAbsoluteAddStatusImmunities(actor.Actor.Slot), AbsoluteOriginAddStatusImmunities = GuestAbsoluteOriginAddStatusImmunities(actor.Actor.Slot) };
}
