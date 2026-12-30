using System.Numerics;
using Memoria.Battle;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Battle
{
    internal static void AddWeaponChoices(List<BattleChoice> choices, PartyCatalog catalog, ReadOnlySpan<int> active, bool mug, Func<int, int> available, IEnumerable<int>? inventory = null)
    {
        if (active.Contains(3) || active.Contains(12))
        {
            int command = active.Contains(12) ? 12 : 3;
            choices.Add(new BattleChoice(BattleActionKind.Jump, command, catalog.Commands[command].Ability, 0, 0));
        }
        if (active.Contains(2))
        {
            int ability = mug ? 181 : catalog.Commands[2].Ability;
            choices.Add(new BattleChoice(BattleActionKind.Steal, 2, ability, 0, 0));
        }

        if (active.Contains(15))
        {
            foreach (int id in inventory ?? Enumerable.Range(0, catalog.Weapons.Length))
            {
                if ((uint)id >= catalog.Weapons.Length || (catalog.Weapons[id].Category & 4) == 0)
                {
                    continue;
                }
                int count = available(id);
                if (count > 0)
                {
                    choices.Add(new BattleChoice(BattleActionKind.Throw, 15, id, 0, count));
                }
            }
        }
    }

    private static int StatusRate(BattleCondition status)
    {
        return (status & BattleCondition.Haste) != 0 ? NormalAtbRate * 3 / 2 : (status & BattleCondition.Slow) != 0 ? NormalAtbRate * 2 / 3 : NormalAtbRate;
    }

    private static int JumpFactor(int spirit) => (60 - spirit) * 4;

    private static int StrengthVariation(int level, int strength, int randomWord) => randomWord % (1 + ((level + strength) >> 3));

    internal static int WeaponSkillPower(int weapon, int power) => weapon * power / 10;

    private static int SwordStrength(int level, int strength, int randomWord) => strength + StrengthVariation(level, strength, randomWord);

    internal static Func<TechniqueTarget, int> SwordContact(int level, int strength, int power, bool boosted)
    {
        return target =>
        {
            int multiplier = SwordStrength(level, strength, target.RandomWord());
            if (boosted)
            {
                multiplier += multiplier / 2;
            }
            return PhysicalAmount(multiplier, power, target.Defense);
        };
    }

    internal static int ProgressDamage(int program, GameProgress progress, int level, int dexterity)
    {
        return program switch
        {
            66 => progress.FrogCount == 0 ? 1 : Math.Min(NativeDamageLimit, level * progress.FrogCount),
            67 => Math.Min(NativeDamageLimit, progress.StealCount * dexterity / 2),
            68 => Math.Min(NativeDamageLimit, progress.DragonCount * progress.DragonCount),
            _ => throw new ArgumentOutOfRangeException(nameof(program))
        };
    }

    private static int MagicSkillMultiplier(BattleCondition actor, BattleCondition target, int strength)
    {
        if ((actor & BattleCondition.Mini) != 0)
        {
            strength /= 2;
        }
        if ((target & BattleCondition.Shell) != 0)
        {
            strength /= 2;
        }
        return strength;
    }

    internal static Func<TechniqueTarget, int> WeaponSkillContact(int level, int strength, int power, bool physical)
    {
        return target =>
        {
            int amount = strength + StrengthVariation(level, strength, target.RandomWord());
            BattleCondition source = NativeConditions(target.Source);
            BattleCondition recipient = NativeConditions(target.Target);
            int multiplier = physical ? PhysicalStatusMultiplier(source, recipient, amount) : MagicSkillMultiplier(source, recipient, amount);
            return PhysicalAmount(multiplier, power, target.Defense);
        };
    }

    private static int SpearDamage(int level, int attack, int weaponPower, bool highJump, bool multi, BattleCondition actor, BattleCondition target, int defense, int count, Func<int> word)
    {
        int variation = StrengthVariation(level, attack, word());
        int strength = variation + (multi ? word() % attack : attack);
        strength = highJump ? strength * 2 : strength + strength / 2;
        if ((actor & BattleCondition.Mini) != 0)
        {
            strength /= 2;
        }
        strength = TargetStatusMultiplier(target, strength);
        int power = Math.Max(1, weaponPower - defense);
        int damage = multi ? power * Math.Max(4, strength) / count : power * Math.Max(1, strength);
        return Math.Min(9999, damage);
    }

    private static BattleCondition NativeConditions(CombatCondition conditions) => (BattleCondition)Ff9BattleProfile.Conditions.Write(conditions);

    internal static TechniqueJump JumpTiming(PartyCatalog catalog, int spirit, bool multi)
    {
        int duration = catalog.Statuses[BitOperations.TrailingZeroCount((uint)BattleCondition.Jump)].Duration;
        return new(JumpFactor(spirit) * duration, multi, static status => StatusRate(NativeConditions(status)));
    }

    internal static Func<TechniqueTarget, int> SpearContact(int level, int attack, int weaponPower, bool highJump, bool multi)
    {
        return target => SpearDamage(level, attack, weaponPower, highJump, multi, NativeConditions(target.Source), NativeConditions(target.Target), target.Defense, target.Count, target.RandomWord);
    }

    internal static Func<TechniqueTarget, int> ThrowContact(int level, int attack, int weaponPower, bool powerThrow)
    {
        return target =>
        {
            int variation = StrengthVariation(level, attack, target.RandomWord());
            return ThrowDamage(attack + variation, powerThrow, weaponPower, NativeConditions(target.Source), NativeConditions(target.Target), target.Defense, target.Flying);
        };
    }
}
