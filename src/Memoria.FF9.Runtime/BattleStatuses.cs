using System.Numerics;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Battle
{
    private void StartStatusTimers(BattleUnit actor, uint changed)
    {
        for (uint bits = changed; bits != 0; bits &= bits - 1)
        {
            int index = BitOperations.TrailingZeroCount(bits);
            BattleCondition condition = (BattleCondition)(1u << index);
            int factor = condition switch
            {
                BattleCondition.Poison or BattleCondition.Sleep or BattleCondition.Slow or BattleCondition.Heat or BattleCondition.Freeze or BattleCondition.Doom or BattleCondition.GradualPetrify => (60 - actor.Spirit) * 8,
                BattleCondition.Regen or BattleCondition.Haste or BattleCondition.Float or BattleCondition.Shell or BattleCondition.Protect or BattleCondition.Vanish or BattleCondition.Reflect => actor.Spirit * 8,
                BattleCondition.Jump => (60 - actor.Spirit) * 4,
                _ => 0
            };

            actor.StatusTime[index] = factor * _catalog.Statuses[index].Duration;
            if (condition is BattleCondition.Poison or BattleCondition.Venom or BattleCondition.Regen)
            {
                actor.PulseTime[index] = PulseInterval(actor, index, condition);
            }
        }
    }

    private int PulseInterval(BattleUnit actor, int index, BattleCondition condition)
    {
        int baseTime = condition == BattleCondition.Regen ? 60 - actor.Spirit : actor.Spirit;
        return baseTime * 4 * _catalog.Statuses[index].Interval;
    }

    private void TickStatuses(BattleUnit actor, int rate)
    {
        if (!actor.Active || !actor.Alive || actor.Has(BattleCondition.Petrify | BattleCondition.Stop))
        {
            return;
        }

        if (actor.Has(BattleCondition.Jump))
        {
            TickJump(actor, rate);
            return;
        }
        TickEidolon(actor, rate);
        for (uint bits = actor.Status; bits != 0; bits &= bits - 1)
        {
            int index = BitOperations.TrailingZeroCount(bits);
            uint mask = 1u << index;
            BattleCondition condition = (BattleCondition)mask;
            if (condition is BattleCondition.Poison or BattleCondition.Venom or BattleCondition.Regen)
            {
                if (actor.PulseTime[index] <= 0)
                {
                    bool restore = condition == BattleCondition.Regen && !actor.Has(BattleCondition.Zombie) && (actor.Monster?.Category & 16) is null or 0;
                    int amount = actor.MaxHp / 16;
                    actor.Hp = Math.Clamp(actor.Hp + (restore ? amount : -amount), 0, actor.MaxHp);
                    if (condition == BattleCondition.Venom)
                    {
                        actor.Mp = Math.Max(0, actor.Mp - actor.MaxMp / 16);
                    }

                    actor.UpdateHealth();
                    if (!actor.Alive)
                    {
                        return;
                    }
                    actor.PulseTime[index] = PulseInterval(actor, index, condition);
                }
                else
                {
                    actor.PulseTime[index] -= rate;
                }
            }

            if ((actor.PermanentStatuses & mask) != 0)
            {
                continue;
            }
            if (index < 16 || condition == BattleCondition.Mini || (actor.StatusTime[index] -= rate) >= 0)
            {
                continue;
            }

            actor.Status &= ~mask;
            if (condition == BattleCondition.Doom)
            {
                actor.Hp = 0;
                actor.UpdateHealth();
                return;
            }
            else if (condition == BattleCondition.GradualPetrify && (actor.ImmuneStatuses & (uint)BattleCondition.Petrify) == 0)
            {
                actor.Status |= (uint)BattleCondition.Petrify;
            }
        }
    }
}
