using Memoria.FF9.Events;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Battle
{
    private void TickCommand()
    {
        if (Performance != null && Frame >= Performance.Timing.End)
        {
            EndCommand(Performance.Timing);
            Performance = null;
            _currentCommand = null;
        }
        if (Performance == null && _sequence == null && _pendingResult == null && Phase != DefeatPhase && _commands.TryDequeue(out Command command))
        {
            BeginCommand(command);
        }
        if (Performance is not BattlePerformance performance)
        {
            return;
        }

        BattleCommandTiming timing = performance.Timing;
        if (performance.Sequence != null)
        {
            foreach (BattleVisualStep step in performance.Sequence.ChangesAt(Frame - timing.Start))
            {
                ApplySequenceChange(timing, step);
            }
        }
        TickSounds(performance);
        int target = performance.TargetsAt(Frame);
        if (target != 0 || Frame == timing.Impact && timing.Kind == BattleActionKind.ScriptSequence)
        {
            Command running = _currentCommand ?? throw new InvalidOperationException("An active battle performance requires a command.");
            Resolve(running with { TargetMask = target });
        }
    }

    private void ApplySequenceChange(BattleCommandTiming timing, BattleVisualStep step)
    {
        if (step.Operation == BattleVisualOperation.Fade)
        {
            BattleUnit actor = Unit(timing.Slot);
            actor.SequenceFade = step.Value;
            if (step.Value == 0)
            {
                actor.Hidden = true;
            }
            return;
        }

        if (step.Operation is BattleVisualOperation.Camera or BattleVisualOperation.ForcedCamera)
        {
            bool required = step.Operation == BattleVisualOperation.ForcedCamera || Resources.Scene.Attacks[timing.Ability].DefaultCamera;
            if (required || SelectEnemyCamera(timing))
            {
                SetActionCamera(step.Value, timing);
            }
            return;
        }

        if (step.Operation == BattleVisualOperation.Message)
        {
            BattleScene scene = Resources.Scene;
            int message = scene.Monsters.Count;
            if ((step.Value & 128) != 0)
            {
                message += timing.Ability;
            }
            else
            {
                int monster = scene.Patterns[PatternIndex].Spawns[timing.Slot - 4].MonsterIndex;
                message += scene.Attacks.Count + scene.Monsters.Take(monster).Sum(type => type.MessageCount) + step.Value;
            }
            ShowBattleMessage(message);
            return;
        }

        if (step.Operation == BattleVisualOperation.TargetBone)
        {
            Unit(timing.Slot).TargetBone = (byte)step.Value;
            return;
        }

        int property = step.Operation switch
        {
            BattleVisualOperation.Shadow => 54,
            BattleVisualOperation.Scale => 55,
            BattleVisualOperation.Hide => 59,
            BattleVisualOperation.Show => 60,
            BattleVisualOperation.TexturePlay => 61,
            BattleVisualOperation.TextureStop => 62,
            BattleVisualOperation.TextureOnce => 63,
            BattleVisualOperation.Idle => 69,
            _ => throw new InvalidDataException($"Unknown battle sequence state change {step.Operation}.")
        };
        ((IBattleEventHost)this).WriteMember(timing.Slot, property, step.Value);
    }

    private void BeginCommand(Command command)
    {
        BattleUnit actor = Unit(command.Slot);
        int program = 0;
        BattleReflection? reflection = null;
        if (!actor.CanAct && command.Kind is not (BattleActionKind.Death or BattleActionKind.ScriptSequence or BattleActionKind.Trance))
        {
            ReleaseGauge(command.Kind, actor);
            return;
        }

        if (command.Kind is BattleActionKind.Attack or BattleActionKind.Spell or BattleActionKind.EnemyCommand or BattleActionKind.Counter or BattleActionKind.Death)
        {
            BattleAttack ability = command.Kind is BattleActionKind.Attack or BattleActionKind.Spell ? _catalog.Abilities[command.Ability] : Resources.Scene.Attacks[command.Ability];
            program = command.Kind == BattleActionKind.Attack ? actor.Weapon!.Program : ability.Program;
            command = command with { TargetMask = SelectTargets(command.TargetMask, ability) };
            if (command.TargetMask == 0 || ability.MpCost > actor.Mp || program == 63 && SwordPartner(actor) == null || actor.Has(BattleCondition.Silence) && (ability.Category & 2) != 0)
            {
                ReleaseGauge(command.Kind, actor);
                return;
            }

            if (command.Kind != BattleActionKind.Attack)
            {
                actor.Mp -= ability.MpCost;
                reflection = ReflectSpell(command.TargetMask, ability);
            }
        }

        if (command.Kind == BattleActionKind.Item)
        {
            BattleUnit target = Unit(System.Numerics.BitOperations.TrailingZeroCount((uint)command.TargetMask));
            ItemEffect item = _catalog.ItemEffects[command.Ability - (_catalog.Items.Length - _catalog.ItemEffects.Length)];
            if (!target.Active || !target.Targetable || target.Alive == (item.Program == 72) || _progress.ItemCount(command.Ability) == 0)
            {
                ReleaseGauge(command.Kind, actor);
                return;
            }
        }

        _currentCommand = command;
        BattleAction scheduled = new(Frame, command.Kind, command.Slot, command.TargetMask, command.Ability, program, 0, false, false);
        Performance = new BattlePerformance(this, scheduled, reflection);
        if (reflection != null)
        {
            _currentCommand = command with { TargetMask = reflection.FirstTargets };
        }
    }

    private void ReleaseGauge(BattleActionKind kind, BattleUnit actor)
    {
        if (kind == BattleActionKind.Spell && _commands.Any(command => command.Kind == BattleActionKind.Spell && command.Slot == actor.Slot))
        {
            return;
        }

        if (kind is BattleActionKind.Attack or BattleActionKind.Defend or BattleActionKind.EnemyCommand or BattleActionKind.Item or BattleActionKind.Spell)
        {
            actor.Queued = false;
            actor.Atb = 0;
        }
    }

    private void EndCommand(BattleCommandTiming timing)
    {
        BattleUnit actor = Unit(timing.Slot);
        ReleaseGauge(timing.Kind, actor);
        if (actor.IsPlayer && timing.Kind is BattleActionKind.Attack or BattleActionKind.Spell or BattleActionKind.Item or BattleActionKind.Defend && actor.Has(BattleCondition.Trance))
        {
            int cost = (300 - actor.Level) / Math.Max(1, actor.Spirit) * 10;
            if (_currentCommand?.SpellCommand is 21 or 23)
            {
                cost /= 2;
            }
            actor.Trance = Math.Max(0, actor.Trance - cost);
            if (actor.Trance == 0)
            {
                ChangeTrance(actor, false);
            }
        }
    }

    private void Resolve(Command command)
    {
        BattleUnit actor = Unit(command.Slot);
        if (command.Kind == BattleActionKind.Trance)
        {
            _currentCommand = command;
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
            if (program is not (1 or 2 or 3 or 4 or 5 or 7))
            {
                throw new NotSupportedException($"Unsupported weapon program {program} with element {weapon.Element}.");
            }
        }
        else
        {
            program = ability.Program;
            power = ability.Power;
            shortRange = true;
            if (program == 64 && Performance?.HasCalculation == false)
            {
                Record(command, program);
                return;
            }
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
            bool targetCritical = false;
            if (command.Kind != BattleActionKind.Attack && program is not (8 or 100 or 107))
            {
                result = ApplyAbility(actor, target, ability);
            }
            else if (program != 107 && target.Has(BattleCondition.Freeze) && !target.Has(BattleCondition.Petrify))
            {
                result = target.Hp;
            }
            else if (program is 100 or 107 || Hits(actor, target))
            {
                int element = command.Kind == BattleActionKind.Attack ? actor.Weapon!.Element : ability.Element;
                if ((element & target.Elements.Immune) == 0)
                {
                    result = Damage(actor, target, program, power, shortRange, out targetCritical, element);
                    critical |= targetCritical;
                    target.Status &= ~(uint)BattleCondition.Sleep;
                    if (program == 107 && target.IsPlayer)
                    {
                        target.Row = 0;
                    }
                    if (program is 8 or 100 or 107 && ability.Rate > _random.Word() % 100)
                    {
                        AlterStatus(target, ability);
                    }
                }
            }

            if (result is int amount)
            {
                missed = false;
                if (Performance?.Reflection is { } reflection && reflection.Counts[target.Slot] > 1)
                {
                    amount = Math.Clamp(amount * reflection.Counts[target.Slot], -9999, 9999);
                    result = amount;
                }
                damage += amount;
                target.Hp = Math.Clamp(target.Hp - amount, 0, target.MaxHp);
                target.UpdateHealth();
                if (amount > 0 && !actor.IsPlayer && target.GaugeEnabled && target.Alive)
                {
                    ChargeTrance(target);
                }
            }
            target.ShowImpact(Frame, result, targetCritical, ability.Type);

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

        Performance!.Miss = missed;
        Record(command, program, damage, missed, critical);
    }

    private void ChargeTrance(BattleUnit target)
    {
        if (target.Spirit == 0 || target.Has(BattleCondition.Petrify | BattleCondition.Venom | BattleCondition.Zombie | BattleCondition.Stop | BattleCondition.Trance | BattleCondition.Freeze))
        {
            return;
        }
        target.Trance = Math.Min(byte.MaxValue, target.Trance + _random.Word() % target.Spirit);
        if (target.Trance == byte.MaxValue)
        {
            ChangeTrance(target, true);
        }
    }

    private void ChangeTrance(BattleUnit target, bool active)
    {
        if (target.Has(BattleCondition.Trance) == active)
        {
            return;
        }
        target.Trance = active ? byte.MaxValue : 0;
        target.Status = active ? target.Status | (uint)BattleCondition.Trance : target.Status & ~(uint)BattleCondition.Trance;
        int pending = _commands.Count;
        _commands.Enqueue(new Command(BattleActionKind.Trance, target.Slot, target.Mask, 0));
        for (int i = 0; i < pending; i++)
        {
            _commands.Enqueue(_commands.Dequeue());
        }
    }

    private void UseItem(Command command)
    {
        int index = command.Ability - (_catalog.Items.Length - _catalog.ItemEffects.Length);
        ItemEffect item = _catalog.ItemEffects[index];
        BattleUnit target = Unit(System.Numerics.BitOperations.TrailingZeroCount((uint)command.TargetMask));
        if (!target.Active || !target.Targetable || _progress.ItemCount(command.Ability) == 0 || target.Alive == (item.Program == 72))
        {
            return;
        }

        _currentCommand = command;
        _progress.RemoveItem(command.Ability, 1);
        int amount;
        if (item.Program == 72)
        {
            amount = 1 + _random.Byte() % 10;
            target.Status &= ~item.Status;
        }
        else if (item.Program == 73)
        {
            amount = 0;
            target.Status &= ~item.Status;
        }
        else
        {
            amount = item.Power * 15;
        }
        if (IsUndead(target))
        {
            amount = -amount;
        }

        target.Hp = Math.Clamp(target.Hp + amount, 0, target.MaxHp);
        target.ShowImpact(Frame, -amount, false, 0);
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

    private int Damage(BattleUnit actor, BattleUnit target, int program, int power, bool shortRange, out bool critical, int element = 0)
    {
        int spread = (actor.Level + actor.Strength) >> (program is 8 or 100 or 102 or 107 ? 2 : 3);
        int variation = _random.Word() % (spread + 1);
        int basis = program switch
        {
            1 or 7 or 8 or 19 or 100 or 102 or 107 => actor.Strength,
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

        bool recovery = false;
        int defense = target.Defense;
        if (element != 0 && !ApplyElement(actor, target, element, ref strength, ref defense, ref recovery))
        {
            critical = false;
            return 0;
        }
        if (shortRange && Math.Abs(actor.Row - target.Row) > 1)
        {
            strength /= 2;
        }

        int criticalRange = actor.Spirit / 4;
        critical = program is not (19 or 100 or 102 or 107) && criticalRange > 0 && _random.Word() % criticalRange > _random.Word() % 100;
        if (critical)
        {
            strength *= 2;
        }

        int amount = Math.Min(9999, Math.Max(1, power - defense) * Math.Max(1, strength));
        return recovery ? -amount : amount;
    }

    private void Record(Command command, int program, int damage = 0, bool missed = false, bool critical = false)
    {
        _actions.Add(new BattleAction(Frame, command.Kind, command.Slot, command.TargetMask, command.Ability, program, damage, missed, critical));
    }
}
