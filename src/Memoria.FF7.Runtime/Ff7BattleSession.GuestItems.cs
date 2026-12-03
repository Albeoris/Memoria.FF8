namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    public bool SubmitGuestItem(int slot, int targetSlot, ushort item)
    {
        if (Outcome != Ff7BattleOutcome.Fighting || GetGuestAttack(slot) is not IFf7BattleGuestItems { HasOriginItems: true } items || ReadyPlayer != slot || !CanAct(Actor(slot)) || items.ItemStock(item) <= 0 || !state.Actors.Any(actor => actor.Actor.Slot == targetSlot && GuestItemTarget(items, item, actor)))
        {
            return false;
        }
        Ff7BattleCommandQueueState queue = Ff7BattleCommandQueue.StageReady(state.Queue, slot, (byte)Ff7BattleCommand.Item, item, (ushort)(1 << targetSlot), guestAttack: true, guestAbility: item);
        items.ReserveItem(new(RequestId, Tick, slot, targetSlot, item));
        state = state with { Queue = queue };
        Replace(Actor(slot) with { AwaitingTurn = false });
        return true;
    }

    private void CancelGuestItem(Ff7BattleQueuedCommand command)
    {
        if (command is { GuestAttack: true, CommandId: (byte)Ff7BattleCommand.Item })
        {
            IFf7BattleGuestItems items = RequireGuestAttack(command) as IFf7BattleGuestItems ?? throw new InvalidDataException("The cancelled guest item lost its origin inventory owner.");
            items.CancelItem(System.Numerics.BitOperations.TrailingZeroCount(command.TargetMask), command.GuestAbility);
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
                yield return new(Ff7BattleCommand.Item, item, targets, true, ((targets | pending) & 7) == 0, stock) { CandidateTargets = (ushort)(targets | pending), CapabilityPending = targets == 0 };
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
        int targetSlot = invocation.TargetSlot;
        Ff7BattleActorState target = Actor(targetSlot);
        bool Pending() => IsGuestTargetCapabilityPending(command.ActorSlot, Ff7BattleCommand.Item, command.GuestAbility, targetSlot);
        void Retry() => DispatchGuestItem(command, guest, items, GuestInvocation(command, Tick));
        if (CanAct(Actor(command.ActorSlot)) && Pending())
        {
            PrioritizeGuestTargetCapability(command.ActorSlot, Ff7BattleCommand.Item, command.GuestAbility, targetSlot);
            deferredGuestTarget = new(Pending, Retry, () => items.CancelItem(targetSlot, command.GuestAbility));
            return;
        }
        if (!CanAct(Actor(command.ActorSlot)) || !GuestItemTarget(items, command.GuestAbility, target))
        {
            items.CancelItem(targetSlot, command.GuestAbility);
            FinishTurn(command.ActorSlot);
            return;
        }
        Ff7BattleGuestItemEffect effect = items.DescribeItem(invocation.GuestAbility);
        Ff7BattleActionVitals sourceVitals = BattleContactVitals(Actor(invocation.ActorSlot));
        Ff7BattleActionVitals targetVitals = BattleContactVitals(target);
        Ff7BattleRng? candidateRandom = null;
        Ff7BattleGuestPhysicalHit hit;
        if (effect.OffensiveContact is { } offensive)
        {
            ValidateGuestAction(invocation.GuestAbility, offensive);
            Ff7BattleDamageAction attack = ProjectGuestOutgoingAttack(targetSlot, offensive) with { IsItem = true };
            candidateRandom = new(kernel[2].Data.Span, random.Capture());
            Ff7BattleActionReceipt receipt = Ff7NativeBattleActionResolver.ResolveGuestContact(ProjectGuestSourceStatusStats(command.ActorSlot, offensive.Source), sourceVitals, Stats(target), targetVitals, attack, offensive.StatusRecord, candidateRandom, sameActor: command.ActorSlot == targetSlot, originStatusResistances: GetGuestProjection(targetSlot)?.OriginStatusResistances, originBattleStatuses: GetOriginBattleStatuses(targetSlot), originSourceStatuses: sourceVitals.OriginSavedStatuses, originTargetStatuses: targetVitals.OriginSavedStatuses);
            hit = offensive with { Attack = attack, PreparedContact = new(invocation, sourceVitals, targetVitals, receipt) };
        }
        else
        {
            Ff7BattleActionReceipt receipt = Ff7NativeBattleActionResolver.ApplyGuestItem(sourceVitals, targetVitals, effect, nullifyRecovery: (target.Actor.Conditions & 0x200) != 0);
            hit = new(default, new(0, 0, 255, Healing: true), 0) { PreparedContact = new(invocation, sourceVitals, targetVitals, receipt), ItemEffect = effect };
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
                deferredGuestDispatch = new(proof, FinishPreparedProof, null, (Ff7BattleActorState[])state.Actors.Clone(), random.Capture(), Retry, () => items.CancelItem(targetSlot, command.GuestAbility));
            }
            return;
        }
        Finish(items.PrepareItemUnsupportedReason(hit));

        void Finish(string? reason)
        {
            if (reason is not null)
            {
                items.CancelItem(targetSlot, command.GuestAbility);
                RejectGuestAbility(command, reason);
                return;
            }
            Ff7BattleGuestInvocation start = invocation with { StartedAt = Tick };
            items.PrepareItem(hit with { PreparedContact = hit.PreparedContact! with { Invocation = start } });
            guest.Begin(start, VisualPlacement(command.ActorSlot), DescribeGuestTarget(targetSlot));
            if (candidateRandom is not null)
            {
                random.Adopt(candidateRandom);
            }
            state = state with { Action = new(command, Tick, -1), GuestAttackUsed = true };
        }
    }

    private void PublishGuestItem(Ff7BattleQueuedCommand command, Ff7BattleActorState source, Ff7BattleActorState target, Ff7BattleGuestPhysicalHit hit)
    {
        Ff7BattleGuestPreparedContact prepared = hit.PreparedContact ?? throw new InvalidDataException("The guest item lost its prepared native recovery receipt.");
        Ff7BattleGuestItemEffect effect = hit.ItemEffect ?? throw new InvalidDataException("The guest item lost its original recovery contract.");
        Ff7BattleActionVitals currentSource = BattleContactVitals(source);
        Ff7BattleActionVitals currentTarget = BattleContactVitals(target);
        if (prepared.Invocation != GuestInvocation(command, state.Action!.StartedAt) || prepared.TargetBefore.MaxHp != currentTarget.MaxHp || prepared.TargetBefore.MaxMp != currentTarget.MaxMp)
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
