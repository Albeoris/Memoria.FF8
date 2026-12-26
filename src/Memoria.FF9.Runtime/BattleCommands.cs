using Memoria.FF9.Events;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Battle
{
    private void Resolve(Command command)
    {
        BattleUnit actor = Unit(command.Slot);
        if (command.Kind == BattleActionKind.ScriptSequence)
        {
            // The sequence instruction does not issue a combat command or apply its damage program.
            BattleAttack sequence = Resources.Scene.Attacks[command.Ability];
            Record(command, sequence.Program);
            return;
        }

        actor.Queued = false;
        actor.Atb = 0;
        actor.Status &= ~BattleUnit.Defend;
        if (!actor.CanAct)
        {
            return;
        }

        if (command.Kind == BattleActionKind.Defend)
        {
            actor.Status |= BattleUnit.Defend;
            Record(command, 0);
            return;
        }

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
            BattleAttack attack = Resources.Scene.Attacks[command.Ability];
            program = attack.Program;
            power = attack.Power;
            shortRange = true;
            if (program == 64)
            {
                Record(command, program);
                return;
            }

            if (program != 8 || attack.Element != 0 || attack.AddedStatus != 0)
            {
                throw new NotSupportedException($"Unsupported enemy attack program {program}, element {attack.Element}, status {attack.AddedStatus}.");
            }
        }

        int damage = 0;
        bool critical = false;
        bool missed = true;
        foreach (BattleUnit target in Units)
        {
            if ((target.Mask & command.TargetMask) == 0 || !target.Alive || !target.Targetable)
            {
                continue;
            }

            if (!Hits(actor, target))
            {
                continue;
            }

            missed = false;
            int amount = Damage(actor, target, program, power, shortRange, out bool isCritical);
            damage += amount;
            critical |= isCritical;
            target.Hp = Math.Max(0, target.Hp - amount);
            target.UpdateHealth();
            if (!target.IsPlayer)
            {
                _machine.RequestBattleAction(target.Slot, target.Alive ? BattleEvent.Counter : BattleEvent.Death, actor.Mask);
            }
        }

        Record(command, program, damage, missed, critical);
    }

    private bool Hits(BattleUnit actor, BattleUnit target)
    {
        const uint inaccurate = (1u << 4) | (1u << 10);
        int hit = (actor.Status & inaccurate) != 0 ? 50 : 100;
        if ((target.Status & BattleUnit.Defend) != 0)
        {
            hit /= 2;
        }

        return RandomWord() % 100 < hit && (actor == target || RandomWord() % 100 >= target.Evasion);
    }

    private int Damage(BattleUnit actor, BattleUnit target, int program, int power, bool shortRange, out bool critical)
    {
        int spread = (actor.Level + actor.Strength) >> (program == 8 ? 2 : 3);
        int variation = RandomWord() % (spread + 1);
        int basis = program switch
        {
            1 or 7 or 8 => actor.Strength,
            2 => (actor.Strength + actor.Spirit) / 2,
            3 => (actor.Strength + actor.Dexterity) / 2,
            4 => (actor.Strength + actor.Magic) / 2,
            5 => RandomWord() % Math.Max(1, actor.Strength),
            _ => throw new NotSupportedException($"Unsupported attack program {program}.")
        };

        if (program == 7)
        {
            power += actor.Level;
        }

        int strength = basis + variation;
        if ((target.Status & (BattleUnit.Defend | (1u << 23))) != 0)
        {
            strength /= 2;
        }

        if (shortRange && Math.Abs(actor.Row - target.Row) > 1)
        {
            strength /= 2;
        }

        int criticalRange = actor.Spirit / 4;
        critical = criticalRange > 0 && RandomWord() % criticalRange > RandomWord() % 100;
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
