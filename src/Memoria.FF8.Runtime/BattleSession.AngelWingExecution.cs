using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    private void DispatchAngelWingTactics(BattleCombatant actor, BattleCombatant[] availableEnemies, AngelWingPolicy policy)
    {
        ImmutableArray<AngelWingTacticCast> casts = PlanAngelWingTactics(actor, policy);
        if (casts.IsEmpty)
        {
            EnqueueAttack(actor, availableEnemies[NextRandomByte() % availableEnemies.Length]);
            return;
        }

        BattleAttackCommand command = CreateAngelWingCommand(actor, casts);
        OnNativePlayerCommandSubmitted(actor, 2);
        actions.Enqueue(command);
        actor.Atb = 0;
        actor.IsBusy = true;
        nativeLimitLevels.Remove(actor.Id);
        Log("Queued", actor.Id, command.TargetId, 0, $"{actor.Name}: {command.NativeAction!.Name} queued.");
    }

    private BattleAttackCommand CreateAngelWingCommand(BattleCombatant actor, ImmutableArray<AngelWingTacticCast> casts)
    {
        AngelWingTacticCast first = casts[0];
        BattleNativeAction native = FindInstalledNativeAction(2, first.SpellId);
        return new(actor.Id, first.Anchor.ActorId, first.Targets, BattleAbility.EnemyAbility, first.SpellId)
        {
            NativeQueuedCommand = 2,
            NativeAction = native,
            NativeSequence = NativeBattleActionGraphics.ResolvePlayerSequence(2, 0, first.SpellId, definition.NativeCommandSequences),
            FreeNativeMagic = true,
            AngelWingCasts = casts
        };
    }

    private void ResolveAngelWingTactics(BattleCombatant actor, BattleActionPresentation command)
    {
        if (definition.AngelWingPolicy is not { } policy || !CanNativeBattleActorAct(actor) || !HasNativeAngelWing(actor) ||
            NativeMagicInvocationSilenced(actor, command, command.NativeAction!))
        {
            CompleteActionPresentation(command, "Angel Wing turn cancelled.");
            return;
        }
        List<BattleActionPresentation> published = [];
        var recipients = new HashSet<BattleCombatant>();
        var waitingTargets = new HashSet<BattleCombatant>();
        var waiting = ImmutableArray.CreateBuilder<AngelWingTacticCast>();
        (NativeMagicStock[] inventory, _, NativeCharacterVitals? owner) = NativeAngelWingInventory(actor);
        BeginNativeReactionBatch();
        nativeActionCommitDepth++;
        try
        {
            for (int index = 0; index < command.AngelWingCasts.Length; index++)
            {
                AngelWingTacticCast selected = command.AngelWingCasts[index];
                if (!inventory.Any(stock => stock.SpellId == selected.SpellId && stock.Count > 0) ||
                    owner is not null && actor.MagicRecordId is int row && !MagicJunctionPolicy.CanAccess(owner, row, selected.SpellId))
                {
                    continue;
                }
                BattleActionDefinition action = FindAction(BattleAbility.Magic, selected.SpellId);
                BattleNativeAction native = action.NativeAction!;
                bool explicitAttack = selected.Slot == AngelWingSpellSlot.Attack && selected.Targets.Selection is BattleTargetSelection.Explicit;
                if (explicitAttack && !CanResolveAngelWingTacticCast(actor, selected, ResolveBattleTargets(selected.Targets, sampleRandom: false), policy))
                {
                    AngelWingTacticOption<AngelWingTacticCast>? replacement = ReadAngelWingSpellOptions(actor, policy, action, native.TargetFlags!.Value)
                        .Where(option => option.Scores.Damage > 0).MaxBy(option => option.Scores.Damage);
                    if (replacement is null)
                    {
                        continue;
                    }
                    selected = replacement.Cast with { Slot = selected.Slot };
                }
                BattleActionPresentation cast = command with
                {
                    ActionId = selected.SpellId,
                    TargetRequest = selected.Targets,
                    TargetId = selected.Anchor.ActorId,
                    NativeAction = native,
                    NativeSequence = NativeBattleActionGraphics.ResolvePlayerSequence(2, 0, selected.SpellId, definition.NativeCommandSequences),
                    AngelWingCasts = []
                };
                int hitIndex = 0;
                var hits = PlanNativeHits(actor, cast, native, selected.SampledTargets.IsEmpty ? null : () =>
                {
                    BattleCombatant? recipient = FindTargetActor(selected.SampledTargets[hitIndex++]);
                    return recipient is not null && IsBattleTargetEligible(recipient, selected.Targets) ? [recipient] : [];
                });
                if (hits[0].Targets.Length == 0)
                {
                    continue;
                }
                var targets = hits.SelectMany(hit => hit.Targets).ToHashSet();
                if (!explicitAttack && !CanResolveAngelWingTacticCast(actor, selected, targets.ToArray(), policy))
                {
                    continue;
                }
                BattleCombatant? reflector = hits.SelectMany(hit => hit.Targets).FirstOrDefault(target => NativeActionReflects(target, native));
                bool canDrain = native.DrainsHitPoints && native.UsesMagicDamageFormula;
                if (canDrain)
                {
                    targets.Add(actor);
                }
                BattleCombatant[] possibleBounce = reflector is null ? [] : ReadNativeRandomActionTargetPopulation(reflector.IsPlayer ? BattleSide.Enemies : BattleSide.Allies);
                if (recipients.Overlaps(targets) || waitingTargets.Overlaps(targets) || recipients.Overlaps(possibleBounce) || waitingTargets.Overlaps(possibleBounce))
                {
                    if (selected.Targets.Selection is BattleTargetSelection.RandomOnSide && selected.SampledTargets.IsEmpty)
                    {
                        selected = selected with { SampledTargets = hits.Select(hit => TargetActorReference(hit.Targets.Single())).ToImmutableArray() };
                    }
                    waiting.Add(selected);
                    waitingTargets.UnionWith(targets);
                    waitingTargets.UnionWith(possibleBounce);
                    continue;
                }

                int operationCount = expandedOperationCursor.Operations.Length;
                (bool producedContacts, bool completed, _) = PublishExpandedMagicGroupInvocation(actor, cast, action, reflections: null, hits);
                if (completed)
                {
                    nativeAffinityAction = native;
                    CompleteNativeActionOwners(actor, cast, silencedMagic: false);
                }
                if (producedContacts)
                {
                    published.Add(cast);
                    recipients.UnionWith(targets);
                    if (reflector is not null)
                    {
                        foreach (ExpandedHostedInvocation bounce in expandedOperationCursor.Operations.Skip(operationCount).OfType<ExpandedHostedInvocation>().Where(operation => operation.Command.ActorId == actor.Id && operation.Header.Command == 247))
                        {
                            recipients.UnionWith(bounce.Contacts.Select(contact => GetActor(contact.RecipientId)));
                            if (bounce.Contacts.Any(contact => contact.Packet.Secondary is not null))
                            {
                                recipients.Add(actor);
                            }
                        }
                    }
                }
                if (!CanNativeBattleActorAct(actor) || !HasNativeAngelWing(actor))
                {
                    break;
                }
            }
        }
        finally
        {
            deferringExpandedImpacts = false;
            resolvingNativeAction = null;
            nativeActionCommitDepth--;
        }

        if (recipients.Count == 0)
        {
            nativeReactionOrder = null;
            CompleteActionPresentation(command, "Angel Wing has no contacts.");
            return;
        }

        GroupConcurrentAngelWingInvocations(published);
        if (waiting.Count > 0 && CanNativeBattleActorAct(actor) && HasNativeAngelWing(actor))
        {
            PrependAngelWingContinuation(actor, waiting.ToImmutable());
        }
        ActiveAction = command with { Phase = BattleActionPhase.Recovery };
    }

    private void GroupConcurrentAngelWingInvocations(List<BattleActionPresentation> published)
    {
        if (published.Count < 2)
        {
            return;
        }

        ImmutableArray<ExpandedHostedOperation> operations = expandedOperationCursor.Operations;
        ImmutableArray<ExpandedHostedInvocation> group = operations.OfType<ExpandedHostedInvocation>()
            .Where(operation => published.Any(cast => ReferenceEquals(cast, operation.Command))).ToImmutableArray();
        if (group.Length != published.Count || group.Any(invocation => invocation.ContactDisposition != ExpandedHostedContactDisposition.RequiredImpacts))
        {
            throw new InvalidDataException("Concurrent Angel Wing spells require their own prepared effect contacts.");
        }

        ExpandedHostedInvocation first = group[0];
        ImmutableArray<ExpandedHostedInvocation> concurrent = group.RemoveAt(0);
        expandedOperationCursor.Operations = operations.SetItem(operations.IndexOf(first), first with { ConcurrentCasts = concurrent }).RemoveRange(concurrent);
    }

    private void PrependAngelWingContinuation(BattleCombatant actor, ImmutableArray<AngelWingTacticCast> casts)
    {
        BattleAttackCommand[] pending = actions.ToArray();
        actions.Clear();
        actions.Enqueue(CreateAngelWingCommand(actor, casts));
        foreach (BattleAttackCommand command in pending)
        {
            actions.Enqueue(command);
        }
    }

    private void ValidateAngelWingCasts(string actorId, string targetId, BattleAbility ability, int actionId, bool freeMagic, ImmutableArray<AngelWingTacticCast> casts)
    {
        if (casts.IsEmpty)
        {
            return;
        }
        if (definition.AngelWingPolicy is not { } policy || ability != BattleAbility.EnemyAbility || !freeMagic || !GetActor(actorId).IsPlayer ||
            casts.Length > policy.Sequences.Max(sequence => sequence.Slots.Length) || casts[0].SpellId != actionId || casts[0].Anchor.ActorId != targetId ||
            casts.Select(cast => cast.SpellId).Distinct().Count() != casts.Length ||
            casts.Any(cast => !ValidAngelWingCast(cast)))
        {
            throw new InvalidDataException("An Angel Wing turn requires its captured policy and distinct, supported installed spells with bound target requests.");
        }
    }

    private bool ValidAngelWingCast(AngelWingTacticCast cast)
    {
        BattleNativeAction native = FindInstalledNativeAction(2, cast.SpellId);
        return NativeBattleAngelWingRules.SupportsTacticSpell(native) && Enum.IsDefined(cast.Slot) && byId.ContainsKey(cast.Anchor.ActorId) && cast.Targets.Selection is not BattleTargetSelection.None &&
            (cast.SampledTargets.IsEmpty || cast.Targets.Selection is BattleTargetSelection.RandomOnSide random && cast.SampledTargets.Length == native.HitCount &&
                cast.SampledTargets.All(target => target.Side == random.Side && byId.ContainsKey(target.ActorId)));
    }
}
