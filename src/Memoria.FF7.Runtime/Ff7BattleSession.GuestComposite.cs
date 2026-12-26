using System.Collections.Immutable;
using Memoria.Battle;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    public ImmutableArray<Ff7BattleGuestCompositeContact> PresentedGuestContacts { get; private set; } = [];
    private DeferredGuestDispatch? deferredGuestDispatch;
    private DeferredGuestTarget? deferredGuestTarget;
    public int? GuestDispatchPreparationSlot => state.PendingGuestDispatch?.Command.ActorSlot;

    private bool HasDeferredGuestProof => deferredGuestDispatch is not null || deferredGuestTarget is not null;
    private bool HasReservedGuestDispatch => state.PendingGuestDispatch is not null;

    private sealed record DeferredGuestTarget(Func<bool> Pending, Action Retry, Action? Cancel = null);

    private sealed record DeferredGuestDispatch(Task<string?> Proof, Action<string?> Finish, IFf7BattleGuestDeferredPreparationTransaction? Preparation,
        Ff7BattleActorState[] Actors, Ff7BattleRngState Random, Action Restart, Action? Cancel = null);

    private void DispatchConfirmedGuestMagic(Ff7BattleQueuedCommand command, IFf7BattleGuestAttack guest, Ff7BattleGuestInvocation invocation)
    {
        Ff7BattleGuestAbility? choice = (guest as IFf7BattleGuestAbilities)?.ReadAbility(Ff7BattleCommand.Magic, command.GuestAbility);
        if (choice is not null && (choice.UnsupportedReason is null || guest is IFf7BattleGuestMagic magic && magic.UsesLiveOrdinaryMagicTargets(command.GuestAbility)) &&
            AllowsConfirmedGuestMagic(guest, command.GuestAbility) &&
            guest is IFf7BattleGuestCompositeActions composite && composite.DescribeCompositeAction(command.GuestAbility) is { } selected)
        {
            DispatchGuestCompositeAction(command, guest, composite, selected, invocation);
            return;
        }
        RejectGuestAbility(command, choice?.UnsupportedReason ?? "The original ability's authoritative presentation check is no longer available.");
    }

    private void DispatchGuestCompositeAction(Ff7BattleQueuedCommand command, IFf7BattleGuestAttack guest, IFf7BattleGuestCompositeActions composite, Ff7BattleGuestCompositeAction program, Ff7BattleGuestInvocation invocation, bool groupPublication = false, Ff7BattleGuestContinuationState? continuation = null)
    {
        if (guest is not IFf7BattleGuestMagic magic)
        {
            throw new InvalidDataException("The composite action lost its origin source owner.");
        }
        if (continuation is null && (!CanAct(Actor(command.ActorSlot)) && !CanDispatchAngeloWhileKnockedOut(command) && !IsIndependentGuestSupport(command) || GuestAbilityRequiresMagic(guest, command.GuestAbility) && !Ff7GuestBattleStatuses.CanCastMagic(Actor(command.ActorSlot).Actor.Statuses)))
        {
            if (command.GuestReaction is null)
            {
                FinishTurn(command.ActorSlot);
            }
            return;
        }
        if (command.GuestReaction is Ff7BattleGuestReaction.AngeloRecover or Ff7BattleGuestReaction.AngeloReverse or Ff7BattleGuestReaction.AngeloRush or Ff7BattleGuestReaction.AngeloPeriodic &&
            (!GuestMagicTargetIsLegal(guest, command.GuestAbility, Actor(invocation.TargetSlot)) || command.GuestReaction == Ff7BattleGuestReaction.AngeloReverse && !CanDispatchAngeloWhileKnockedOut(command)))
        {
            return;
        }
        if (command.GuestReaction == Ff7BattleGuestReaction.AutomaticGuardian)
        {
            ushort legal = Mask(state.Actors.Where(actor => (command.TargetMask & 1 << actor.Actor.Slot) != 0 && GuestMagicTargetIsLegal(guest, command.GuestAbility, actor)));
            if (legal == 0)
            {
                return;
            }
            command = command with { TargetMask = legal };
            invocation = GuestInvocation(command, Tick);
        }
        if (program.Phases.Count == 0 || program.Phases.Any(phase => phase is null || phase.Repetitions is < 1 or > 255 || !Enum.IsDefined(phase.TargetPolicy)))
        {
            RejectGuestAbility(command, "The origin action has an unsupported contact schedule.");
            return;
        }
        Ff7BattleQueuedCommand requested = command;
        bool petrifyMiss = false;
        bool ordinaryCast = continuation is null && program.Phases is [{ TargetPolicy: Ff7BattleGuestCompositeTargetPolicy.Selected, Repetitions: 1 }] &&
            magic.UsesLiveOrdinaryMagicTargets(command.GuestAbility) &&
            (command.MagicSequenceId is null || state.GuestMagicSequences.Any(sequence => sequence is { Targets.Length: 1, PrepaidCastMask: 0 } && MatchesMagicSequence(sequence, command)));
        if (ordinaryCast)
        {
            Ff7BattleGuestAbility? choice = (guest as IFf7BattleGuestAbilities)?.ReadAbility(Ff7BattleCommand.Magic, command.GuestAbility);
            bool originalSingleton = !command.GroupTarget && choice is { CanTargetDead: false, CuresPetrify: false, SelfTargetOnly: false };
            if (command.GroupTarget || originalSingleton && !GuestMagicTargetIsLegal(guest, command.GuestAbility, Actor(invocation.TargetSlot)))
            {
                petrifyMiss = command.GroupTarget && choice?.IncludesPetrifiedGroupTargets == true;
                int sides = command.GroupTarget && choice?.AllTargets == true ? 0x3F7 : (command.TargetMask & 7) != 0 ? 7 : 0x3F0;
                ushort targets = Mask(state.Actors.Where(actor => (sides & (1 << actor.Actor.Slot)) != 0 && GuestMagicTargetIsLegal(guest, command.GuestAbility, actor)));
                if (originalSingleton)
                {
                    targets = NativeBattleTargetReplacement.FindShiftedMask(command.TargetMask, targets);
                }
                if (targets == 0)
                {
                    FinishTurn(command.ActorSlot);
                    CompleteEconomyStatusPhase();
                    FlushFormationAi();
                    return;
                }
                command = command with { TargetMask = targets };
                invocation = GuestInvocation(command, Tick);
            }
        }
        IFf7BattleGuestPreparationTransaction? preparation = composite.BeginCompositePreparation(command.GuestAbility);
        try
        {
            if (command.GuestPresentationConfirmed && preparation is not IFf7BattleGuestDeferredPreparationTransaction)
            {
                RejectGuestAbility(command, "The original ability cannot defer its source preparation.");
                return;
            }
            Ff7BattleRngState randomBefore = random.Capture();
            Ff7BattleRng candidateRandom = new(kernel[2].Data.Span, randomBefore);
            if (!magic.PrepareSource(command.GuestAbility, candidateRandom.NextByte, out string? failure))
            {
                if (command.GuestPresentationConfirmed)
                {
                    RejectGuestAbility(command, failure ?? "The source action failed.");
                    return;
                }
                random.Adopt(candidateRandom);
                state = state with { Messages = Ff7NativeBattleMessage.Enqueue(state.Messages ?? Ff7BattleMessageState.Empty, failure ?? "The source action failed.") };
                FinishTurn(command.ActorSlot);
                return;
            }
            program = composite.DescribeCompositeAction(command.GuestAbility) ?? throw new InvalidDataException("The prepared source lost its composite action description.");
            if (program.Phases.Count == 0 || program.Phases.Any(phase => phase is null || phase.Repetitions is < 1 or > 255 || !Enum.IsDefined(phase.TargetPolicy)))
            {
                throw new InvalidDataException("The prepared source changed to an invalid contact schedule.");
            }
            List<ushort> pools = [];
            foreach (Ff7BattleGuestCompositePhase phase in program.Phases)
            {
                ValidateGuestAction(command.GuestAbility, phase.Description);
                ushort mask = phase.TargetPolicy == Ff7BattleGuestCompositeTargetPolicy.Source ? (ushort)(1 << command.ActorSlot) : command.TargetMask;
                if (phase.TargetPolicy == Ff7BattleGuestCompositeTargetPolicy.RandomSelected)
                {
                    ushort sides = (ushort)(((mask & 7) != 0 ? 7 : 0) | ((mask & 0x3F0) != 0 ? 0x3F0 : 0));
                    mask = Mask(state.Actors.Where(actor => (sides & (1 << actor.Actor.Slot)) != 0 && GuestMagicTargetIsLegal(guest, command.GuestAbility, actor)));
                }
                if (mask == 0)
                {
                    RejectGuestAbility(command, "The composite action has no eligible target pool.");
                    return;
                }
                foreach (Ff7BattleActorState target in state.Actors.Where(actor => (mask & (1 << actor.Actor.Slot)) != 0))
                {
                    if (command.GuestPresentationConfirmed)
                    {
                        if (KnownGuestMagicRefusal(command.ActorSlot, guest, command.GuestAbility, target) is { } known)
                        {
                            RejectGuestAbility(command, known);
                            return;
                        }
                        continue;
                    }
                    if (continuation is null && guest is not IFf7BattleGuestAbilities && (!GuestMagicTargetIsLegal(guest, command.GuestAbility, target) || !SupportsGuestAbility(guest, command.GuestAbility, DescribeGuestTarget(target.Actor.Slot))))
                    {
                        RejectGuestAbility(command, "The origin ability is unavailable for a selected target.");
                        return;
                    }
                    int slot = target.Actor.Slot;
                    if (continuation is null && IsGuestTargetCapabilityPending(command.ActorSlot, Ff7BattleCommand.Magic, command.GuestAbility, slot))
                    {
                        PrioritizeGuestTargetCapability(command.ActorSlot, Ff7BattleCommand.Magic, command.GuestAbility, slot);
                        deferredGuestTarget = new(() => IsGuestTargetCapabilityPending(command.ActorSlot, Ff7BattleCommand.Magic, command.GuestAbility, slot),
                            () => TryDispatchGuestAttack(requested));
                        return;
                    }
                    if (continuation is null && GuestAbilityTargetUnsupportedReason(command.ActorSlot, Ff7BattleCommand.Magic, command.GuestAbility, target.Actor.Slot) is { } unsupported)
                    {
                        RejectGuestAbility(command, unsupported);
                        return;
                    }
                }
                pools.Add(mask);
            }
            List<(int Phase, int Hit, ushort Targets)> schedule = [];
            for (int phaseIndex = 0; phaseIndex < program.Phases.Count; phaseIndex++)
            {
                Ff7BattleGuestCompositePhase phase = program.Phases[phaseIndex];
                for (int hit = 0; hit < phase.Repetitions; hit++)
                {
                    ushort selected = phase.TargetPolicy == Ff7BattleGuestCompositeTargetPolicy.RandomSelected ? Ff7NativeBattleTargets.ResolveNumericalPass(pools[phaseIndex], 0x80, 0, candidateRandom) : pools[phaseIndex];
                    schedule.Add((phaseIndex, hit, selected));
                }
            }
            ImmutableArray<Ff7BattleGuestCompositeContact> contacts = PrepareGuestCompositeContacts(command, invocation, program, schedule, candidateRandom, petrifyMiss);
            if (contacts.Length is < 1 or > 255)
            {
                RejectGuestAbility(command, "The composite action exceeds the origin contact packet capacity.");
                return;
            }
            if (continuation is null && preparation is IFf7BattleGuestDeferredPreparationTransaction deferred && composite.PrepareCompositeUnsupportedReasonAsync(program, contacts) is { } proof)
            {
                if (proof.IsCompletedSuccessfully)
                {
                    Finish(proof.Result, preparation);
                    return;
                }
                deferred.Suspend();
                deferredGuestDispatch = new(proof, reason =>
                {
                    if (reason is null)
                    {
                        deferred.Resume();
                        invocation = invocation with { StartedAt = Tick };
                        contacts = contacts.Select(contact => contact with
                        {
                            HitDescription = contact.HitDescription with
                            {
                                PreparedContact = contact.HitDescription.PreparedContact! with
                                {
                                    Invocation = contact.HitDescription.PreparedContact!.Invocation with { StartedAt = Tick }
                                }
                            }
                        }).ToImmutableArray();
                    }
                    Finish(reason, deferred);
                }, deferred, (Ff7BattleActorState[])state.Actors.Clone(), randomBefore, Restart);
                preparation = null;
                return;
            }
            if (command.GuestPresentationConfirmed)
            {
                RejectGuestAbility(command, "The original ability's authoritative presentation check is no longer available.");
                return;
            }
            Finish(composite.PrepareCompositeUnsupportedReason(program, contacts), preparation);

            void Restart()
            {
                TryDispatchGuestAttack(requested);
            }

            void Finish(string? reason, IFf7BattleGuestPreparationTransaction? transaction)
            {
                if (reason is not null)
                {
                    RejectGuestAbility(command, reason);
                    return;
                }
                composite.PrepareComposite(program, contacts);
                guest.Begin(invocation, VisualPlacement(command.ActorSlot), DescribeGuestTarget(invocation.TargetSlot));
                random.Adopt(candidateRandom);
                transaction?.Commit();
                state = state with { Action = new(command, Tick, -1) { GuestComposite = new(contacts) { GroupPublication = groupPublication }, GuestContinuation = continuation }, GuestAttackUsed = true };
            }
        }
        finally
        {
            preparation?.Dispose();
        }
    }

    private bool ResumeGuestDispatch()
    {
        if (deferredGuestTarget is { } target)
        {
            if (Outcome == Ff7BattleOutcome.Fighting && target.Pending())
            {
                return false;
            }
            deferredGuestTarget = null;
            if (Outcome == Ff7BattleOutcome.Fighting)
            {
                target.Retry();
            }
            else
            {
                target.Cancel?.Invoke();
            }
            return !HasDeferredGuestProof;
        }
        if (deferredGuestDispatch is not { } deferred)
        {
            // The queue and native callback state were captured after dispatch. Only the detached proof needs to restart.
            Ff7BattleQueuedCommand command = state.PendingGuestDispatch!.Command;
            if (Outcome == Ff7BattleOutcome.Fighting)
            {
                TryDispatchGuestAttack(command);
            }
            else
            {
                CancelGuestItem(command);
            }
            return !HasDeferredGuestProof;
        }
        if (Outcome == Ff7BattleOutcome.Fighting && !deferred.Proof.IsCompleted)
        {
            return false;
        }
        deferredGuestDispatch = null;
        bool restart = false;
        using (deferred.Preparation)
        {
            if (Outcome == Ff7BattleOutcome.Fighting)
            {
                Ff7BattleRngState currentRandom = random.Capture();
                restart = deferred.Preparation?.CanResume == false || !state.Actors.AsSpan().SequenceEqual(deferred.Actors) ||
                    currentRandom.Stream != deferred.Random.Stream || currentRandom.WordCounter != deferred.Random.WordCounter ||
                    currentRandom.CrtSeed != deferred.Random.CrtSeed || !currentRandom.Indices.AsSpan().SequenceEqual(deferred.Random.Indices);
                if (!restart)
                {
                    deferred.Finish(deferred.Proof.GetAwaiter().GetResult());
                }
            }
            else
            {
                deferred.Cancel?.Invoke();
            }
        }
        if (restart)
        {
            deferred.Restart();
        }
        return !HasDeferredGuestProof;
    }

    private static void ValidatePendingGuestDispatch(Ff7BattleSnapshot snapshot)
    {
        if (snapshot.PendingGuestDispatch is not { } pending)
        {
            return;
        }
        Ff7BattleQueuedCommand command = pending.Command;
        Ff7BattleCommandQueue.ValidateCommand(command);
        if (snapshot.Action is not null || command is not { GuestAttack: true, CommandId: (byte)Ff7BattleCommand.Magic or (byte)Ff7BattleCommand.Item } ||
            (uint)pending.PhysicalSlot >= Ff7BattleCommandQueue.Capacity || snapshot.Queue.ReadSequences[command.Priority] != unchecked((byte)(pending.Sequence + 1)) ||
            !snapshot.Actors.Any(actor => actor.Actor.Slot == command.ActorSlot) ||
            (snapshot.GuestSlots is not null || snapshot.GuestVitals is not null) && !snapshot.GetGuestSlotStates().Any(slot => slot.Binding.HostSlot == command.ActorSlot))
        {
            throw new InvalidDataException("A saved pending guest dispatch requires its consumed queue entry and occupied source slot.");
        }
        if (command.GuestPresentationConfirmed && (snapshot.Queue.Ready.Any(DuplicatesConfirmation) || snapshot.Queue.Slots.Any(entry => DuplicatesConfirmation(entry?.Command))))
        {
            throw new InvalidDataException("A saved guest confirmation has multiple pending queue owners for the same actor.");
        }

        bool DuplicatesConfirmation(Ff7BattleQueuedCommand? candidate) => candidate is { GuestPresentationConfirmed: true } && candidate.ActorSlot == command.ActorSlot;
    }

    private ImmutableArray<Ff7BattleGuestCompositeContact> PrepareGuestCompositeContacts(Ff7BattleQueuedCommand command, Ff7BattleGuestInvocation invocation, Ff7BattleGuestCompositeAction program, IReadOnlyList<(int Phase, int Hit, ushort Targets)> schedule, Ff7BattleRng candidateRandom, bool petrifyMiss)
    {
        Ff7BattleSnapshot original = state;
        Ff7BattleActorState dispatchSource = Actor(command.ActorSlot);
        Ff7BattleDamageAction[] phaseActions = program.Phases.Select(phase => ApplyMagicSequenceDamage(command, Ff7NativeBattleDamage.BindSourceVitals(phase.Description.Attack with { GuestGroupPetrifyMiss = petrifyMiss }, dispatchSource.Actor.HitPoints, dispatchSource.Actor.MaxHitPoints))).ToArray();
        state = state with { Actors = (Ff7BattleActorState[])state.Actors.Clone() };
        ImmutableArray<Ff7BattleGuestCompositeContact>.Builder contacts = ImmutableArray.CreateBuilder<Ff7BattleGuestCompositeContact>();
        try
        {
            foreach ((int phaseIndex, int hit, ushort targets) in schedule)
            {
                Ff7BattleGuestPhysicalHit phaseDescription = program.Phases[phaseIndex].Description with { Attack = phaseActions[phaseIndex] };
                Ff7BattleActorState currentSource = Actor(command.ActorSlot);
                Ff7BattleGuestPhysicalHit description = phaseDescription with { Source = phaseDescription.Source with { Statuses = currentSource.Actor.Statuses, CurrentHitPoints = currentSource.Actor.HitPoints, OriginSavedStatuses = GetOriginSavedStatuses(command.ActorSlot) } };
                ReflectionPlan? reflection = PrepareReflections(command with { TargetMask = targets }, description, candidateRandom, true);
                int[] selected = state.Actors.Where(actor => (targets & (1 << actor.Actor.Slot)) != 0).Select(actor => actor.Actor.Slot).Order().ToArray();
                int count = reflection?.Contacts.Count ?? selected.Length;
                for (int index = 0; index < count; index++)
                {
                    Ff7BattleReflectedContact? reflected = reflection?.Contacts[index];
                    ImmutableArray<Ff7BattleGuestCompositeReflection> reflections = reflected?.Reflections ?? [];
                    ApplyGuestCompositeReflections(reflections);
                    int slot = reflected?.TargetSlot ?? selected[index];
                    Ff7BattleActorState source = Actor(command.ActorSlot);
                    Ff7BattleActorState target = Actor(slot);
                    Ff7BattleActionVitals sourceVitals = BattleContactVitals(source);
                    Ff7BattleActionVitals targetVitals = BattleContactVitals(target);
                    Ff7BattleDamageAction attack = reflected?.Attack ?? ProjectGuestOutgoingAttack(slot, description) with { Split = false };
                    Ff7BattleDamageActor sourceStats = description.Source with { Statuses = source.Actor.Statuses, CurrentHitPoints = source.Actor.HitPoints, OriginSavedStatuses = sourceVitals.OriginSavedStatuses };
                    Ff7BattleDamageActor projectedSource = ProjectGuestSourceStatusStats(command.ActorSlot, sourceStats);
                    Ff7BattleDamageActor targetStats = Stats(target);
                    Ff7BattleGuestGuardianContact? guardian = reflected is null && attack.BaseDamage is not null && GetGuestAttack(command.ActorSlot) is IFf7BattleGuestGuardian provider && provider.IsGuardianForceAbility(command.GuestAbility)
                        ? new(projectedSource, targetStats, candidateRandom.Capture())
                        : null;
                    Ff7BattleActionReceipt receipt = reflected?.Receipt ?? ResolveIndependentSupportContact(slot, sourceVitals, targetVitals, attack, candidateRandom) ??
                        Ff7NativeBattleActionResolver.ResolveGuestContact(projectedSource, sourceVitals, targetStats, targetVitals, attack, description.StatusRecord, candidateRandom, slot == command.ActorSlot, GetGuestProjection(slot)?.OriginStatusResistances, GetOriginBattleStatuses(slot), GetOriginSavedStatuses(command.ActorSlot), GetOriginSavedStatuses(slot));
                    receipt = LimitGuestInvincibility(target, attack, receipt);
                    receipt = ApplyGuardianFinisher(invocation with { TargetSlot = slot }, targetVitals, receipt);
                    receipt = Ff7NativeBattleActionResolver.ApplyPreparedGuestContact(sourceVitals, targetVitals, receipt, attack, slot == command.ActorSlot);
                    Ff7BattleGuestPhysicalHit prepared = description with { Attack = attack, PreparedContact = new(invocation with { TargetSlot = slot }, sourceVitals, targetVitals, receipt) { Guardian = guardian } };
                    contacts.Add(new(contacts.Count, phaseIndex, hit, prepared) { Reflected = reflected?.Reflected == true, Reflections = reflections });
                    if (slot != command.ActorSlot)
                    {
                        Replace(source with { Actor = source.Actor with { HitPoints = receipt.Source.Hp, MagicPoints = receipt.Source.Mp, Statuses = receipt.Source.Statuses } });
                    }
                    PublishHit(command, target, attack, receipt, runCounters: false, preview: true);
                }
            }
            return contacts.ToImmutable();
        }
        finally
        {
            state = original;
        }
    }

    private void AdvanceGuestCompositeAction(Ff7BattleActionState active, IFf7BattleGuestAttack guest)
    {
        if (active.GuestContinuation is { ResponsesPublished: true })
        {
            AdvanceGuestIdle(guest);
            CompleteGuestContinuationWhenReady(active);
            return;
        }
        Ff7BattleGuestCompositeState current = active.GuestComposite ?? throw new InvalidDataException("The composite action lost its contact cursor.");
        Ff7BattleGuestInvocation invocation = GuestInvocation(active.Command, active.StartedAt);
        if ((current.GroupPublication ? guest is not IFf7BattleGuestGroupMagic : guest is not IFf7BattleGuestCompositeActions) || guest.Invocation != invocation || guest.ContactPublished != (current.NextContact != 0))
        {
            throw new InvalidDataException("The composite presentation lost its host queue occurrence.");
        }
        Ff7BattleGuestAttackUpdate update = guest.Advance(Tick);
        if (update.Hit is not null || (current.GroupPublication ? update.CompositeContacts.Count != 0 : update.GroupHits.Count != 0) || update.AttackTargetCue is not null || update.LimitPresentedContact is not null || update.LimitTargetCue is not null)
        {
            throw new InvalidDataException("A composite action published an unowned action cue.");
        }
        // An outcome-dependent animation needs the very same receipts that will settle at contact.
        if (update.ReplaceGuardianContacts is { } replace)
        {
            if (current.NextContact != 0 || current.GroupPublication || update.GuardianBoostPercent is not byte percent)
            {
                throw new InvalidDataException("A Guardian Force must replace its prepared contacts before the first hit.");
            }
            ImmutableArray<Ff7BattleGuestCompositeContact> contacts = current.Contacts.Select(contact => contact with { HitDescription = ApplyGuestGuardianBoost(contact.HitDescription, percent) }).ToImmutableArray();
            replace(contacts);
            current = current with { Contacts = contacts };
        }
        ImmutableArray<int> settled = GuestCompositeSettledContacts(current);
        HashSet<int> pending = settled.ToHashSet();
        List<int> ordinals = [];
        if (current.GroupPublication)
        {
            foreach (Ff7BattleGuestPhysicalHit hit in update.GroupHits)
            {
                int ordinal = -1;
                for (int index = 0; index < current.Contacts.Length; index++)
                {
                    if (!pending.Contains(index) && hit == current.Contacts[index].HitDescription)
                    {
                        ordinal = index;
                        break;
                    }
                }
                if (ordinal < 0)
                {
                    throw new InvalidDataException("The group action published an unknown or already settled contact occurrence.");
                }
                pending.Add(ordinal);
                ordinals.Add(ordinal);
            }
        }
        else
        {
            foreach (int ordinal in update.CompositeContacts)
            {
                if (ordinal < 0 || ordinal >= current.Contacts.Length || !pending.Add(ordinal))
                {
                    throw new InvalidDataException("The composite action published an unknown or already settled contact occurrence.");
                }
                ordinals.Add(ordinal);
            }
        }
        if (ordinals.Count != 0)
        {
            capturedDamageContacts = [];
        }
        foreach (int ordinal in ordinals)
        {
            Ff7BattleGuestCompositeContact contact = current.Contacts[ordinal];
            ApplyGuestCompositeReflections(contact.Reflections);
            int target = contact.HitDescription.PreparedContact!.Invocation.TargetSlot;
            Ff7BattleGuestPhysicalHit applied = ApplyGuestGuardianBoost(contact.HitDescription, update.GuardianBoostPercent);
            if (applied.Attack.GuestSupportEject && applied.PreparedContact is { Receipt.Damage.Missed: false } prepared && !CanForceRemoveGuestMonster(target))
            {
                Ff7BattleActionVitals currentTarget = BattleContactVitals(Actor(target));
                Ff7BattleActionReceipt miss = new(prepared.SourceBefore, currentTarget, new(true, false, 0), 0, 0) { SuppressNumericPopup = true };
                applied = applied with { PreparedContact = prepared with { Receipt = miss } };
            }
            ApplyGuestHit(active.Command, target, applied);
            if (applied != contact.HitDescription)
            {
                current = current with { Contacts = current.Contacts.SetItem(ordinal, contact with { HitDescription = applied }) };
            }
            state = state with { DisplayedHit = state.LastHit };
            settled = settled.Add(ordinal);
            current = current with { NextContact = current.NextContact + 1, SettledContacts = settled };
        }
        if (ordinals.Count != 0)
        {
            PublishGuestDamagePopups();
        }
        PresentedGuestContacts = ordinals.Select(ordinal => current.Contacts[ordinal]).ToImmutableArray();
        active = active with { GuestComposite = current, Applied = current.NextContact == current.Contacts.Length, GuestContinuation = state.Action?.GuestContinuation ?? active.GuestContinuation };
        if (update.Completed)
        {
            if (!active.Applied || guest.Invocation is not null)
            {
                throw new InvalidDataException("The composite presentation completed before settling its contact schedule.");
            }
            if (update.CompletionMessage is { } message)
            {
                state = state with { Messages = Ff7NativeBattleMessage.Enqueue(state.Messages ?? Ff7BattleMessageState.Empty, message) };
            }
            PublishGuestSourceInteraction(active.Command, invocation.TargetSlot);
            if (active.GuestContinuation is { } continuation)
            {
                CompleteGuestContinuation(active);
                CompleteGuestContinuationWhenReady(active with { GuestContinuation = continuation with { ResponsesPublished = true } });
                return;
            }
            QueueGuestPhoenixRevival(active.Command);
            CompleteGuestMagic(active.Command);
            state = state with { Action = null };
            CompleteEconomyStatusPhase();
            FlushFormationAi();
        }
        else
        {
            state = state with { Action = active };
        }
    }

    private Ff7BattleActionReceipt ApplyGuardianFinisher(Ff7BattleGuestInvocation invocation, Ff7BattleActionVitals target, Ff7BattleActionReceipt receipt)
    {
        if (invocation.TargetSlot < 4 || receipt.Damage.Missed || receipt.Damage.Damage <= 0 ||
            GetGuestAttack(invocation.ActorSlot) is not IFf7BattleGuestGuardian guardian ||
            !guardian.FinishesGuardianForceTarget(invocation.GuestAbility, target.Hp, target.MaxHp, receipt.Damage.Damage) ||
            !CanForceRemoveGuestMonster(invocation.TargetSlot))
        {
            return receipt;
        }
        const uint death = Ff7NativeBattleActionResolver.Death;
        return receipt with { Target = receipt.Target with { Hp = 0, Statuses = receipt.Target.Statuses | death }, AddedStatuses = receipt.AddedStatuses | death };
    }

    private Ff7BattleGuestPhysicalHit ApplyGuestGuardianBoost(Ff7BattleGuestPhysicalHit hit, byte? percent)
    {
        if (hit is not { PreparedContact: { Guardian: { } guardian } prepared, Attack.BaseDamage: int basis } || percent is null or 100)
        {
            return hit;
        }
        int sourceSlot = prepared.Invocation.ActorSlot;
        int targetSlot = prepared.Invocation.TargetSlot;
        Ff7BattleDamageAction attack = hit.Attack with { BaseDamage = checked((int)((long)basis * percent.Value / 100)) };
        Ff7BattleRng occurrence = new(kernel[2].Data.Span, guardian.Random);
        Ff7BattleActionReceipt receipt = Ff7NativeBattleActionResolver.ResolveGuestContact(guardian.Source, prepared.SourceBefore, guardian.Target, prepared.TargetBefore, attack, hit.StatusRecord, occurrence,
            sourceSlot == targetSlot, GetGuestProjection(targetSlot)?.OriginStatusResistances, guardian.Target.OriginBattleStatuses, prepared.SourceBefore.OriginSavedStatuses, prepared.TargetBefore.OriginSavedStatuses);
        receipt = LimitGuestInvincibility(Actor(targetSlot), attack, receipt);
        receipt = ApplyGuardianFinisher(prepared.Invocation, prepared.TargetBefore, receipt);
        return hit with { Attack = attack, PreparedContact = prepared with { Receipt = receipt, Guardian = null } };
    }

    private void ApplyGuestCompositeReflections(ImmutableArray<Ff7BattleGuestCompositeReflection> reflections)
    {
        foreach (Ff7BattleGuestCompositeReflection reflection in reflections)
        {
            Ff7BattleActorState reflector = Actor(reflection.Slot);
            byte remaining = Math.Min(reflector.ReflectionCount ?? (byte)3, reflection.Remaining);
            Replace(reflector with { ReflectionCount = remaining, Actor = reflector.Actor with { Statuses = reflection.Exhausted ? reflector.Actor.Statuses & ~Ff7NativeBattleStatuses.Reflect : reflector.Actor.Statuses } });
        }
    }

    private static ImmutableArray<int> GuestCompositeSettledContacts(Ff7BattleGuestCompositeState composite)
    {
        return composite.SettledContacts.IsEmpty && composite.NextContact != 0 ? [.. Enumerable.Range(0, composite.NextContact)] : composite.SettledContacts;
    }

    private static void ValidateGuestCompositeSnapshot(Ff7BattleSnapshot snapshot)
    {
        if (snapshot.Action is not { GuestComposite: { } composite } active)
        {
            return;
        }
        if (!active.Command.GuestAttack || (active.Command.CommandId != (byte)Ff7BattleCommand.Magic && !(active.Command.CommandId == (byte)Ff7BattleCommand.Item && active.Command.GroupTarget && composite.GroupPublication)) || active.GuestLimit is not null || composite.Contacts.IsDefaultOrEmpty || composite.Contacts.Length > 255 || composite.NextContact < 0 || composite.NextContact > composite.Contacts.Length || active.Applied != (composite.NextContact == composite.Contacts.Length) || composite.SettledContacts.IsDefault)
        {
            throw new InvalidDataException("The saved composite action has an invalid contact cursor.");
        }
        ImmutableArray<int> settled = GuestCompositeSettledContacts(composite);
        if (settled.Length != composite.NextContact || settled.Distinct().Count() != settled.Length || settled.Any(ordinal => ordinal < 0 || ordinal >= composite.Contacts.Length))
        {
            throw new InvalidDataException("The saved composite action has an invalid settled contact set.");
        }
        for (int index = 0; index < composite.Contacts.Length; index++)
        {
            Ff7BattleGuestCompositeContact contact = composite.Contacts[index];
            if (contact is null || contact.Ordinal != index || contact.Phase < 0 || contact.Hit < 0 || contact.HitDescription.PreparedContact is not { } prepared || prepared.Invocation.ActorSlot != active.Command.ActorSlot || prepared.Invocation.StartedAt != active.StartedAt || !snapshot.Actors.Any(actor => actor.Actor.Slot == prepared.Invocation.TargetSlot) || contact.Reflections.IsDefault || contact.Reflections.Any(value => value is null || value.Remaining > 3 || !snapshot.Actors.Any(actor => actor.Actor.Slot == value.Slot)))
            {
                throw new InvalidDataException("The saved composite contact has invalid occurrence ownership.");
            }
        }
    }
}
