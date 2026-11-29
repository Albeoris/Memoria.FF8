namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    private static BattleActorReference TargetActorReference(BattleCombatant actor)
    {
        return actor.Side == BattleSide.Allies ? new BattlePartyActorReference(actor.Id) : new BattleEnemyActorReference(actor.Id);
    }

    private BattleActorReference? ReadOriginalTargetOccupant(BattleRosterSlot slot)
    {
        return FindAllocatedNativeActor(NativeBattleSlots.Encode(slot)) is { } actor ? TargetActorReference(actor) : null;
    }

    private BattleRosterSlot? ReadOriginalTargetSlot(BattleActorReference reference)
    {
        BattleCombatant? actor = FindTargetActor(reference);
        return actor is not null && HasNativeRosterSlot(actor) ? NativeBattleSlots.Decode(actor.NativeActorIndex!.Value) : null;
    }

    private BattleCombatant? FindTargetActor(BattleActorReference reference)
    {
        return byId.TryGetValue(reference.ActorId, out BattleCombatant? actor) && reference == TargetActorReference(actor) ? actor : null;
    }

    private static BattleTargetRequest SelectBattleTarget(BattleCombatant actor, bool allowsKnockedOutAllies = false, BattleTargetEligibility eligibility = BattleTargetEligibility.SavedStatus, BattleTargetReplacement replacement = BattleTargetReplacement.None)
    {
        return new(new BattleTargetSelection.Explicit([TargetActorReference(actor)]), eligibility, allowsKnockedOutAllies, replacement);
    }

    private bool IsBattleTargetEligible(BattleCombatant actor, BattleTargetRequest request)
    {
        if (!actor.IsActive)
        {
            return false;
        }
        if (request.DeathCallbackSelf == TargetActorReference(actor))
        {
            return true;
        }
        if (actor.Untargetable)
        {
            return false;
        }

        bool allowKo = request.AllowsKnockedOutAllies && actor.IsPlayer;
        BattleTargetEligibility eligibility = request.Eligibility == BattleTargetEligibility.DeathCallback ? BattleTargetEligibility.Living : request.Eligibility;
        return eligibility switch
        {
            BattleTargetEligibility.DrawnMagic => actor.IsAlive || allowKo,
            BattleTargetEligibility.CompelledAction or BattleTargetEligibility.Living => !actor.IsEjected && (actor.IsAlive || allowKo),
            BattleTargetEligibility.AiAvailable => IsExpandedAiTarget(actor) || allowKo && !actor.IsEjected && !actor.IsAlive && request.Selection is not BattleTargetSelection.RandomOnSide,
            _ => (NativeSavedStatusBits(actor) & 1) == 0 || allowKo
        };
    }

    private BattleCombatant[] ResolveBattleTargets(BattleTargetRequest request, bool sampleRandom = true)
    {
        ArgumentNullException.ThrowIfNull(request);
        bool allowReplacement = request.Replacement == BattleTargetReplacement.UseCurrentBattlePolicy && !nativeScriptState.DisableAutomaticTargetReplacement;
        IEnumerable<BattleCombatant> SidePopulation(BattleSide side)
        {
            return Roster(side).Where(actor => actor.Slot is not null).OrderBy(actor => actor.Slot!.Value.Position);
        }

        BattleCombatant[] ResolveSelection(BattleTargetSelection selection, out bool unavailable)
        {
            unavailable = false;
            switch (selection)
            {
                case BattleTargetSelection.None:
                    return [];
                case NativeBattleTargetRequestAdapter.DeferredOperands original:
                    var resolved = NativeBattleTargetRequestAdapter.ResolveDeferred(original, ReadOriginalTargetOccupant, reference => IsBattleTargetEligible(FindTargetActor(reference)!, request), allowReplacement);
                    unavailable = resolved.Unavailable;
                    return resolved.Targets.Select(reference => FindTargetActor(reference)!).ToArray();
                case BattleTargetSelection.SideGroup group:
                    IEnumerable<BattleCombatant> members = group.Side switch
                    {
                        BattleTargetSide.Allies => SidePopulation(BattleSide.Allies),
                        BattleTargetSide.Enemies => SidePopulation(BattleSide.Enemies),
                        _ => SidePopulation(BattleSide.Allies).Concat(SidePopulation(BattleSide.Enemies))
                    };
                    BattleCombatant[] grouped = members.Where(actor => IsBattleTargetEligible(actor, request)).ToArray();
                    unavailable = grouped.Length == 0;
                    return grouped;
                case BattleTargetSelection.RandomOnSide { SamplesOriginalSlots: true } originalRandom when sampleRandom:
                    return ResolveSelection(ChooseOriginalRandomActionTarget(originalRandom.Side), out unavailable);
                case BattleTargetSelection.RandomOnSide random:
                    BattleCombatant[] population = SidePopulation(random.Side).Where(actor => IsBattleTargetEligible(actor, request)).ToArray();
                    if (!sampleRandom || population.Length == 0)
                    {
                        unavailable = population.Length == 0;
                        return population;
                    }
                    return [population[NextRandomByte() % population.Length]];
                case BattleTargetSelection.Explicit exact:
                    BattleCombatant[] selected = exact.Actors.Select(FindTargetActor).OfType<BattleCombatant>().ToArray();
                    BattleCombatant[] eligible = selected.Where(actor => IsBattleTargetEligible(actor, request)).ToArray();
                    if (eligible.Length != 0)
                    {
                        return eligible;
                    }
                    if (selected.FirstOrDefault()?.Slot is { } slot &&
                        SelectBattleTargetFromSlot(slot, allowReplacement, actor => IsBattleTargetEligible(actor, request)) is { } replacement)
                    {
                        return [replacement];
                    }
                    unavailable = allowReplacement;
                    return request.Replacement == BattleTargetReplacement.UseCurrentBattlePolicy ? selected.Where(actor => actor.IsActive).ToArray() : [];
                default:
                    throw new InvalidDataException("Battle target request has no selection contract.");
            }
        }

        BattleCombatant[] actors = ResolveSelection(request.Selection, out bool targetUnavailable);
        if (sampleRandom)
        {
            nativeActionScratch = nativeActionScratch with { TargetUnavailableB0E = targetUnavailable };
        }
        return actors;
    }

    private BattleCombatant? SelectBattleTargetFromSlot(BattleRosterSlot slot, bool allowReplacement, Func<BattleCombatant, bool> eligible)
    {
        BattleCombatant? higher = null;
        BattleCombatant? lower = null;
        foreach (BattleCombatant actor in Roster(slot.Side))
        {
            if (actor.Slot is not { } current || !eligible(actor))
            {
                continue;
            }
            if (current == slot)
            {
                return actor;
            }
            if (allowReplacement)
            {
                if (current.Position > slot.Position && (higher is null || current.Position < higher.Slot!.Value.Position))
                {
                    higher = actor;
                }
                if (current.Position < slot.Position && (lower is null || current.Position > lower.Slot!.Value.Position))
                {
                    lower = actor;
                }
            }
        }
        return higher ?? lower;
    }

    private BattleTargetSelection ChooseOriginalRandomActionTarget(BattleSide side)
    {
        if (ReadNativeRandomActionTarget(side) is { } selected)
        {
            return selected.NativeActorIndex is int index
                ? NativeBattleTargetRequestAdapter.SelectOriginalSlot(NativeBattleSlots.Decode(index))
                : new BattleTargetSelection.Explicit([TargetActorReference(selected)]);
        }
        return side == BattleSide.Allies ? NativeBattleTargetRequestAdapter.EmptyOriginalSelection : NativeBattleTargetRequestAdapter.SelectOriginalSlot(BattleRosterSlot.Enemy(0));
    }

    private BattleCombatant? ReadNativeRandomActionTarget(BattleSide side)
    {
        BattleCombatant[] candidates = ReadNativeRandomActionTargetPopulation(side);
        return candidates.Length == 0 ? null : SampleNativeTarget(candidates, side);
    }

    private BattleCombatant[] ReadNativeRandomActionTargetPopulation(BattleSide side)
    {
        BattleCombatant[] allocated = Roster(side).Where(HasAiRosterSlot).ToArray();
        return allocated.Any(actor => (side != BattleSide.Allies || actor.IsActive) && (NativeSavedStatusBits(actor) & 5) == 0) ?
            allocated.Where(actor => (NativeSavedStatusBits(actor) & 1) == 0).ToArray() : [];
    }
}
