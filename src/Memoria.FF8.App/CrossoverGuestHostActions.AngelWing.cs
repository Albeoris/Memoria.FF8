using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using Memoria.Battle;
using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record CrossoverAngelWingTurn(byte? Spell, int Anchor, bool Queued, bool Cancelling, CrossoverAngelWingCast? Current, ImmutableArray<CrossoverAngelWingCast> Pending, ImmutableArray<int> ParticipantSlots);

internal sealed partial class CrossoverGuestHostActions
{
    private ImmutableArray<CrossoverAngelWingCast> angelWingPending = [];
    private CrossoverAngelWingCast? angelWingCurrent;
    private ImmutableArray<int> restoredAngelWingParticipantSlots = [];

    private BattleNativeAction? ReadAngelWingSpell(ushort spell)
    {
        return assets.NativeActions.FirstOrDefault(action => action.Command == 2 && action.ActionId == spell);
    }

    private BattleNativeAction? ReadSupportedAngelWingSpell(ushort spell)
    {
        BattleNativeAction? action = ReadAngelWingSpell(spell);
        return action is not null && CrossoverBattleAbilityRules.UnsupportedReason(action) is null ? action : null;
    }

    private string? AngelWingUnavailableReason()
    {
        return encounter.AngelWingRules?.Weapons is { } weights && !weights.CanSelectSpell(kit.Weapon, ReadSupportedAngelWingSpell)
            ? "The equipped weapon has no supported Angel Wing spell table."
            : null;
    }

    private CrossoverAngelWingTactics AngelWingTactics(AngelWingPolicy policy)
    {
        IEnumerable<int> anchors = host.Actors.Select(actor => actor.Actor.Slot).OrderBy(slot => slot < 3).ThenBy(slot => slot);
        return new(encounter.Working, kit.RecordRow, policy, ReadSupportedAngelWingSpell, anchors, ReadAngelWingTargets, Forecast);

        AngelWingRecipientScore Forecast(BattleNativeAction action, int slot, ushort targets)
        {
            Ff7BattleGuestPhysicalHit hit = AmplifyAngelWingMagic(action, DescribeOriginAction(action), tactics: true);
            return ScoreAngelWingRecipient(action, hit, host.Actors.Single(actor => actor.Actor.Slot == slot).Actor, policy);
        }
    }

    private ImmutableArray<CrossoverAngelWingCast> PlanAngelWingTactics(AngelWingPolicy policy)
    {
        ulong statuses = ((ulong)host.GetOriginBattleStatuses(ActorSlot) << 16) | host.GetOriginSavedStatuses(ActorSlot);
        return AngelWingTactics(policy).Plan(statuses);
    }

    private ushort ReadAngelWingTargets(BattleNativeAction action, int anchor)
    {
        byte flags = action.TargetFlags!.Value;
        Ff7BattleActorState? selected = host.Actors.FirstOrDefault(actor => actor.Actor.Slot == anchor);
        bool Legal(Ff7BattleActorState actor) => AbilityTargetIsLegal(flags, actor.Actor, host.GetOriginSavedStatuses(actor.Actor.Slot), AllowsPetrifiedTarget(action));
        if (selected is null || !Legal(selected) || NativeBattleLimitRules.IsFixedAllyTarget(flags) && anchor != ActorSlot ||
            (flags & 0x30) != 0x20 && !NativeBattleLimitRules.CanSelectEitherSide(flags) && (anchor >= 4) != ((flags & 0x40) != 0))
        {
            return 0;
        }

        if ((flags & 2) != 0)
        {
            bool enemy = (flags & 0x30) == 0x20 || anchor >= 4;
            return checked((ushort)host.Actors.Where(actor => (actor.Actor.Slot >= 4) == enemy && Legal(actor)).Aggregate(0, (mask, actor) => mask | (1 << actor.Actor.Slot)));
        }
        return AbilityTargetMask(action, anchor);
    }

    private Ff7BattleGuestPhysicalHit AmplifyAngelWingMagic(BattleNativeAction action, Ff7BattleGuestPhysicalHit hit, bool tactics)
    {
        int? multiplier = NativeBattleAngelWingRules.DamageMultiplier(action, assets.NativeDamageStages, !tactics || !hit.Attack.Healing);
        return multiplier is int value ? hit with { Attack = hit.Attack with { OriginDamageMultiplier = value } } : hit;
    }

    private AngelWingRecipientScore ScoreAngelWingRecipient(BattleNativeAction action, Ff7BattleGuestPhysicalHit hit, Ff7BattleAiActor target, AngelWingPolicy policy)
    {
        Ff7BattleGuestContactContext context = host.GuestContactContext(ActorSlot, target.Slot, hit, physical: false);
        ImmutableArray<byte>? resistances = host.GetGuestProjection(target.Slot)?.OriginStatusResistances;
        uint battle = host.GetOriginBattleStatuses(target.Slot);
        return ForecastAngelWingRecipient(action, hit, target, context, resistances, battle, target.Slot == ActorSlot, policy);
    }

    internal static AngelWingRecipientScore ForecastAngelWingRecipient(BattleNativeAction action, Ff7BattleGuestPhysicalHit hit, Ff7BattleAiActor target, Ff7BattleGuestContactContext context, ImmutableArray<byte>? resistances, uint battle, bool sameActor, AngelWingPolicy policy)
    {
        string identity = target.Slot.ToString(CultureInfo.InvariantCulture);
        bool ally = target.Slot < 3;
        if ((target.Statuses & Ff7NativeBattleStatuses.Reflect) != 0 && hit.Attack.Reflectable)
        {
            return new(identity, ally, 0, 0, null, 0, 0);
        }

        Ff7BattleRngState phaseState = new(new byte[8]);
        Ff7BattleRng random = new(context.RandomKernel.Span, phaseState);
        CombatForecastSamples samples = new();
        for (int phase = 0; phase < CombatForecastSamples.Phases; phase++)
        {
            phaseState.Indices.AsSpan().Fill((byte)phase);
            random.Restore(phaseState);
            Ff7BattleActionReceipt receipt = Ff7NativeBattleActionResolver.ResolveGuestContact(context.Source, context.SourceVitals, context.Target, context.TargetVitals, context.Attack, hit.StatusRecord, random, sameActor, resistances, battle, context.SourceVitals.OriginSavedStatuses, context.TargetVitals.OriginSavedStatuses);
            ushort addedSaved = (ushort)(Ff7GuestBattleStatuses.ToOrigin(receipt.AddedStatuses) | receipt.AddedOriginSavedStatuses);
            uint addedBattle = Ff7GuestBattleStatuses.ToOriginBattle(receipt.AddedStatuses) | receipt.AddedOriginBattleStatuses | (receipt.AddedParameterStatus?.SourceStatusMask ?? 0);
            ushort removedSaved = (ushort)(Ff7GuestBattleStatuses.ToOrigin(receipt.RemovedStatuses) | receipt.RemovedOriginSavedStatuses);
            uint removedBattle = Ff7GuestBattleStatuses.ToOriginBattle(receipt.RemovedStatuses) | receipt.RemovedOriginBattleStatuses | receipt.RemovedParameterStatus;
            samples.Add(receipt.Damage.Damage, target.HitPoints == 0 ? receipt.Target.Hp : 0, target.MaxHitPoints, (ulong)addedBattle << 16 | addedSaved, (ulong)removedBattle << 16 | removedSaved);
        }
        bool blocked = context.Attack.Affinity is Ff7BattleDamageAffinity.Nullify or Ff7BattleDamageAffinity.Absorb;
        return CrossoverAngelWingTactics.ScoreRecipient(action, policy, target.Slot, ally, target.HitPoints, target.MaxHitPoints, samples.Result(blocked),
            bit => resistances is { Length: 40 } values ? values[bit < 16 ? bit : bit - 8] - 100 : 0);
    }

    private bool AdvanceAngelWingTactics(AngelWingPolicy policy, bool recheckTargets = true)
    {
        if (AngelWingTactics(policy).Next(ref angelWingPending, recheckTargets) is not { } cast)
        {
            return false;
        }
        angelWingCurrent = cast;
        processTarget = checked((ushort)(1 << cast.Anchor));
        SelectProcessAction(2, cast.Spell);
        return true;
    }

    private CrossoverAngelWingTurn? CaptureAngelWingTurn()
    {
        if (!angelWingCast && !angelWingFallback)
        {
            return null;
        }
        ImmutableArray<int> slots = restoredAngelWingParticipantSlots.IsEmpty ? processParticipantBindings.Select(binding => binding.HostSlot).ToImmutableArray() : restoredAngelWingParticipantSlots;
        return new((byte?)processAction?.ActionId, BitOperations.TrailingZeroCount((uint)processTarget), processActionQueued, processCancelling, angelWingCurrent, angelWingPending, slots);
    }

    private void RestoreAngelWingTurn(CrossoverAngelWingTurn? turn)
    {
        if (turn is null)
        {
            return;
        }
        HashSet<int> hostSlots = host.Actors.Select(actor => actor.Actor.Slot).ToHashSet();
        if (!angelWing || !hostSlots.Contains(turn.Anchor) || turn.ParticipantSlots.IsDefault || turn.Pending.IsDefault || turn.Pending.Length >= AngelWingPolicy.MaxSlots ||
            turn.ParticipantSlots.Distinct().Count() != turn.ParticipantSlots.Length || turn.ParticipantSlots.Any(slot => slot == ActorSlot || !hostSlots.Contains(slot)) ||
            turn.Spell is byte selected && ReadSupportedAngelWingSpell(selected) is null ||
            turn.Current is { } current && (current.Spell != turn.Spell || current.Anchor != turn.Anchor || !ValidTacticCast(current)) ||
            turn.Current is null && !turn.Pending.IsEmpty ||
            turn.Current is not null && encounter.AngelWingRules?.Tactics is null ||
            turn.Pending.Any(cast => !ValidTacticCast(cast) || cast.Spell == turn.Spell) ||
            turn.Pending.Select(cast => cast.Spell).Distinct().Count() != turn.Pending.Length)
        {
            throw new InvalidDataException("The saved Angel Wing turn does not belong to the current guest or encounter policy.");
        }
        if (turn.Spell is byte spell)
        {
            SelectProcessAction(2, spell);
        }
        angelWingCast = turn.Spell.HasValue;
        angelWingFallback = !angelWingCast;
        mixedProcessActive = true;
        processClock = host.Tick;
        processTarget = checked((ushort)(1 << turn.Anchor));
        processActionQueued = turn.Queued;
        processCancelling = turn.Cancelling;
        angelWingCurrent = turn.Current;
        angelWingPending = turn.Pending;
        restoredAngelWingParticipantSlots = turn.ParticipantSlots;

        bool ValidTacticCast(CrossoverAngelWingCast? cast)
        {
            return cast is not null && hostSlots.Contains(cast.Anchor) &&
                cast.Slot is AngelWingSpellSlot.EnemyUtility or AngelWingSpellSlot.AllyUtility or AngelWingSpellSlot.Attack or AngelWingSpellSlot.ElementalAttack &&
                NativeBattleAngelWingRules.SupportsTacticSpell(ReadSupportedAngelWingSpell(cast.Spell));
        }
    }
}
