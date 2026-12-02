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
    private const uint AngelWingBeneficialStatuses = (1u << ((int)NativeStatusId.Haste - 16)) | (1u << ((int)NativeStatusId.Regen - 16)) |
        (1u << ((int)NativeStatusId.Protect - 16)) | (1u << ((int)NativeStatusId.Shell - 16)) | (1u << ((int)NativeStatusId.Reflect - 16)) |
        (1u << ((int)NativeStatusId.Aura - 16)) | (1u << ((int)NativeStatusId.Invincible - 16)) | (1u << ((int)NativeStatusId.Float - 16)) |
        (1u << ((int)NativeStatusId.Double - 16)) | (1u << ((int)NativeStatusId.Triple - 16));

    private readonly record struct AngelWingTacticScores(double EnemyUtility, double AllyUtility, double Damage, int? DebuffResistance, IReadOnlyList<BattleCombatant> DamagedEnemies);

    private sealed record AngelWingTacticOption(AngelWingTacticCast Cast, AngelWingElement Element, AngelWingTacticScores Scores);

    internal ImmutableArray<AngelWingTacticCast> PlanAngelWingTactics(BattleCombatant actor, AngelWingPolicy policy)
    {
        if ((NativeSavedStatusBits(actor) & 0x10) != 0)
        {
            return [];
        }

        ulong statuses = ReadAngelWingTacticStatuses(actor);
        AngelWingSequence? sequence = policy.Sequences.OrderByDescending(sequence => sequence.RequiredStatuses.Length)
            .FirstOrDefault(sequence => sequence.RequiredStatuses.All(status => (statuses & (1UL << (int)status)) != 0));
        if (sequence is null)
        {
            return [];
        }

        AngelWingTacticOption[] options = ReadAngelWingTacticOptions(actor, policy).ToArray();
        bool distinctAttackElements = sequence.Slots.Contains(AngelWingSpellSlot.ElementalAttack);
        AngelWingElement candidatesForElementalSlot = AngelWingElementMask(policy);
        HashSet<byte> usedSpells = [];
        HashSet<string> attackedEnemies = [];
        AngelWingElement usedElements = 0;
        int remainingAttackSlots = sequence.Slots.Count(slot => slot == AngelWingSpellSlot.Attack);
        ImmutableArray<AngelWingTacticCast>.Builder plan = ImmutableArray.CreateBuilder<AngelWingTacticCast>();

        foreach (AngelWingSpellSlot slot in sequence.Slots)
        {
            IEnumerable<AngelWingTacticOption> unused = options.Where(option => !usedSpells.Contains(option.Cast.SpellId));
            AngelWingSpellSlot castSlot = slot;
            AngelWingTacticOption? choice = slot switch
            {
                AngelWingSpellSlot.EnemyUtility => ChooseAngelWingEnemyUtility(unused),
                AngelWingSpellSlot.AllyUtility => unused.Where(option => option.Scores.AllyUtility > 0).MaxBy(option => option.Scores.AllyUtility),
                AngelWingSpellSlot.ElementalAttack => ChooseAttack(elemental: true),
                AngelWingSpellSlot.Attack => ChooseAttack(elemental: false),
                AngelWingSpellSlot.UtilityOrAttack => ChooseUtility() ?? ChooseOrdinaryAttack(),
                AngelWingSpellSlot.AttackOrUtility => ChooseOrdinaryAttack() ?? ChooseUtility(),
                _ => throw new InvalidDataException("Unknown Angel Wing spell slot.")
            };
            if (slot == AngelWingSpellSlot.Attack)
            {
                remainingAttackSlots--;
            }
            // An unavailable utility can become an extra attack while leaving enough distinct spells for the remaining attack slots.
            if (choice is null && sequence.FillMissingUtility && slot is AngelWingSpellSlot.EnemyUtility or AngelWingSpellSlot.AllyUtility &&
                unused.Where(option => option.Scores.Damage > 0).Select(option => option.Cast.SpellId).Distinct().Skip(remainingAttackSlots).Any())
            {
                choice = ChooseAttack(elemental: true);
                castSlot = choice is not null ? AngelWingSpellSlot.ElementalAttack : AngelWingSpellSlot.Attack;
                choice ??= ChooseAttack(elemental: false);
            }
            if (choice is null)
            {
                continue;
            }
            plan.Add(choice.Cast with { Slot = castSlot });
            usedSpells.Add(choice.Cast.SpellId);
            if (choice.Scores.Damage > 0)
            {
                usedElements |= choice.Element & candidatesForElementalSlot;
                if (choice.Cast.Targets.Selection is not BattleTargetSelection.RandomOnSide)
                {
                    attackedEnemies.UnionWith(choice.Scores.DamagedEnemies.Select(recipient => recipient.Id));
                }
            }

            AngelWingTacticOption? ChooseUtility()
            {
                AngelWingTacticOption? enemy = ChooseAngelWingEnemyUtility(unused);
                AngelWingTacticOption? ally = unused.Where(option => option.Scores.AllyUtility > 0).MaxBy(option => option.Scores.AllyUtility);
                if (enemy is not null && (ally is null || enemy.Scores.EnemyUtility >= ally.Scores.AllyUtility))
                {
                    castSlot = AngelWingSpellSlot.EnemyUtility;
                    return enemy;
                }
                castSlot = AngelWingSpellSlot.AllyUtility;
                return ally;
            }

            AngelWingTacticOption? ChooseOrdinaryAttack()
            {
                castSlot = AngelWingSpellSlot.Attack;
                return ChooseAttack(elemental: false);
            }

            AngelWingTacticOption? ChooseAttack(bool elemental)
            {
                return unused.Where(option => option.Scores.Damage > 0 && (!elemental || (option.Element & candidatesForElementalSlot) != 0) &&
                        (!(elemental || distinctAttackElements) || (option.Element & usedElements) == 0))
                    .OrderByDescending(option => elemental && policy.PreferDifferentEnemies && option.Scores.DamagedEnemies.Any(recipient => !attackedEnemies.Contains(recipient.Id)))
                    .ThenByDescending(option => option.Scores.Damage)
                    .FirstOrDefault();
            }
        }
        return plan.ToImmutable();
    }

    private static AngelWingTacticOption? ChooseAngelWingEnemyUtility(IEnumerable<AngelWingTacticOption> options)
    {
        IEnumerable<AngelWingTacticOption> useful = options.Where(option => option.Scores.EnemyUtility > 0);
        AngelWingTacticOption? debuff = useful.Where(option => option.Scores.DebuffResistance.HasValue)
            .OrderBy(option => option.Scores.DebuffResistance)
            .ThenByDescending(option => option.Scores.EnemyUtility)
            .FirstOrDefault();
        AngelWingTacticOption? dispel = useful.Where(option => !option.Scores.DebuffResistance.HasValue)
            .MaxBy(option => option.Scores.EnemyUtility);
        return dispel is null || debuff is not null && debuff.Scores.EnemyUtility >= dispel.Scores.EnemyUtility ? debuff : dispel;
    }

    private bool CanResolveAngelWingTacticCast(BattleCombatant actor, AngelWingTacticCast cast, BattleCombatant[] actualTargets, AngelWingPolicy policy)
    {
        BattleActionDefinition action = FindAction(BattleAbility.Magic, cast.SpellId);
        AngelWingTacticScores scores = ScoreAngelWingTacticTargets(actor, action, actualTargets, policy, randomTarget: false);
        return cast.Slot switch
        {
            AngelWingSpellSlot.EnemyUtility => scores.EnemyUtility > 0,
            AngelWingSpellSlot.AllyUtility => scores.AllyUtility > 0,
            AngelWingSpellSlot.ElementalAttack or AngelWingSpellSlot.Attack => scores.Damage > 0,
            _ => throw new InvalidDataException("Unknown Angel Wing spell slot.")
        };
    }

    private IEnumerable<AngelWingTacticOption> ReadAngelWingTacticOptions(BattleCombatant actor, AngelWingPolicy policy)
    {
        (NativeMagicStock[] inventory, _, NativeCharacterVitals? owner) = NativeAngelWingInventory(actor);
        HashSet<int> stocked = inventory.Where(stock => stock.SpellId != 0 && stock.Count > 0).Select(stock => (int)stock.SpellId).ToHashSet();
        if (stocked.Count == 0)
        {
            yield break;
        }

        foreach (BattleActionDefinition action in definition.ActionDefinitions.Where(action => action.Ability == BattleAbility.Magic && action.Available && stocked.Contains(action.Id)).OrderBy(action => action.Id))
        {
            if (action.NativeAction is not { TargetFlags: byte flags } native || !SupportsExpandedAngelWingTacticSpell(native) ||
                owner is not null && actor.MagicRecordId is int row && !MagicJunctionPolicy.CanAccess(owner, row, action.Id))
            {
                continue;
            }

            foreach (AngelWingTacticOption option in ReadAngelWingSpellOptions(actor, policy, action, flags))
            {
                yield return option;
            }
        }
    }

    private IEnumerable<AngelWingTacticOption> ReadAngelWingSpellOptions(BattleCombatant actor, AngelWingPolicy policy, BattleActionDefinition action, byte flags)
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
                yield return new(new((byte)action.Id, targets, TargetActorReference(anchor)), (AngelWingElement)action.NativeAction!.Element, scores);
            }
        }
    }

    private AngelWingTacticScores ScoreAngelWingTacticTargets(BattleCombatant actor, BattleActionDefinition action, BattleCombatant[] recipients, AngelWingPolicy policy, bool randomTarget)
    {
        BattleNativeAction native = action.NativeAction!;
        double enemyUtility = 0;
        double allyUtility = 0;
        double damage = 0;
        int? lowestResistance = null;
        List<BattleCombatant>? damagedEnemies = null;
        bool requiresElementalVulnerability = ((AngelWingElement)native.Element & AngelWingElementMask(policy)) != 0;
        for (int i = 0; i < recipients.Length; i++)
        {
            BattleCombatant target = recipients[i];
            if (NativeActionReflects(target, native))
            {
                continue;
            }
            // Random-on-side spells select one recipient per hit, using a uniform byte modulo the side count.
            double targetShare = randomTarget ? (1 + (255 - i) / recipients.Length) / 256.0 : 1;
            bool elementalImmunity = requiresElementalVulnerability && EffectiveNativeElementDefense(target, BitOperations.TrailingZeroCount((uint)native.Element)) >= 900;
            double removedBuffs = elementalImmunity ? 0 : ScoreAngelWingDispel(target, native);
            (double debuff, int? resistance) = elementalImmunity ? (0, null) : ScoreAngelWingDebuff(actor, target, native, policy);
            double support = elementalImmunity ? 0 : ScoreAngelWingSupport(actor, target, action, native, policy);
            double attack = ForecastAngelWingSpellDamage(actor, target, native);
            if (target.IsPlayer)
            {
                enemyUtility -= targetShare * (removedBuffs + debuff + Math.Max(0, attack));
                allyUtility += targetShare * support;
                damage -= targetShare * Math.Max(0, attack);
            }
            else
            {
                if (resistance is int percent && (lowestResistance is null || percent < lowestResistance.Value))
                {
                    lowestResistance = percent;
                }
                enemyUtility += targetShare * (removedBuffs + debuff - support);
                allyUtility -= targetShare * (support + removedBuffs + debuff + Math.Max(0, attack));
                damage += targetShare * attack;
                if (attack > 0)
                {
                    (damagedEnemies ??= []).Add(target);
                }
            }
        }
        return new(enemyUtility, allyUtility, damage, lowestResistance, damagedEnemies ?? []);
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
        if (!target.IsAlive || !native.UsesMagicDamageFormula || NativeMagicContactBlocked(native, NativeSavedStatusBits(target), NativeBattleStatusBits(target)))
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
            double value = status switch
            {
                NativeStatusId.Ko or NativeStatusId.Petrify or NativeStatusId.Eject => 1,
                NativeStatusId.Stop or NativeStatusId.Vit0 or NativeStatusId.Confuse => 0.45,
                NativeStatusId.Poison or NativeStatusId.Blind or NativeStatusId.Silence or NativeStatusId.Sleep or NativeStatusId.Slow or
                    NativeStatusId.Doom or NativeStatusId.Petrifying or NativeStatusId.Berserk or NativeStatusId.Zombie or NativeStatusId.Curse => 0.25,
                _ => 0
            };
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
        uint removed = native.AppliedBattleStatuses & NativeBattleStatusBits(target) & AngelWingBeneficialStatuses;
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
        return BitOperations.PopCount(removed) * target.CurrentHp * 0.3;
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

        double score = (BitOperations.PopCount((uint)removable.Saved) + BitOperations.PopCount(removable.Battle)) * target.MaximumHp * 0.25;
        if (native is { Power: 0, UsesMagicDamageFormula: true } &&
            !NativeMagicContactBlocked(native, NativeSavedStatusBits(target), NativeBattleStatusBits(target)))
        {
            uint newBuffs = native.AppliedBattleStatuses & AngelWingBeneficialStatuses & ~NativeBattleStatusBits(target);
            while (newBuffs != 0)
            {
                NativeStatusId status = (NativeStatusId)(16 + BitOperations.TrailingZeroCount(newBuffs));
                newBuffs &= newBuffs - 1;
                if (CanApplyAngelWingTacticStatus(actor, target, native, status, policy))
                {
                    score += target.MaximumHp * 0.2;
                }
            }
        }
        int missingHp = target.MaximumHp - target.CurrentHp;
        if (missingHp * 100L > target.MaximumHp * (long)policy.AllyMissingHpAbovePercent && ForecastRecoveryMagic(actor, target, action, angelWingTactics: true) is { ExpectedDamage: > 0 } healing)
        {
            score += Math.Min(missingHp, healing.ExpectedDamage);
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

    private static AngelWingElement AngelWingElementMask(AngelWingPolicy policy) => policy.Elements.Aggregate((AngelWingElement)0, (mask, element) => mask | element);

    private static ulong ReadAngelWingTacticStatuses(BattleCombatant actor) => ((ulong)NativeBattleStatusBits(actor) << 16) | NativeSavedStatusBits(actor);

    private static ulong AngelWingAppliedStatuses(BattleNativeAction native) => ((ulong)native.AppliedBattleStatuses << 16) | (uint)(native.Statuses0 & 0x7F);
}
