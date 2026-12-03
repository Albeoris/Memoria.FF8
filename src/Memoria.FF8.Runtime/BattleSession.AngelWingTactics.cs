using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF8.Runtime;

internal sealed record AngelWingTacticCast(byte SpellId, BattleTargetRequest Targets, BattleActorReference Anchor)
{
    internal ImmutableArray<BattleActorReference> SampledTargets { get; init; } = [];
    internal AngelWingSpellSlot Slot { get; init; }
}

public sealed partial class BattleSession
{
    internal ImmutableArray<AngelWingTacticCast> PlanAngelWingTactics(BattleCombatant actor, AngelWingPolicy policy)
    {
        if ((NativeSavedStatusBits(actor) & 0x10) != 0)
        {
            return [];
        }

        AngelWingSequence? sequence = AngelWingTacticPlanner.SelectSequence(policy, ReadAngelWingTacticStatuses(actor));
        if (sequence is null)
        {
            return [];
        }

        AngelWingTacticOption<AngelWingTacticCast>[] options = ReadAngelWingTacticOptions(actor, policy).ToArray();
        return AngelWingTacticPlanner.Plan(sequence, options, policy, (cast, slot) => cast with { Slot = slot });
    }

    private bool CanResolveAngelWingTacticCast(BattleCombatant actor, AngelWingTacticCast cast, BattleCombatant[] actualTargets, AngelWingPolicy policy)
    {
        BattleActionDefinition action = FindAction(BattleAbility.Magic, cast.SpellId);
        AngelWingTacticScores scores = ScoreAngelWingTacticTargets(actor, action, actualTargets, policy, randomTarget: false);
        return AngelWingTacticPlanner.IsUseful(scores, cast.Slot);
    }

    private IEnumerable<AngelWingTacticOption<AngelWingTacticCast>> ReadAngelWingTacticOptions(BattleCombatant actor, AngelWingPolicy policy)
    {
        (NativeMagicStock[] inventory, _, NativeCharacterVitals? owner) = NativeAngelWingInventory(actor);
        HashSet<int> stocked = inventory.Where(stock => stock.SpellId != 0 && stock.Count > 0).Select(stock => (int)stock.SpellId).ToHashSet();
        if (stocked.Count == 0)
        {
            yield break;
        }

        foreach (BattleActionDefinition action in definition.ActionDefinitions.Where(action => action.Ability == BattleAbility.Magic && action.Available && stocked.Contains(action.Id)).OrderBy(action => action.Id))
        {
            if (action.NativeAction is not { TargetFlags: byte flags } native || !NativeBattleAngelWingRules.SupportsTacticSpell(native) ||
                owner is not null && actor.MagicRecordId is int row && !MagicJunctionPolicy.CanAccess(owner, row, action.Id))
            {
                continue;
            }

            foreach (AngelWingTacticOption<AngelWingTacticCast> option in ReadAngelWingSpellOptions(actor, policy, action, flags))
            {
                yield return option;
            }
        }
    }

    private IEnumerable<AngelWingTacticOption<AngelWingTacticCast>> ReadAngelWingSpellOptions(BattleCombatant actor, AngelWingPolicy policy, BattleActionDefinition action, byte flags)
    {
        HashSet<BattleTargetSelection> groups = [];
        foreach (BattleCombatant selected in Roster(BattleSide.Enemies).Concat(Roster(BattleSide.Allies)).Where(selected => IsValidSelectedActionTarget(actor, action, selected)))
        {
            BattleTargetRequest targets = CreatePlayerTargetRequest(actor, selected, flags, BattleTargetReplacement.None);
            bool randomTarget = targets.Selection is BattleTargetSelection.RandomOnSide;
            if (targets.Selection is not BattleTargetSelection.Explicit && !groups.Add(targets.Selection))
            {
                continue;
            }

            BattleCombatant[] recipients = ResolveBattleTargets(targets, sampleRandom: false);
            if (recipients.Length == 0)
            {
                continue;
            }

            AngelWingTacticScores scores = ScoreAngelWingTacticTargets(actor, action, recipients, policy, randomTarget);
            if (scores.EnemyUtility > 0 || scores.AllyUtility > 0 || scores.Damage > 0)
            {
                BattleCombatant anchor = recipients.Contains(selected) ? selected : recipients[0];
                yield return new((byte)action.Id, new((byte)action.Id, targets, TargetActorReference(anchor)), randomTarget, (AngelWingElement)action.NativeAction!.Element, scores);
            }
        }
    }

    private AngelWingTacticScores ScoreAngelWingTacticTargets(BattleCombatant actor, BattleActionDefinition action, BattleCombatant[] recipients, AngelWingPolicy policy, bool randomTarget)
    {
        BattleNativeAction native = action.NativeAction!;
        bool requiresElementalVulnerability = ((AngelWingElement)native.Element & AngelWingTacticPlanner.ElementMask(policy)) != 0;
        return AngelWingTacticPlanner.ScoreTargets(recipients, Score, randomTarget);

        AngelWingRecipientScore Score(BattleCombatant target)
        {
            if (NativeActionReflects(target, native))
            {
                return new(target.Id, target.IsPlayer, 0, 0, null, 0, 0);
            }

            bool elementalImmunity = requiresElementalVulnerability && EffectiveNativeElementDefense(target, BitOperations.TrailingZeroCount((uint)native.Element)) >= 900;
            double removedBuffs = elementalImmunity ? 0 : ScoreAngelWingDispel(target, native);
            (double debuff, int? resistance) = elementalImmunity ? (0, null) : ScoreAngelWingDebuff(actor, target, native, policy);
            double support = elementalImmunity ? 0 : ScoreAngelWingSupport(actor, target, action, native, policy);
            double attack = ForecastAngelWingSpellDamage(actor, target, native);
            return new(target.Id, target.IsPlayer, removedBuffs, debuff, resistance, support, attack);
        }
    }

    private double ForecastAngelWingSpellDamage(BattleCombatant actor, BattleCombatant target, BattleNativeAction native)
    {
        if (!target.IsAlive || native is not { Power: > 0, AttackType: 2 or 8 or 22 or 26 } ||
            NativeMagicContactBlocked(native, NativeSavedStatusBits(target), NativeBattleStatusBits(target)))
        {
            return 0;
        }
        if (native.AttackType == 26 && target.Level % (native.Hit ?? 255) != 0)
        {
            return 0;
        }

        uint statuses = NativeBattleStatusBits(target);
        int spirit = NativeMagicDamageSpirit(target, NativeSavedStatusBits(target), statuses);
        int minimum = (native.AttackFlags & 8) != 0 ? -60_000 : -9_999;
        int maximum = NativePrimaryDamageLimit(native.AttackFlags);
        BattleDamageForecast forecast = BattleActionForecaster.FromNativePhases(draw =>
        {
            int damage = native.AttackType == 8
                ? ForecastMagicMitigation(target, native, ReadNativePercentageDamage(actor, target, native, PrepareNativeFormulaOperands(actor, native).Power, level: 0).Damage, statuses)
                : ForecastMagicHit(actor, target, native, actor.Magic, spirit, statuses, draw());
            return Math.Clamp(damage * 5, minimum, maximum);
        }, target.CurrentHp);
        return forecast.ExpectedDamage * native.HitCount;
    }

    private (double Score, int? LowestResistance) ScoreAngelWingDebuff(BattleCombatant actor, BattleCombatant target, BattleNativeAction native, AngelWingPolicy policy)
    {
        if (!target.IsAlive || !NativeBattleAngelWingRules.CanAddTacticStatuses(native) || NativeMagicContactBlocked(native, NativeSavedStatusBits(target), NativeBattleStatusBits(target)))
        {
            return (0, null);
        }

        double score = 0;
        int? lowestResistance = null;
        ulong statuses = AngelWingAppliedStatuses(native) & ~ReadAngelWingTacticStatuses(target);
        while (statuses != 0)
        {
            NativeStatusId status = (NativeStatusId)BitOperations.TrailingZeroCount(statuses);
            statuses &= statuses - 1;
            double value = AngelWingTacticPlanner.DebuffWeight(status);
            if (value > 0 && StatusResistancePercent(target, status) is int resistance && resistance < policy.EnemyStatusResistanceBelowPercent && CanApplyAngelWingTacticStatus(actor, target, native, status, policy))
            {
                score += value * target.CurrentHp;
                lowestResistance = Math.Min(lowestResistance ?? resistance, resistance);
            }
        }
        return (score, lowestResistance);
    }

    private static double ScoreAngelWingDispel(BattleCombatant target, BattleNativeAction native)
    {
        if (!target.IsAlive || native is not { AttackType: 3 or 4 or 21 or 25 or 32 } ||
            native.AttackType is 3 or 21 && !native.IgnoresImmunity &&
                ((NativeBattleStatusBits(target) & 0x200000) != 0 || native.HasEarthElement && HasNativeFloat(NativeBattleStatusBits(target))) ||
            native.AttackType is 4 or 25 or 32 && ((native.Hit ?? 255) <= 1 || native.StatusAttack <= 1))
        {
            return 0;
        }
        uint removed = native.AppliedBattleStatuses & NativeBattleStatusBits(target) & AngelWingTacticPlanner.BeneficialStatuses;
        if (!target.IsPlayer && target.NativeTemplate?.NativeStatusAllocation is { } allocation)
        {
            removed &= ~(allocation.Battle & 0x2000u);
        }
        for (int bit = 0; bit < 14; bit++)
        {
            if ((removed & (1u << bit)) != 0 && target.NativeStatusTimers[bit] == -1111)
            {
                removed &= ~(1u << bit);
            }
        }
        return AngelWingTacticPlanner.DispelValue(removed, target.CurrentHp);
    }

    private double ScoreAngelWingSupport(BattleCombatant actor, BattleCombatant target, BattleActionDefinition action, BattleNativeAction native, AngelWingPolicy policy)
    {
        BattleStatusPresentation removable = ReadRemovableRecoveryStatuses(target.Id, action);
        if (!target.IsAlive)
        {
            return (removable.Saved & 1) != 0
                ? target.MaximumHp + (native.AttackType == 6 ? target.MaximumHp : Math.Max(1, target.MaximumHp / definition.Tuning.BattleMinorRevivalDivisor))
                : 0;
        }

        uint applicableBuffs = 0;
        if (native is { Power: 0, UsesMagicDamageFormula: true } &&
            !NativeMagicContactBlocked(native, NativeSavedStatusBits(target), NativeBattleStatusBits(target)))
        {
            uint newBuffs = native.AppliedBattleStatuses & AngelWingTacticPlanner.BeneficialStatuses & ~NativeBattleStatusBits(target);
            while (newBuffs != 0)
            {
                NativeStatusId status = (NativeStatusId)(16 + BitOperations.TrailingZeroCount(newBuffs));
                newBuffs &= newBuffs - 1;
                if (CanApplyAngelWingTacticStatus(actor, target, native, status, policy))
                {
                    applicableBuffs |= 1u << ((int)status - 16);
                }
            }
        }
        double score = AngelWingTacticPlanner.SupportValue(removable.Saved, removable.Battle, applicableBuffs, target.MaximumHp);
        if (AngelWingTacticPlanner.HealValue(target.CurrentHp, target.MaximumHp, 1, policy) > 0 && ForecastRecoveryMagic(actor, target, action, angelWingTactics: true) is { ExpectedDamage: > 0 } healing)
        {
            score += AngelWingTacticPlanner.HealValue(target.CurrentHp, target.MaximumHp, healing.ExpectedDamage, policy);
        }
        return score;
    }

    private bool CanApplyAngelWingTacticStatus(BattleCombatant actor, BattleCombatant target, BattleNativeAction native, NativeStatusId status, AngelWingPolicy policy)
    {
        ushort saved = NativeSavedStatusBits(target);
        uint battle = NativeBattleStatusBits(target);
        NativeStatusId semanticStatus = status == NativeStatusId.Invincible && UsesDoubleStatusAlias ? NativeStatusId.Double : status;
        if (HasNativeAngelWing(target) && policy.BlockedIncomingStatuses.Contains(semanticStatus) ||
            semanticStatus == NativeStatusId.Invincible && (!target.IsPlayer || HasUsedInvincibility(target)) ||
            policy.ExcludedUtilityStatuses.Contains(semanticStatus) || BlocksAuthoredStatus(battle, status) ||
            (saved & 0x40) != 0 && status is NativeStatusId.Ko or NativeStatusId.Doom ||
            (battle & 0x2000000) != 0 && status is NativeStatusId.Silence or NativeStatusId.Berserk or NativeStatusId.Confuse)
        {
            return false;
        }
        int bit = (int)status;
        int resistanceIndex = bit < 16 ? bit : bit - 8;
        byte chance = ResolveWeaponMagicPower(actor, native).StatusChance;
        return (chance == 255 || target.NativeStatusResistances.Count == 40) &&
            NativeStatusChanceSucceeds(target, resistanceIndex, actor.Magic, EffectiveStat(target, BattleStatId.Spirit), chance, null, status == NativeStatusId.Ko ? DeathResistanceBonus(target) : 0);
    }


    private static ulong ReadAngelWingTacticStatuses(BattleCombatant actor) => ((ulong)NativeBattleStatusBits(actor) << 16) | NativeSavedStatusBits(actor);

    private static ulong AngelWingAppliedStatuses(BattleNativeAction native) => ((ulong)native.AppliedBattleStatuses << 16) | (uint)(native.Statuses0 & 0x7F);
}
