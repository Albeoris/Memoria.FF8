using Memoria.FF9.Events;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Battle
{
    private void Resolve(Command command)
    {
        BattleUnit actor = Unit(command.Slot);
        if (command.Kind == BattleActionKind.Trance)
        {
            _currentCommand = command;
            actor.Status |= (uint)BattleCondition.Trance;
            Record(command, 0);
            return;
        }

        if (command.Kind == BattleActionKind.ScriptSequence)
        {
            // The sequence instruction does not issue a combat command or apply its damage program.
            BattleAttack sequence = Resources.Scene.Attacks[command.Ability];
            if (Resources.SequenceSignals.TryGetValue(command.Ability, out BattleSequenceSignal? signal))
            {
                _sequence = signal;
                _sequenceStart = Frame;
            }

            Record(command, sequence.Program);
            return;
        }

        if (command.Kind is BattleActionKind.Attack or BattleActionKind.Defend or BattleActionKind.EnemyCommand or BattleActionKind.Item or BattleActionKind.Spell)
        {
            actor.Queued = false;
            actor.Atb = 0;
        }

        if (!actor.CanAct && command.Kind != BattleActionKind.Death)
        {
            return;
        }

        if (command.Kind == BattleActionKind.Defend)
        {
            actor.Status |= (uint)BattleCondition.Defend;
            Record(command, 0);
            return;
        }

        if (command.Kind == BattleActionKind.Item)
        {
            UseItem(command);
            return;
        }

        BattleAttack ability = command.Kind is BattleActionKind.Attack or BattleActionKind.Spell ? _catalog.Abilities[command.Ability] : Resources.Scene.Attacks[command.Ability];
        command = command with { TargetMask = SelectTargets(command.TargetMask, ability) };
        if (command.TargetMask == 0)
        {
            return;
        }

        _currentCommand = command;
        int program;
        int power;
        bool shortRange;
        if (command.Kind == BattleActionKind.Attack)
        {
            ItemWeapon weapon = actor.Weapon ?? throw new InvalidDataException("A physical attack requires a weapon.");
            program = weapon.Program;
            power = weapon.Power;
            shortRange = (weapon.Category & 3) == 1;
            if (weapon.Element != 0 || program is not (1 or 2 or 3 or 4 or 5 or 7))
            {
                throw new NotSupportedException($"Unsupported weapon program {program} with element {weapon.Element}.");
            }
        }
        else
        {
            program = ability.Program;
            power = ability.Power;
            shortRange = true;
            if (program == 64)
            {
                Record(command, program);
                return;
            }

            if (ability.MpCost > actor.Mp || actor.Has(BattleCondition.Silence) && (ability.Category & 2) != 0)
            {
                return;
            }

            actor.Mp -= ability.MpCost;
        }

        int damage = 0;
        bool critical = false;
        bool missed = true;
        foreach (BattleUnit target in Units)
        {
            if ((target.Mask & command.TargetMask) == 0)
            {
                continue;
            }

            int? result = null;
            if (command.Kind != BattleActionKind.Attack && program != 8)
            {
                result = ApplyAbility(actor, target, ability);
            }
            else if (Hits(actor, target))
            {
                result = Damage(actor, target, program, power, shortRange, out bool isCritical);
                critical |= isCritical;
                target.Status &= ~(uint)BattleCondition.Sleep;
            }

            if (result is int amount)
            {
                missed = false;
                damage += amount;
                target.Hp = Math.Clamp(target.Hp - amount, 0, target.MaxHp);
                target.UpdateHealth();
            }

            if (!target.IsPlayer)
            {
                if (actor.IsPlayer && target.CanAct)
                {
                    _machine.RequestBattleAction(target.Slot, BattleEvent.Counter, actor.Mask);
                }
                else if (actor.IsPlayer && !target.Alive && (target.Monster!.Flags & 1) != 0)
                {
                    _machine.RequestBattleAction(target.Slot, BattleEvent.Death, actor.Mask);
                }

                _machine.RequestBattleAction(target.Slot, BattleEvent.Reaction);
            }
        }

        if (actor.IsPlayer && actor.Has(BattleCondition.Trance))
        {
            int cost = (300 - actor.Level) / Math.Max(1, actor.Spirit) * 10;
            actor.Trance = Math.Max(0, actor.Trance - cost);
            if (actor.Trance == 0)
            {
                actor.Status &= ~(uint)BattleCondition.Trance;
            }
        }

        Record(command, program, damage, missed, critical);
    }

    private void UseItem(Command command)
    {
        int index = command.Ability - (_catalog.Items.Length - _catalog.ItemEffects.Length);
        ItemEffect item = _catalog.ItemEffects[index];
        BattleUnit target = Unit(System.Numerics.BitOperations.TrailingZeroCount((uint)command.TargetMask));
        if (!target.Active || !target.Alive || !target.Targetable || _progress.ItemCount(command.Ability) == 0)
        {
            return;
        }

        _currentCommand = command;
        _progress.RemoveItem(command.Ability, 1);
        int amount = item.Power * 15;
        if (target.Has(BattleCondition.Zombie))
        {
            amount = -amount;
        }

        target.Hp = Math.Clamp(target.Hp + amount, 0, target.MaxHp);
        target.UpdateHealth();
        if (!target.IsPlayer)
        {
            _machine.RequestBattleAction(target.Slot, BattleEvent.Reaction);
        }

        Record(command, item.Program, -amount);
    }

    private int SelectTargets(int requested, BattleAttack ability)
    {
        // The script chooses targets when the turn is scheduled. Revalidate at execution,
        // keeping the requested side if a single-target command needs a replacement.
        int valid = 0;
        int alternatives = 0;
        foreach (BattleUnit unit in Units)
        {
            if (!unit.Active || !unit.Targetable || (!unit.Alive && !(ability.TargetsDead && unit.IsPlayer)))
            {
                continue;
            }

            if ((requested & unit.Mask) != 0)
            {
                valid |= unit.Mask;
            }

            if ((requested & (unit.IsPlayer ? 15 : 240)) != 0)
            {
                alternatives |= unit.Mask;
            }
        }

        if (valid != 0 || alternatives == 0 || ability.Cursor is >= 6 and <= 12)
        {
            return valid;
        }

        int index = _random.Byte() * System.Numerics.BitOperations.PopCount((uint)alternatives) >> 8;
        for (int i = 0; i < index; i++)
        {
            alternatives &= alternatives - 1;
        }

        return alternatives & -alternatives;
    }

    private bool Hits(BattleUnit actor, BattleUnit target)
    {
        int hit = actor.Has(BattleCondition.Blind | BattleCondition.Confuse) ? 50 : 100;
        if (target.Has(BattleCondition.Defend))
        {
            hit /= 2;
        }

        if (target.Has(BattleCondition.Vanish))
        {
            hit = 0;
        }

        int evasion = !target.CanEvade || actor.Has(BattleCondition.Trance | BattleCondition.Vanish) ? 0 : target.Evasion;
        return _random.Word() % 100 < hit && (actor == target || _random.Word() % 100 >= evasion);
    }

    private int Damage(BattleUnit actor, BattleUnit target, int program, int power, bool shortRange, out bool critical)
    {
        int spread = (actor.Level + actor.Strength) >> (program == 8 ? 2 : 3);
        int variation = _random.Word() % (spread + 1);
        int basis = program switch
        {
            1 or 7 or 8 or 19 => actor.Strength,
            2 => (actor.Strength + actor.Spirit) / 2,
            3 => (actor.Strength + actor.Dexterity) / 2,
            4 => (actor.Strength + actor.Magic) / 2,
            5 => _random.Word() % Math.Max(1, actor.Strength),
            _ => throw new NotSupportedException($"Unsupported attack program {program}.")
        };

        if (program == 7)
        {
            power += actor.Level;
        }

        int strength = basis + variation;
        if (actor.Has(BattleCondition.Mini))
        {
            strength = 1;
        }
        else if (actor.Has(BattleCondition.Trance | BattleCondition.Berserk))
        {
            strength += strength / 2;
        }

        if (target.Has(BattleCondition.Defend | BattleCondition.Protect))
        {
            strength /= 2;
        }

        if (target.Has(BattleCondition.Sleep | BattleCondition.Mini))
        {
            strength += strength / 2;
        }

        if (program != 19 && actor.Heading == target.Heading)
        {
            strength += strength / 2;
        }

        if (shortRange && Math.Abs(actor.Row - target.Row) > 1)
        {
            strength /= 2;
        }

        int criticalRange = actor.Spirit / 4;
        critical = program != 19 && criticalRange > 0 && _random.Word() % criticalRange > _random.Word() % 100;
        if (critical)
        {
            strength *= 2;
        }

        return Math.Min(9999, Math.Max(1, power - target.Defense) * Math.Max(1, strength));
    }

    private void Record(Command command, int program, int damage = 0, bool missed = false, bool critical = false)
    {
        _actions.Add(new BattleAction(Frame, command.Kind, command.Slot, command.TargetMask, command.Ability, program, damage, missed, critical));
    }
}
