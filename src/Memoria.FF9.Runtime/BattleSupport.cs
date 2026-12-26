using Memoria.FF9.Formats;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Battle
{
    private int SpellCost(BattleUnit actor, BattleAttack attack)
    {
        int cost = attack.MpCost;
        if (_machine.Globals[18] != 0 && (attack.Type & 4) != 0)
        {
            cost *= 4;
        }
        return actor.Supports(SupportAbility.HalfMp) ? cost / 2 : cost;
    }
}

public sealed partial class BattleUnit
{
    internal bool Supports(SupportAbility ability) => Member?.HasSupport(ability) == true;

    private (uint Permanent, uint Immune) SupportStatuses()
    {
        BattleCondition permanent = 0;
        BattleCondition immune = 0;
        Enable(SupportAbility.AutoReflect, BattleCondition.Reflect);
        Enable(SupportAbility.AutoFloat, BattleCondition.Float);
        Enable(SupportAbility.AutoHaste, BattleCondition.Haste);
        Enable(SupportAbility.AutoRegen, BattleCondition.Regen);
        Block(SupportAbility.AutoHaste, BattleCondition.Slow);
        Block(SupportAbility.BodyTemp, BattleCondition.Heat | BattleCondition.Freeze);
        Block(SupportAbility.Insomniac, BattleCondition.Sleep);
        Block(SupportAbility.Antibody, BattleCondition.Poison | BattleCondition.Venom);
        Block(SupportAbility.BrightEyes, BattleCondition.Blind);
        Block(SupportAbility.Loudmouth, BattleCondition.Silence);
        Block(SupportAbility.Jelly, BattleCondition.GradualPetrify | BattleCondition.Petrify);
        Block(SupportAbility.Locomotion, BattleCondition.Stop);
        Block(SupportAbility.ClearHeaded, BattleCondition.Confuse);
        return ((uint)permanent, (uint)immune);

        void Enable(SupportAbility ability, BattleCondition condition)
        {
            if (Supports(ability))
            {
                permanent |= condition;
            }
        }

        void Block(SupportAbility ability, BattleCondition condition)
        {
            if (Supports(ability))
            {
                immune |= condition;
            }
        }
    }

    internal bool HealsWithWeapon => Weapon?.Program != 6 && (Member?.Equipment[0] == 60 || Supports(SupportAbility.Healer));

    internal bool MatchesKiller(BattleUnit target)
    {
        if (Member == null || target.Monster == null)
        {
            return false;
        }
        // The eight consecutive killer abilities correspond to monster categories in descending bit order.
        for (int bit = 0; bit < 8; bit++)
        {
            if ((target.Monster.Category & (128 >> bit)) != 0 && Supports(SupportAbility.BirdKiller + bit))
            {
                return true;
            }
        }
        return false;
    }

    internal int WeaponPowerMultiplier(BattleUnit target, int strength)
    {
        if (MatchesKiller(target))
        {
            strength += strength / 2;
        }
        if (Mp > 0 && Supports(SupportAbility.MpAttack))
        {
            strength += strength / 2;
        }
        return strength;
    }

    internal void ReactToDamage(BattleAttack ability)
    {
        if (!CanReact)
        {
            return;
        }
        if (Supports(SupportAbility.RestoreHp) && Has(BattleCondition.LowHp))
        {
            Hp = Math.Min(MaxHp, Hp + MaxHp / 2);
            UpdateHealth();
        }
        if (Supports(SupportAbility.AbsorbMp))
        {
            Mp = Math.Min(MaxMp, Mp + ability.MpCost);
        }
    }
}
