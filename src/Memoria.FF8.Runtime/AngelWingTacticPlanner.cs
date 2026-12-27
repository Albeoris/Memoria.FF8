using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF8.Runtime;

public readonly record struct AngelWingTacticScores(double EnemyUtility, double AllyUtility, double Damage, int? DebuffResistance, IReadOnlyList<string> DamagedEnemies);

public readonly record struct AngelWingRecipientScore(string Identity, bool IsAlly, double RemovedBuffs, double Debuff, int? DebuffResistance, double Support, double Damage);

public sealed record AngelWingTacticOption<TCast>(byte SpellId, TCast Cast, bool RandomTarget, AngelWingElement Element, AngelWingTacticScores Scores);

public static class AngelWingTacticPlanner
{
    public const uint BeneficialStatuses = (1u << ((int)NativeStatusId.Haste - 16)) | (1u << ((int)NativeStatusId.Regen - 16)) |
        (1u << ((int)NativeStatusId.Protect - 16)) | (1u << ((int)NativeStatusId.Shell - 16)) | (1u << ((int)NativeStatusId.Reflect - 16)) |
        (1u << ((int)NativeStatusId.Aura - 16)) | (1u << ((int)NativeStatusId.Invincible - 16)) | (1u << ((int)NativeStatusId.Float - 16)) |
        (1u << ((int)NativeStatusId.Double - 16)) | (1u << ((int)NativeStatusId.Triple - 16));

    public static double DebuffWeight(NativeStatusId status)
    {
        return status switch
        {
            NativeStatusId.Ko or NativeStatusId.Petrify or NativeStatusId.Eject => 1,
            NativeStatusId.Stop or NativeStatusId.Vit0 or NativeStatusId.Confuse => 0.45,
            NativeStatusId.Poison or NativeStatusId.Blind or NativeStatusId.Silence or NativeStatusId.Sleep or NativeStatusId.Slow or
                NativeStatusId.Doom or NativeStatusId.Petrifying or NativeStatusId.Berserk or NativeStatusId.Zombie or NativeStatusId.Curse => 0.25,
            _ => 0
        };
    }

    public static double DispelValue(uint removedBattleStatuses, long hitPoints)
    {
        return BitOperations.PopCount(removedBattleStatuses & BeneficialStatuses) * hitPoints * 0.3;
    }

    public static double SupportValue(ushort removedSavedStatuses, uint removedBattleStatuses, uint addedBattleStatuses, long maximumHp)
    {
        return (BitOperations.PopCount((uint)removedSavedStatuses) + BitOperations.PopCount(removedBattleStatuses)) * maximumHp * 0.25 +
            BitOperations.PopCount(addedBattleStatuses & BeneficialStatuses) * maximumHp * 0.2;
    }

    public static double HealValue(long hitPoints, long maximumHp, double healing, AngelWingPolicy policy)
    {
        long missing = maximumHp - hitPoints;
        return missing * 100L > maximumHp * policy.AllyMissingHpAbovePercent ? Math.Min(missing, Math.Max(0, healing)) : 0;
    }

    public static AngelWingTacticScores ScoreTargets<T>(IReadOnlyList<T> recipients, Func<T, AngelWingRecipientScore> readScore, bool randomTarget, Func<int, int, double>? randomShare = null)
    {
        double enemyUtility = 0;
        double allyUtility = 0;
        double damage = 0;
        int? lowestResistance = null;
        List<string>? damagedEnemies = null;
        for (int i = 0; i < recipients.Count; i++)
        {
            AngelWingRecipientScore score = readScore(recipients[i]);
            // Random-on-side selects one recipient per hit, using a uniform byte modulo the side count.
            double share = randomTarget ? randomShare?.Invoke(i, recipients.Count) ?? (1 + (255 - i) / recipients.Count) / 256.0 : 1;
            if (score.IsAlly)
            {
                enemyUtility -= share * (score.RemovedBuffs + score.Debuff + Math.Max(0, score.Damage));
                allyUtility += share * score.Support;
                damage -= share * Math.Max(0, score.Damage);
            }
            else
            {
                if (score.DebuffResistance is int resistance && (lowestResistance is null || resistance < lowestResistance.Value))
                {
                    lowestResistance = resistance;
                }
                enemyUtility += share * (score.RemovedBuffs + score.Debuff - score.Support);
                allyUtility -= share * (score.Support + score.RemovedBuffs + score.Debuff + Math.Max(0, score.Damage));
                damage += share * score.Damage;
                if (score.Damage > 0)
                {
                    (damagedEnemies ??= []).Add(score.Identity);
                }
            }
        }
        return new(enemyUtility, allyUtility, damage, lowestResistance, damagedEnemies ?? []);
    }

    public static bool IsUseful(AngelWingTacticScores scores, AngelWingSpellSlot slot)
    {
        return slot switch
        {
            AngelWingSpellSlot.EnemyUtility => scores.EnemyUtility > 0,
            AngelWingSpellSlot.AllyUtility => scores.AllyUtility > 0,
            AngelWingSpellSlot.ElementalAttack or AngelWingSpellSlot.Attack => scores.Damage > 0,
            _ => throw new InvalidDataException("Unknown Angel Wing spell slot.")
        };
    }

    public static AngelWingSequence? SelectSequence(AngelWingPolicy policy, ulong statuses)
    {
        return policy.Sequences.OrderByDescending(sequence => sequence.RequiredStatuses.Length)
            .FirstOrDefault(sequence => sequence.RequiredStatuses.All(status => (statuses & (1UL << (int)status)) != 0));
    }

    public static ImmutableArray<TCast> Plan<TCast>(AngelWingSequence sequence, IReadOnlyList<AngelWingTacticOption<TCast>> options, AngelWingPolicy policy, Func<TCast, AngelWingSpellSlot, TCast> withSlot)
    {
        bool distinctAttackElements = sequence.Slots.Contains(AngelWingSpellSlot.ElementalAttack);
        AngelWingElement candidatesForElementalSlot = ElementMask(policy);
        HashSet<byte> usedSpells = [];
        HashSet<string> attackedEnemies = [];
        AngelWingElement usedElements = 0;
        int remainingAttackSlots = sequence.Slots.Count(slot => slot == AngelWingSpellSlot.Attack);
        ImmutableArray<TCast>.Builder plan = ImmutableArray.CreateBuilder<TCast>();

        foreach (AngelWingSpellSlot slot in sequence.Slots)
        {
            IEnumerable<AngelWingTacticOption<TCast>> unused = options.Where(option => !usedSpells.Contains(option.SpellId));
            AngelWingSpellSlot castSlot = slot;
            AngelWingTacticOption<TCast>? choice = slot switch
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
                unused.Where(option => option.Scores.Damage > 0).Select(option => option.SpellId).Distinct().Skip(remainingAttackSlots).Any())
            {
                choice = ChooseAttack(elemental: true);
                castSlot = choice is not null ? AngelWingSpellSlot.ElementalAttack : AngelWingSpellSlot.Attack;
                choice ??= ChooseAttack(elemental: false);
            }
            if (choice is null)
            {
                continue;
            }
            plan.Add(withSlot(choice.Cast, castSlot));
            usedSpells.Add(choice.SpellId);
            if (choice.Scores.Damage > 0)
            {
                usedElements |= choice.Element & candidatesForElementalSlot;
                if (!choice.RandomTarget)
                {
                    attackedEnemies.UnionWith(choice.Scores.DamagedEnemies);
                }
            }

            AngelWingTacticOption<TCast>? ChooseUtility()
            {
                AngelWingTacticOption<TCast>? enemy = ChooseAngelWingEnemyUtility(unused);
                AngelWingTacticOption<TCast>? ally = unused.Where(option => option.Scores.AllyUtility > 0).MaxBy(option => option.Scores.AllyUtility);
                if (enemy is not null && (ally is null || enemy.Scores.EnemyUtility >= ally.Scores.AllyUtility))
                {
                    castSlot = AngelWingSpellSlot.EnemyUtility;
                    return enemy;
                }
                castSlot = AngelWingSpellSlot.AllyUtility;
                return ally;
            }

            AngelWingTacticOption<TCast>? ChooseOrdinaryAttack()
            {
                castSlot = AngelWingSpellSlot.Attack;
                return ChooseAttack(elemental: false);
            }

            AngelWingTacticOption<TCast>? ChooseAttack(bool elemental)
            {
                return unused.Where(option => option.Scores.Damage > 0 && (!elemental || (option.Element & candidatesForElementalSlot) != 0) &&
                        (!(elemental || distinctAttackElements) || (option.Element & usedElements) == 0))
                    .OrderByDescending(option => elemental && policy.PreferDifferentEnemies && option.Scores.DamagedEnemies.Any(recipient => !attackedEnemies.Contains(recipient)))
                    .ThenByDescending(option => option.Scores.Damage)
                    .FirstOrDefault();
            }
        }
        return plan.ToImmutable();
    }

    private static AngelWingTacticOption<TCast>? ChooseAngelWingEnemyUtility<TCast>(IEnumerable<AngelWingTacticOption<TCast>> options)
    {
        IEnumerable<AngelWingTacticOption<TCast>> useful = options.Where(option => option.Scores.EnemyUtility > 0);
        AngelWingTacticOption<TCast>? debuff = useful.Where(option => option.Scores.DebuffResistance.HasValue)
            .OrderBy(option => option.Scores.DebuffResistance)
            .ThenByDescending(option => option.Scores.EnemyUtility)
            .FirstOrDefault();
        AngelWingTacticOption<TCast>? dispel = useful.Where(option => !option.Scores.DebuffResistance.HasValue)
            .MaxBy(option => option.Scores.EnemyUtility);
        return dispel is null || debuff is not null && debuff.Scores.EnemyUtility >= dispel.Scores.EnemyUtility ? debuff : dispel;
    }

    public static AngelWingElement ElementMask(AngelWingPolicy policy)
    {
        return policy.Elements.Aggregate((AngelWingElement)0, (mask, element) => mask | element);
    }
}
