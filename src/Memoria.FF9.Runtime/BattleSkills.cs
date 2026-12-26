using System.Numerics;
using Memoria.FF9.Formats;

namespace Memoria.FF9.Runtime;

public sealed partial class GameProgress
{
    public int DragonCount { get; set; }
}

public sealed partial class Ff9Battle
{
    private int? Revive(BattleUnit actor, BattleUnit target, BattleAttack ability)
    {
        if (target.Has(BattleCondition.Petrify) || target.Has(BattleCondition.Zombie) && !target.Alive)
        {
            return null;
        }
        if (IsUndead(target))
        {
            return MagicHits(actor, target, ability) ? target.Hp : null;
        }
        uint remove = target.Status & _catalog.AddedStatuses[ability.AddedStatus] & ~target.PermanentStatuses;
        if (!target.IsPlayer || remove == 0)
        {
            return null;
        }
        RemoveStatuses(target, remove & ~(uint)BattleCondition.Death);
        int divisor = actor.Supports(SupportAbility.Concentrate) ? 50 : 100;
        return -Math.Min(9999, target.MaxHp * (target.Spirit + ability.Power) / divisor);
    }

    private int? WeaponSkill(BattleUnit actor, BattleUnit target, BattleAttack ability, out int? mpDamage, ref BattleImpactSymbol symbols)
    {
        mpDamage = null;
        int strength = actor.Strength + _random.Word() % (1 + ((actor.Level + actor.Strength) >> 3));
        int power = actor.Weapon!.Power * ability.Power / 10;
        int defense = target.Defense;
        if (ability.Program == 39)
        {
            strength = PhysicalStatusMultiplier(actor, target, strength);
            int damage = Math.Min(9999, Math.Max(0, power - defense) * Math.Max(1, strength));
            mpDamage = damage / 16;
            return damage;
        }

        bool recoil = ability.Program == 32;
        if (!recoil)
        {
            defense = target.MagicDefense;
            if (actor.Has(BattleCondition.Mini))
            {
                strength /= 2;
            }
            if (target.Has(BattleCondition.Shell))
            {
                strength /= 2;
            }
        }

        bool absorbed = false;
        symbols = ApplyMagicElement(actor, target, ability.Element, ref strength, ref defense, ref absorbed, checkFlight: !recoil);
        if (symbols != BattleImpactSymbol.None)
        {
            return null;
        }
        if (recoil)
        {
            if (power <= defense)
            {
                return 0;
            }
            int cost = actor.MaxHp / 8;
            actor.Hp = Math.Max(0, actor.Hp - cost);
            actor.UpdateHealth();
            actor.ShowImpact(Frame, cost, false, 0);
        }
        else if (ability.Rate > _random.Word() % 100)
        {
            symbols |= AlterStatus(target, ability) & BattleImpactSymbol.Death;
        }
        int amount = Math.Min(9999, Math.Max(1, power - defense) * Math.Max(1, strength));
        return absorbed ? -amount : amount;
    }

    private int? BreakStat(BattleUnit actor, BattleUnit target, BattleAttack ability)
    {
        if (!MagicHits(actor, target, ability))
        {
            return null;
        }
        switch (ability.Program)
        {
            case 33:
                target.Defense /= 2;
                break;
            case 34:
                target.Strength = target.Strength * 3 / 4;
                break;
            case 35:
                target.MagicDefense /= 2;
                break;
            case 36:
                target.Magic = target.Magic * 3 / 4;
                break;
        }
        return 0;
    }

    private int? SixDragons(BattleUnit target)
    {
        if (target.Has(BattleCondition.Death | BattleCondition.Petrify))
        {
            return null;
        }
        int outcome = _random.Word() % 100;
        if (outcome < 30)
        {
            target.Hp = target.MaxHp;
        }
        else if (outcome is >= 50 and < 65 or >= 80)
        {
            target.Hp = 1;
        }
        if (outcome is < 10 or >= 30 and < 50)
        {
            target.Mp = target.MaxMp;
        }
        else if (outcome >= 65)
        {
            target.Mp = 1;
        }
        return 0;
    }

    private void WhiteDraw(Command command)
    {
        BattleUnit source = Unit(BitOperations.TrailingZeroCount((uint)command.TargetMask));
        if (!source.Alive)
        {
            Record(command, 41, missed: true);
            return;
        }

        int amount = _random.Word() % (source.Level * 2);
        foreach (BattleUnit ally in Units.Where(unit => unit.IsPlayer && unit.Active && unit.Targetable))
        {
            ally.Mp = Math.Min(ally.MaxMp, ally.Mp + amount);
            ally.ShowImpact(Frame, 0, false, 0, -amount);
        }
        Record(command, 41);
    }
}
