using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Battle
{
    // Negative values restore HP. A null result means the program missed.
    private int? ApplyAbility(BattleUnit actor, BattleUnit target, BattleAttack ability)
    {
        switch (ability.Program)
        {
            case 9:
            case 16:
            case 21:
                return MagicDamage(actor, target, ability);
            case 11:
            {
                int chance = Math.Clamp(ability.Rate + actor.Magic / 4 + actor.Level - target.Level, 1, 100);
                if (target.Has(BattleCondition.Shell))
                {
                    chance /= 2;
                }

                if (_random.Word() % 100 >= chance || _random.Word() % 100 < target.MagicEvasion)
                {
                    return null;
                }

                return AlterStatus(target, ability) ? 0 : null;
            }
            case 19:
            {
                ItemWeapon weapon = actor.Weapon ?? throw new InvalidDataException("A weapon is required for this combat skill.");
                if (weapon.Element != 0)
                {
                    throw new NotSupportedException("Elemental weapon skill.");
                }

                int damage = Damage(actor, target, 19, weapon.Power * ability.Power / 10, false, out _);
                if (ability.Rate > _random.Word() % 100)
                {
                    AlterStatus(target, ability);
                }

                return damage;
            }
            case 26:
                return ability.Power * 100 + ability.Rate;
            case 89:
            {
                if (target.Has(BattleCondition.EasyKill | BattleCondition.Petrify | BattleCondition.Death))
                {
                    return null;
                }

                int hp = actor.Hp;
                actor.Hp = Math.Min(actor.MaxHp, target.Hp);
                actor.UpdateHealth();
                return target.Hp - Math.Min(target.MaxHp, hp);
            }
            case 96:
                if (!target.IsPlayer || target.Has(BattleCondition.Death))
                {
                    return null;
                }

                target.Trance = byte.MaxValue;
                _commands.Enqueue(new Command(BattleActionKind.Trance, target.Slot, target.Mask, 0));
                return 0;
            default:
                throw new NotSupportedException($"Unsupported enemy attack program {ability.Program}.");
        }
    }

    private int? MagicDamage(BattleUnit actor, BattleUnit target, BattleAttack ability)
    {
        bool drain = ability.Program == 16;
        if (drain && (actor == target || target.Has(BattleCondition.Petrify | BattleCondition.Death)))
        {
            return null;
        }

        int multiplier = actor.Magic + _random.Word() % (1 + ((actor.Level + actor.Magic) >> 3));
        int defense = target.MagicDefense;
        if (ability.Program == 21 && actor.Level == target.Level)
        {
            multiplier += actor.Level;
            defense = 0;
        }

        if (actor.Has(BattleCondition.Mini))
        {
            multiplier = 1;
        }
        else if (ability.Program != 21 && actor.Has(BattleCondition.Trance))
        {
            multiplier += multiplier / 2;
        }

        if (target.Has(BattleCondition.Shell))
        {
            multiplier /= 2;
        }

        bool recovery = drain && target.Has(BattleCondition.Zombie);
        if (ability.Program == 9)
        {
            int element = ability.Element;
            BattleElementDefense resistance = target.Elements;
            if ((element & resistance.Immune) != 0)
            {
                return null;
            }

            if ((element & actor.ElementBoost) != 0)
            {
                multiplier += multiplier / 2;
            }

            if ((element & resistance.Half) != 0)
            {
                multiplier /= 2;
            }

            if ((element & resistance.Absorb) != 0)
            {
                recovery = true;
                defense = 0;
            }

            if ((element & resistance.Weak) != 0)
            {
                multiplier += multiplier / 2;
            }

            if (ability.Rate > _random.Word() % 100)
            {
                AlterStatus(target, ability);
            }
        }

        if (drain && ability.Power <= defense)
        {
            return 0;
        }

        int amount = Math.Min(9999, Math.Max(1, multiplier) * Math.Max(1, ability.Power - defense));
        if (drain)
        {
            amount = Math.Min(amount, recovery ? actor.Hp : target.Hp);
            actor.Hp = Math.Clamp(actor.Hp + (recovery ? -amount : amount), 0, actor.MaxHp);
            actor.UpdateHealth();
        }

        return recovery ? -amount : amount;
    }

    private bool AlterStatus(BattleUnit target, BattleAttack ability)
    {
        uint blocked = target.ImmuneStatuses;
        for (uint current = target.Status; current != 0; current &= current - 1)
        {
            blocked |= _catalog.Statuses[BitOperations.TrailingZeroCount(current)].Block;
        }

        uint changes = _catalog.AddedStatuses[ability.AddedStatus] & ~blocked;
        if (changes == 0)
        {
            return false;
        }

        for (uint bits = changes; bits != 0; bits &= bits - 1)
        {
            int index = BitOperations.TrailingZeroCount(bits);
            BattleStatusData status = _catalog.Statuses[index];
            BattleCondition condition = (BattleCondition)(1u << index);
            switch (condition)
            {
                case BattleCondition.Blind:
                    break;
                case BattleCondition.Sleep:
                    target.SleepTime = status.Duration * (60 - target.Spirit) * 8;
                    break;
                default:
                    throw new NotSupportedException($"Unsupported magic status {index}.");
            }

            target.Status = (target.Status & ~status.Clear) | (uint)condition;
        }

        return true;
    }
}
