using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record CrossoverAngelWingCast(byte Spell, int Anchor, AngelWingSpellSlot Slot = AngelWingSpellSlot.Attack);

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

    private ImmutableArray<CrossoverAngelWingCast> PlanAngelWingTactics(AngelWingPolicy policy)
    {
        ushort saved = host.GetOriginSavedStatuses(ActorSlot);
        if ((saved & (1u << (int)NativeStatusId.Silence)) != 0)
        {
            return [];
        }
        ulong statuses = ((ulong)host.GetOriginBattleStatuses(ActorSlot) << 16) | saved;
        if (AngelWingTacticPlanner.SelectSequence(policy, statuses) is not { } sequence)
        {
            return [];
        }

        var options = encounter.Working.GetMagicInventory(kit.RecordRow)
            .Where(stock => stock.Count > 0 && MagicJunctionPolicy.CanAccess(encounter.Working, kit.RecordRow, stock.SpellId))
            .OrderBy(stock => stock.SpellId)
            .Select(stock => ReadSupportedAngelWingSpell(stock.SpellId))
            .OfType<BattleNativeAction>()
            .Where(NativeBattleAngelWingRules.SupportsTacticSpell)
            .SelectMany(action => ReadAngelWingOptions(action, policy))
            .ToArray();
        return AngelWingTacticPlanner.Plan(sequence, options, policy, (cast, slot) => cast with { Slot = slot });
    }

    private IEnumerable<AngelWingTacticOption<CrossoverAngelWingCast>> ReadAngelWingOptions(BattleNativeAction action, AngelWingPolicy policy)
    {
        byte flags = action.TargetFlags!.Value;
        bool randomTarget = (flags & 2) != 0;
        byte spell = checked((byte)action.ActionId);
        var seen = new HashSet<ushort>();
        var recipientScores = new Dictionary<int, AngelWingRecipientScore>();
        foreach (Ff7BattleActorState actor in host.Actors.OrderBy(actor => actor.Actor.Slot < 3).ThenBy(actor => actor.Actor.Slot))
        {
            int anchor = actor.Actor.Slot;
            ushort targets = ReadAngelWingTargets(action, anchor);
            if (targets == 0 || !seen.Add(targets))
            {
                continue;
            }
            AngelWingTacticScores scores = ScoreAngelWingTargets(action, targets, policy, randomTarget, recipientScores);
            if (scores.EnemyUtility > 0 || scores.AllyUtility > 0 || scores.Damage > 0)
            {
                yield return new(spell, new(spell, anchor), randomTarget, (AngelWingElement)action.Element, scores);
            }
        }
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

    private AngelWingTacticScores ScoreAngelWingTargets(BattleNativeAction action, ushort targets, AngelWingPolicy policy, bool randomTarget, Dictionary<int, AngelWingRecipientScore>? recipientScores = null)
    {
        Ff7BattleGuestPhysicalHit hit = AmplifyAngelWingMagic(action, DescribeOriginAction(action), tactics: true);
        Ff7BattleAiActor[] recipients = host.Actors.Where(actor => (targets & (1 << actor.Actor.Slot)) != 0).Select(actor => actor.Actor).ToArray();
        return AngelWingTacticPlanner.ScoreTargets(recipients, ReadScore, randomTarget);

        AngelWingRecipientScore ReadScore(Ff7BattleAiActor target)
        {
            if (recipientScores is not null && recipientScores.TryGetValue(target.Slot, out AngelWingRecipientScore cached))
            {
                return cached;
            }
            AngelWingRecipientScore score = ScoreAngelWingRecipient(action, hit, target, policy);
            recipientScores?.Add(target.Slot, score);
            return score;
        }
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
        double damage = 0;
        double healing = 0;
        double revivals = 0;
        ushort addedSaved = 0;
        ushort removedSaved = 0;
        uint addedBattle = 0;
        uint removedBattle = 0;
        for (int phase = 0; phase < 256; phase++)
        {
            phaseState.Indices.AsSpan().Fill((byte)phase);
            random.Restore(phaseState);
            Ff7BattleActionReceipt receipt = Ff7NativeBattleActionResolver.ResolveGuestContact(context.Source, context.SourceVitals, context.Target, context.TargetVitals, context.Attack, hit.StatusRecord, random, sameActor, resistances, battle, context.SourceVitals.OriginSavedStatuses, context.TargetVitals.OriginSavedStatuses);
            if (action is { Power: > 0, AttackType: 2 or 8 or 22 or 26 })
            {
                damage += receipt.Damage.Damage;
            }
            if (action.AttackType is 3 or 4 or 21 or 25 or 32)
            {
                healing += Math.Max(0, -receipt.Damage.Damage);
            }
            if (target.HitPoints == 0 && receipt.Target.Hp > 0)
            {
                revivals += target.MaxHitPoints + receipt.Target.Hp;
            }
            addedSaved |= (ushort)(Ff7GuestBattleStatuses.ToOrigin(receipt.AddedStatuses) | receipt.AddedOriginSavedStatuses);
            addedBattle |= Ff7GuestBattleStatuses.ToOriginBattle(receipt.AddedStatuses) | receipt.AddedOriginBattleStatuses | (receipt.AddedParameterStatus?.SourceStatusMask ?? 0);
            removedSaved |= (ushort)(Ff7GuestBattleStatuses.ToOrigin(receipt.RemovedStatuses) | receipt.RemovedOriginSavedStatuses);
            removedBattle |= Ff7GuestBattleStatuses.ToOriginBattle(receipt.RemovedStatuses) | receipt.RemovedOriginBattleStatuses | receipt.RemovedParameterStatus;
        }
        foreach (NativeStatusId status in policy.ExcludedUtilityStatuses)
        {
            if ((int)status >= 16)
            {
                addedBattle &= ~(1u << ((int)status - 16));
            }
        }
        bool elementalImmunity = ((AngelWingElement)action.Element & AngelWingTacticPlanner.ElementMask(policy)) != 0 &&
            context.Attack.Affinity is Ff7BattleDamageAffinity.Nullify or Ff7BattleDamageAffinity.Absorb;
        if (elementalImmunity)
        {
            return new(identity, ally, 0, 0, null, 0, damage * action.HitCount / 256);
        }

        double dispel = AngelWingTacticPlanner.DispelValue(removedBattle, target.HitPoints);
        double support = AngelWingTacticPlanner.SupportValue(removedSaved, removedBattle, action.Power == 0 ? addedBattle : 0, target.MaxHitPoints) +
            AngelWingTacticPlanner.HealValue(target.HitPoints, target.MaxHitPoints, healing / 256, policy) + revivals / 256;
        double debuff = 0;
        int? lowestResistance = null;
        if (NativeBattleAngelWingRules.CanAddTacticStatuses(action))
        {
            ulong added = ((ulong)addedBattle << 16) | addedSaved;
            while (added != 0)
            {
                int bit = BitOperations.TrailingZeroCount(added);
                added &= added - 1;
                NativeStatusId status = (NativeStatusId)bit;
                double weight = AngelWingTacticPlanner.DebuffWeight(status);
                int resistance = resistances is { Length: 40 } values ? values[bit < 16 ? bit : bit - 8] - 100 : 0;
                if (weight > 0 && resistance < policy.EnemyStatusResistanceBelowPercent && !policy.ExcludedUtilityStatuses.Contains(status))
                {
                    debuff += weight * target.HitPoints;
                    lowestResistance = Math.Min(lowestResistance ?? resistance, resistance);
                }
            }
        }
        return new(identity, ally, dispel, debuff, lowestResistance, support, damage * action.HitCount / 256);
    }

    private bool AdvanceAngelWingTactics(AngelWingPolicy policy, bool recheckTargets = true)
    {
        while (!angelWingPending.IsEmpty)
        {
            CrossoverAngelWingCast cast = angelWingPending[0];
            angelWingPending = angelWingPending.RemoveAt(0);
            if (ReadSupportedAngelWingSpell(cast.Spell) is not { } action ||
                encounter.Working.GetMagicCount(kit.RecordRow, cast.Spell) == 0 || !MagicJunctionPolicy.CanAccess(encounter.Working, kit.RecordRow, cast.Spell))
            {
                continue;
            }
            if (recheckTargets)
            {
                byte flags = action.TargetFlags!.Value;
                bool random = (flags & 2) != 0;
                ushort targets = ReadAngelWingTargets(action, cast.Anchor);
                if (targets == 0 || !AngelWingTacticPlanner.IsUseful(ScoreAngelWingTargets(action, targets, policy, random), cast.Slot))
                {
                    if (cast.Slot != AngelWingSpellSlot.Attack || (flags & 0x32) != 0x10 ||
                        ReadAngelWingOptions(action, policy).Where(option => option.Scores.Damage > 0).MaxBy(option => option.Scores.Damage) is not { } replacement)
                    {
                        continue;
                    }
                    cast = replacement.Cast;
                }
            }
            angelWingCurrent = cast;
            processTarget = checked((ushort)(1 << cast.Anchor));
            SelectProcessAction(2, cast.Spell);
            return true;
        }
        return false;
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
