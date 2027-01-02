using System.Numerics;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Battle
{
    private void QueueForcedAttack(BattleUnit actor)
    {
        bool party = actor.Has(BattleCondition.Confuse) && (_random.Byte() & 1) != 0;
        BattleUnit[] targets = Units.Where(unit => unit.IsPlayer == party && unit.Active && unit.Alive && unit.Targetable).ToArray();
        int mask = targets.Length == 0 ? 0 : targets[_random.Byte() % targets.Length].Mask;
        PrepareOrder(actor);
        _commands.Enqueue(new Command(BattleActionKind.Attack, actor.Slot, mask, _catalog.Commands[1].Ability, 1));
    }

    private void OnLifeChanged(BattleUnit actor)
    {
        if (!actor.Alive)
        {
            actor.AutomaticAbility = null;
            actor.AutomaticImmunity = 0;
            actor.Guest?.Gauge?.KnockOut();
            InterruptOrders(actor);
            RemoveReady(actor);
        }
        else if ((actor.PermanentStatuses & (uint)BattleCondition.Regen) != 0)
        {
            StartStatusTimers(actor, (uint)BattleCondition.Regen);
        }
    }

    private uint RemoveStatuses(BattleUnit target, uint mask)
    {
        uint cleared = target.Status & mask & ~target.PermanentStatuses;
        target.Status &= ~cleared;
        if ((cleared & (uint)(BattleCondition.Berserk | BattleCondition.Confuse)) != 0)
        {
            InterruptOrders(target);
        }
        return cleared;
    }

    private void InterruptOrders(BattleUnit actor)
    {
        if (_charging?.Order.Slot == actor.Slot)
        {
            _charging = null;
        }
        // Only pending orders are removed. A command already at its impact
        // and system orders such as death or a call to Phoenix keep their slot.
        for (int i = _commands.Count; i > 0; i--)
        {
            Command order = _commands.Dequeue();
            if (order.Slot != actor.Slot || order.CommandId >= 54 || order.Kind is BattleActionKind.Death or BattleActionKind.ScriptSequence or BattleActionKind.Trance)
            {
                _commands.Enqueue(order);
            }
            else if (!order.Reaction && order.Kind != BattleActionKind.Counter)
            {
                actor.Queued = false;
                actor.CancelStance();
                if (actor.IsPlayer && !Assisted(actor))
                {
                    actor.Atb = 0;
                }
            }
        }
    }

    private static bool SpreadsTroubleDamage(int program) => program is 1 or 2 or 3 or 4 or 5 or 7 or 8;

    private void ShareTroubleDamage(BattleUnit target, int amount)
    {
        foreach (BattleUnit ally in Units)
        {
            if (ally == target || ally.IsPlayer != target.IsPlayer || !ally.Active || !ally.Targetable || !ally.Alive)
            {
                continue;
            }

            int damage = ally.Has(BattleCondition.Petrify) ? 0 : amount / 2;
            ApplyHpDamage(ally, damage);
            ally.UpdateHealth();
            ally.ShowImpact(Frame, damage, false, 0, showZeroHp: damage == 0);
        }
    }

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
                BattleCondition.Jump => JumpFactor(actor.Spirit),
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
                    int hp = (restore ? -actor.MaxHp : actor.MaxHp) / 16;
                    int? mp = condition == BattleCondition.Venom ? actor.MaxMp / 16 : null;
                    ApplyHpDamage(actor, hp, direct: condition == BattleCondition.Regen);
                    ApplyMpDamage(actor, mp.GetValueOrDefault());
                    ShowPeriodicChange(actor, hp, mp);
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
                if (AlterStatus(actor, (uint)BattleCondition.Death) == BattleImpactSymbol.Death)
                {
                    ShowStatusSymbol(actor, BattleImpactSymbol.Death);
                    return;
                }
            }
            else if (condition == BattleCondition.GradualPetrify && AlterStatus(actor, (uint)BattleCondition.Petrify) != BattleImpactSymbol.None)
            {
                ShowStatusSymbol(actor, BattleImpactSymbol.Miss);
            }
        }
    }
}
