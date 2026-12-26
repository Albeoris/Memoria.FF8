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
        if (Frame == performance.TranceChangeFrame)
        {
            BattleUnit actor = Unit(timing.Slot);
            actor.TranceModel = actor.Has(BattleCondition.Trance) && Resources.Assets.Catalog.BattleModels.HasTranceModel(actor.Member!.SerialId);
            actor.HiddenMeshes = 0;
            actor.TextureAnimations[2] = new TexturePlayback(actor.TextureFrame, true);
        }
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

    private BattleAttack ResolveAbility(Command command)
    {
        if (command.Kind == BattleActionKind.Throw)
        {
            return _catalog.Abilities[_catalog.Commands[command.SpellCommand].Ability];
        }
        bool party = !command.ReturnMagic && command.Kind is BattleActionKind.Attack or BattleActionKind.Steal or BattleActionKind.Spell;
        return party ? _catalog.Abilities[command.Ability] : Resources.Scene.Attacks[command.Ability];
    }

    private void BeginCommand(Command command)
    {
        BattleUnit actor = Unit(command.Slot);
        int program = 0;
        BattleReflection? reflection = null;
        if (!actor.CanAct && command.Kind is not (BattleActionKind.Death or BattleActionKind.ScriptSequence or BattleActionKind.Trance))
        {
            ReleaseGauge(command, actor);
            return;
        }

        if (command.Kind is not (BattleActionKind.ScriptSequence or BattleActionKind.Trance))
        {
            actor.FaceOpponent();
        }
        if (command.Kind is BattleActionKind.Attack or BattleActionKind.Steal or BattleActionKind.Throw or BattleActionKind.Spell or BattleActionKind.EnemyCommand or BattleActionKind.Counter or BattleActionKind.Death)
        {
            BattleAttack ability = ResolveAbility(command);
            program = command.Kind == BattleActionKind.Attack ? actor.Weapon!.Program : ability.Program;
            int cost = command.ReturnMagic ? 0 : actor.SpellCost(ability);
            command = command with { TargetMask = command.Reaction ? SelectTargets(command.TargetMask, false, false) : SelectTargets(command.TargetMask, ability) };
            if (command.TargetMask == 0 || command.Kind == BattleActionKind.Throw && _progress.ItemCount(command.Ability) == 0 || cost > actor.Mp || program == 63 && SwordPartner(actor) == null || actor.Has(BattleCondition.Silence) && (ability.Category & 2) != 0)
            {
                ReleaseGauge(command, actor);
                return;
            }

            if (command.Kind != BattleActionKind.Attack)
            {
                command = OfferCover(command, ability);
                actor.Mp -= cost;
                if (!actor.Supports(SupportAbility.ReflectNull))
                {
                    reflection = ReflectSpell(command.TargetMask, ability);
                }
            }
        }

        if (command.Kind == BattleActionKind.Item)
        {
            ItemEffect item = BattleItem(command.Ability) ?? throw new InvalidDataException($"Unsupported battle item {command.Ability}.");
            bool dead = TargetsDead(item);
            command = command with { TargetMask = SelectTargets(command.TargetMask, dead, !dead) };
            if (command.TargetMask == 0 || _progress.ItemCount(command.Ability) == 0)
            {
                ReleaseGauge(command, actor);
                return;
            }
        }

        _currentCommand = command;
        BattleAction scheduled = new(Frame, command.Kind, command.Slot, command.TargetMask, command.Ability, program, 0, false, false);
        Performance = new BattlePerformance(this, scheduled, reflection, command.ReturnMagic);
        if (reflection != null)
        {
            _currentCommand = command with { TargetMask = reflection.FirstTargets };
        }
    }

    private void ReleaseGauge(Command command, BattleUnit actor)
    {
        if (command.Reaction)
        {
            return;
        }
        BattleActionKind kind = command.Kind;
        if (kind == BattleActionKind.Spell && _commands.Any(command => command.Kind == BattleActionKind.Spell && command.Slot == actor.Slot))
        {
            return;
        }

        if (kind is BattleActionKind.Attack or BattleActionKind.Steal or BattleActionKind.Throw or BattleActionKind.Defend or BattleActionKind.EnemyCommand or BattleActionKind.Item or BattleActionKind.Spell)
        {
            actor.Queued = false;
            actor.Atb = 0;
        }
    }

    private void EndCommand(BattleCommandTiming timing)
    {
        BattleUnit actor = Unit(timing.Slot);
        if (timing.Kind == BattleActionKind.EnemyCommand)
        {
            foreach (BattleUnit unit in Units)
            {
                unit.CoveredAlly = null;
                unit.Covered = false;
            }
        }
        Command current = _currentCommand ?? throw new InvalidOperationException("A completed command requires an owner.");
        if (current.Reaction)
        {
            return;
        }
        ReleaseGauge(current, actor);
        if (actor.IsPlayer && timing.Kind is BattleActionKind.Attack or BattleActionKind.Steal or BattleActionKind.Throw or BattleActionKind.Spell or BattleActionKind.Item or BattleActionKind.Defend && actor.Has(BattleCondition.Trance))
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

        if (command.Kind == BattleActionKind.Throw && !SpendItem(command))
        {
            return;
        }

        BattleAttack ability = ResolveAbility(command);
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
            int? mpDamage = null;
            bool targetCritical = false;
            if (command.Kind == BattleActionKind.Steal)
            {
                result = Steal(actor, target, out bool success);
                missed = !success;
            }
            else if (command.Kind == BattleActionKind.Throw)
            {
                result = ThrowDamage(actor, target, _catalog.Weapons[command.Ability]);
            }
            else if (command.Kind != BattleActionKind.Attack && program is not (8 or 100 or 107))
            {
                result = ApplyAbility(actor, target, ability, out mpDamage);
            }
            else if (program != 107 && target.Has(BattleCondition.Freeze) && !target.Has(BattleCondition.Petrify))
            {
                result = target.Hp;
            }
            else if (program is 100 or 107 || command.Kind == BattleActionKind.Attack && actor.Supports(SupportAbility.Accuracy) || Hits(actor, target))
            {
                int element = command.Kind == BattleActionKind.Attack ? actor.Weapon!.Element : ability.Element;
                if ((element & target.Elements.Immune) == 0)
                {
                    result = Damage(actor, target, program, power, shortRange, out targetCritical, element);
                    critical |= targetCritical;
                    target.Status &= ~(uint)BattleCondition.Sleep;
                    if (command.Kind == BattleActionKind.Attack && actor.Supports(SupportAbility.AddStatus) && actor.Weapon!.Rate > _random.Word() % 100)
                    {
                        AlterStatus(target, _catalog.AddedStatuses[actor.Weapon.AddedStatus]);
                    }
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

            bool counter = CounterAttack(target, actor, command, ability);
            if (result is int amount)
            {
                missed = false;
                if (Performance?.Reflection is { } reflection && reflection.Counts[target.Slot] > 0)
                {
                    int multiplier = reflection.Counts[target.Slot] * (actor.Supports(SupportAbility.ReflectDouble) ? 2 : 1);
                    amount = Math.Clamp(amount * multiplier, -9999, 9999);
                    result = amount;
                }
                damage += amount;
                target.Hp = Math.Clamp(target.Hp - amount, 0, target.MaxHp);
                if (mpDamage is int mana)
                {
                    target.Mp = Math.Clamp(target.Mp - mana, 0, target.MaxMp);
                }
                target.UpdateHealth();
                if (amount > 0 && !actor.IsPlayer && target.IsPlayer)
                {
                    if (!counter && command.Kind == BattleActionKind.EnemyCommand)
                    {
                        AutoPotion(target);
                    }
                    target.ReactToDamage(ability);
                    if (target.GaugeEnabled && target.Alive)
                    {
                        ChargeTrance(target);
                    }
                }
            }
            if (command.Kind != BattleActionKind.Steal || result.HasValue)
            {
                target.ShowImpact(Frame, result, targetCritical, ability.Type, mpDamage);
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

        Performance!.Miss = missed;
        Record(command, program, damage, missed, critical);
    }

    private void ChargeTrance(BattleUnit target)
    {
        if (target.Spirit == 0 || target.Has(BattleCondition.Petrify | BattleCondition.Venom | BattleCondition.Zombie | BattleCondition.Stop | BattleCondition.Trance | BattleCondition.Freeze))
        {
            return;
        }
        int gain = target.Supports(SupportAbility.HighTide) ? target.Spirit : _random.Word() % target.Spirit;
        target.Trance = Math.Min(byte.MaxValue, target.Trance + gain);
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

    private int SelectTargets(int requested, BattleAttack ability)
    {
        return SelectTargets(requested, ability.TargetsDead, ability.Cursor is not (>= 6 and <= 12));
    }

    private int SelectTargets(int requested, bool targetsDead, bool retarget)
    {
        // The script chooses targets when the turn is scheduled. Revalidate at execution,
        // keeping the requested side if a single-target command needs a replacement.
        int valid = 0;
        int alternatives = 0;
        foreach (BattleUnit unit in Units)
        {
            if (!unit.Active || !unit.Targetable || (!unit.Alive && !(targetsDead && unit.IsPlayer)))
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

        if (valid != 0 || alternatives == 0 || !retarget)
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
        if (target.Supports(SupportAbility.Distract))
        {
            hit /= 2;
        }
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

    private static int PhysicalStatusMultiplier(BattleUnit actor, BattleUnit target, int strength)
    {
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
        return strength;
    }

    private int ThrowDamage(BattleUnit actor, BattleUnit target, ItemWeapon weapon)
    {
        if (target.Has(BattleCondition.Freeze) && !target.Has(BattleCondition.Petrify))
        {
            return target.Hp;
        }
        int strength = actor.Strength + _random.Word() % (1 + ((actor.Level + actor.Strength) >> 3));
        if (actor.Supports(SupportAbility.PowerThrow))
        {
            strength += strength / 2;
        }
        strength = PhysicalStatusMultiplier(actor, target, strength);
        if ((target.Monster!.Category & 128) != 0)
        {
            strength += strength / 2;
        }
        int power = Math.Max(1, weapon.Power * 2 - target.Defense);
        return Math.Min(9999, Math.Max(1, strength) * power);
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
        bool weaponStrike = program is >= 1 and <= 7;
        if (weaponStrike)
        {
            strength = actor.WeaponPowerMultiplier(target, strength);
            if (actor.Mp > 0 && actor.Supports(SupportAbility.MpAttack))
            {
                int cost = actor.MaxMp / 8;
                actor.Mp = cost == 0 ? 0 : Math.Max(0, actor.Mp - cost);
            }
        }
        strength = PhysicalStatusMultiplier(actor, target, strength);

        if (weaponStrike && actor.Member?.Slot == 3 && actor.Has(BattleCondition.Trance))
        {
            strength *= 2;
        }
        if (program != 19 && actor.Heading == target.Heading)
        {
            strength += strength / 2;
        }

        bool recovery = false;
        int defense = target.Defense;
        if (defense > 0 && target.Supports(SupportAbility.GambleDefense))
        {
            defense = _random.Word() % (defense * 2);
        }
        if (element != 0 && !ApplyElement(actor, target, element, ref strength, ref defense, ref recovery))
        {
            critical = false;
            return 0;
        }
        if (shortRange && !actor.Supports(SupportAbility.LongReach) && Math.Abs(actor.Row - target.Row) > 1)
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
        if (weaponStrike && actor.Supports(SupportAbility.Healer) && !IsUndead(target))
        {
            target.FaceOpponent();
            recovery = true;
        }
        return recovery ? -amount : amount;
    }

    private void Record(Command command, int program, int damage = 0, bool missed = false, bool critical = false)
    {
        _actions.Add(new BattleAction(Frame, command.Kind, command.Slot, command.TargetMask, command.Ability, program, damage, missed, critical));
    }
}
