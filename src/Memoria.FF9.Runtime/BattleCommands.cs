using System.Numerics;
using Memoria.Battle;
using Memoria.FF9.Events;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Battle
{
    private void TickCommand()
    {
        if (Performance != null && Frame >= Performance.Timing.End && !ContinueGuestCast())
        {
            EndCommand(Performance.Timing);
            Performance = null;
            _currentCommand = null;
        }
        if (_interaction != null)
        {
            return;
        }
        if (Performance == null && _pendingResult == null && _escapeQueued)
        {
            BeginEscape();
        }
        if (Performance == null && _pendingResult == null && Phase is not (DefeatPhase or EscapePhase) && TryTakeCommand(out Command command))
        {
            BeginCommand(command);
        }
        if (_interaction != null || Performance is not BattlePerformance performance)
        {
            return;
        }

        BattleCommandTiming timing = performance.Timing;
        if (performance.Titles.Contains(Frame) && _currentCommand is { PlayerOrder: true } performing)
        {
            ShowCommandTitle(performing);
        }
        if (Frame == performance.TranceChangeFrame)
        {
            BattleUnit actor = Unit(timing.Slot);
            actor.TranceModel = actor.Has(BattleCondition.Trance) && Resources.Assets.Catalog.BattleModels.HasTranceModel(actor.Member!.SerialId);
            actor.SetScriptMeshes(ushort.MaxValue, hide: false);
            actor.TextureAnimations[2] = new TexturePlayback(actor.TextureFrame, true);
        }
        foreach (BattleStatusReset reset in performance.StatusResets)
        {
            if (reset.Frame != Frame)
            {
                continue;
            }
            BattleUnit unit = Unit(reset.Slot);
            if (reset.Initialize)
            {
                unit.ResetStatuses();
            }
            else
            {
                RemoveStatuses(unit, BattleStatusReset.Removable);
            }
        }
        if (performance.Sequence != null)
        {
            foreach (BattleVisualStep step in performance.Sequence.ChangesAt(Frame - timing.Start))
            {
                ApplySequenceChange(timing, step);
            }
        }
        foreach (BattleMeshChange change in performance.MeshChanges)
        {
            if (change.Frame == Frame)
            {
                Unit(change.Slot).HiddenMeshes = change.HiddenMeshes;
            }
        }
        TickSounds(performance);
        int target = performance.TargetsAt(Frame);
        if (_guestCast is { } cast)
        {
            // A host presentation may signal the same target more than once.
            // The source command owns the contact count and its repetitions.
            target &= ~cast.ResolvedTargets;
            cast.ResolvedTargets |= target;
        }
        if (target != 0 || Frame == timing.Impact && timing.Kind == BattleActionKind.ScriptSequence)
        {
            Command running = _currentCommand ?? throw new InvalidOperationException("An active battle performance requires a command.");
            Resolve(running with { TargetMask = target });
            QueueFigures(performance, Frame);
        }
    }

    private bool TryTakeCommand(out Command selected)
    {
        // Temporary incapacitation does not cancel an order. Scan past
        // blocked actors without changing the order of the remaining queue.
        selected = default;
        bool found = false;
        bool preparing = false;
        for (int remaining = _commands.Count; remaining > 0; remaining--)
        {
            Command command = _commands.Dequeue();
            if (!found && !preparing && !CommandBlocked(command))
            {
                // A mobile actor raising a weapon owns the next position.
                // Other orders cannot pass it as they can a stopped actor.
                preparing = WaitingForInput && command.RequiresActiveTime || WaitingForStance(command);
                if (!preparing)
                {
                    selected = command;
                    found = true;
                    continue;
                }
            }
            _commands.Enqueue(command);
        }
        return found;
    }

    private bool CommandBlocked(Command command)
    {
        if (_charging is { Remaining: > 0 } charge && charge.Order == command)
        {
            return true;
        }
        if (command.Kind == BattleActionKind.ScriptSequence || command.CommandId is 56 or 58 or > 59)
        {
            return false;
        }

        BattleUnit actor = Unit(command.Slot);
        const BattleCondition blocked = BattleCondition.Petrify | BattleCondition.Venom | BattleCondition.Stop | BattleCondition.Freeze;
        return actor.Has(blocked) || command.CommandId == 57 && !actor.Alive;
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
            bool? opening = Frame == timing.Start && !required ? Performance?.Sequence?.OpeningCamera : null;
            if (opening ?? SelectEnemyCamera(timing, required))
            {
                SetActionCamera(step.Value, timing);
            }
            return;
        }

        if (step.Operation is BattleVisualOperation.Message or BattleVisualOperation.Title)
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
            bool attackTitle = (step.Value & 128) != 0;
            ShowBattleMessage(message, attackTitle ? 1 : 3, attackTitle || step.Operation == BattleVisualOperation.Title);
            return;
        }

        if (step.Operation == BattleVisualOperation.TargetBone)
        {
            Unit(timing.Slot).TargetBone = (byte)step.Value;
            return;
        }

        if (step.Operation == BattleVisualOperation.Scale)
        {
            // Sequence transforms affect the mesh only. The event script owns the shadow.
            Unit(timing.Slot).Scale = step.Value;
            return;
        }

        int property = step.Operation switch
        {
            BattleVisualOperation.Shadow => 54,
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
            return _abilities[_catalog.Commands[command.CommandId].Ability];
        }
        return command.PlayerOrder && !command.ReturnMagic ? GuestCommand(command)?.Attack ?? _abilities[command.Ability] : Resources.Scene.Attacks[command.Ability];
    }

    private void BeginCommand(Command command)
    {
        if (_charging?.Order == command)
        {
            _charging = null;
        }
        BattleUnit actor = Unit(command.Slot);
        if (command.CommandId == 57)
        {
            if (_eidolonOwner != actor.Slot || !actor.Has(BattleCondition.Trance))
            {
                return;
            }
            command = command with { Ability = _eidolonAbility };
        }

        int program = 0;
        BattleReflection? reflection = null;
        if (command.Kind == BattleActionKind.Spear && (!actor.Has(BattleCondition.Jump) || !actor.Alive || !actor.Active))
        {
            ReleaseGauge(command, actor);
            return;
        }
        if (!actor.CanAct && command.CommandId != 58 && command.Kind is not (BattleActionKind.Death or BattleActionKind.ScriptSequence or BattleActionKind.Trance or BattleActionKind.Spear))
        {
            ReleaseGauge(command, actor);
            return;
        }

        if (command.Kind is not (BattleActionKind.ScriptSequence or BattleActionKind.Trance))
        {
            bool ordinary = command.CommandId < 54 && command.Kind != BattleActionKind.Death;
            if (ordinary && actor.Has(BattleCondition.Heat))
            {
                if (AlterStatus(actor, (uint)BattleCondition.Death) == BattleImpactSymbol.Death)
                {
                    ShowStatusSymbol(actor, BattleImpactSymbol.Death);
                }
                ReleaseGauge(command, actor);
                return;
            }
            actor.FaceOpponent();
            if (ordinary && !command.Reaction && actor.Guest == null && actor.Member?.Slot == 2 && _machine.Globals[17] != 0 && _random.Byte() < 64)
            {
                RejectCommand(command, actor, 27);
                return;
            }
            if (command.Kind == BattleActionKind.Attack && command.TargetMask > 15 && CannotReach(actor))
            {
                RejectCommand(command, actor, 23);
                return;
            }
        }
        if (command.Kind == BattleActionKind.Trance && actor.Has(BattleCondition.Trance))
        {
            FollowMessage(6);
        }
        if (command.Kind is BattleActionKind.Item or BattleActionKind.Throw && _progress.ItemCount(command.Ability) == 0)
        {
            RejectCommand(command, actor, 24);
            return;
        }

        if (command.UsesAbility)
        {
            BattleAttack ability = ResolveAbility(command);
            if (actor.Has(BattleCondition.Silence) && (ability.Category & 2) != 0)
            {
                RejectCommand(command, actor, 21);
                return;
            }
            // The partner check requires the listed MP before a cost reduction.
            if (command.CommandId == 31 && (actor.Mp < ability.MpCost || SwordPartner(actor) == null))
            {
                RejectCommand(command, actor, 15);
                return;
            }
            program = command.Kind == BattleActionKind.Attack ? actor.Weapon!.Program : ability.Program;
            BattleGuestCommand? guest = GuestCommand(command);
            int cost = command.ReturnMagic ? 0 : guest?.Cost ?? SpellCost(actor, ability);
            command = command with { TargetMask = command.Reaction ? SelectTargets(command.TargetMask, false, false) : SelectTargets(command.TargetMask, ability) };
            if (command.TargetMask == 0)
            {
                RejectCommand(command, actor);
                return;
            }
            if (cost > actor.Mp)
            {
                RejectCommand(command, actor, 22);
                return;
            }

            if (guest != null)
            {
                if (!CommitGuestCommand(actor, guest, command))
                {
                    RejectCommand(command, actor);
                    return;
                }
                if (_guestCast == null)
                {
                    ApplyMpDamage(actor, cost);
                    FinishWithoutPerformance(command, actor, executed: true);
                    return;
                }
                guest = _guestCast.Current;
                if (guest.SelectOwnTargets)
                {
                    BattleGuestSelection selection = GuestSelection(actor, command.TargetMask);
                    command = command with { TargetMask = selection.Targets(guest) };
                }
                if (command.Kind != BattleActionKind.Attack)
                {
                    ability = guest.Attack;
                    program = ability.Program;
                }
                if (guest.RandomTarget)
                {
                    command = command with { TargetMask = RandomTarget(command.TargetMask) };
                }
            }

            if (guest == null && command.Kind == BattleActionKind.Spell && !command.ReturnMagic && !PrepareSkill(actor, ability, ref command))
            {
                RejectCommand(command, actor);
                return;
            }

            if (command.Kind == BattleActionKind.Jump)
            {
                StartJump(actor, command.TargetMask);
                command = command with { TargetMask = actor.Mask };
            }
            else if (command.Kind != BattleActionKind.Attack)
            {
                command = OfferCover(command, ability);
                if (command.CommandId is 16 or 18 or 20)
                {
                    command = command with { ShortSummon = UseShortSummon(actor, command.Ability, ability) };
                }
                ApplyMpDamage(actor, cost);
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
            if (command.TargetMask == 0)
            {
                RejectCommand(command, actor);
                return;
            }
        }

        StartContact(command, actor, program, reflection, true);
    }

    private void StartPerformance(Command command, BattleUnit actor, int program, BattleReflection? reflection)
    {
        if (reflection != null && GuestCommand(command)?.Presentation is { } visual)
        {
            reflection = reflection with { Effect = visual.VisualId };
        }
        bool submitted = command.PlayerOrder && !command.Reaction && command.CommandId < 55;
        if (submitted && actor.Stance is { Motion: 9 } ready)
        {
            actor.Stance = ready with { Waiting = DoubleCast(command.CommandId) && _commands.Any(next => next.Slot == actor.Slot && next.CommandId == command.CommandId) };
        }
        _currentCommand = command;
        BattleAction scheduled = new(Frame, command.Kind, command.Slot, command.TargetMask, command.Ability, program, 0, false, false);
        Performance = new BattlePerformance(this, scheduled, reflection, command, selectOpeningCamera: () => SelectOptionalCamera(scheduled.Slot, scheduled.TargetMask));
        VoiceCommand(command, actor);
        if (submitted && !actor.CommandIdle)
        {
            actor.Stance = null;
        }
        if (reflection != null)
        {
            _currentCommand = command with { TargetMask = reflection.FirstTargets };
        }
    }

    private void RejectCommand(Command command, BattleUnit actor, int? message = null)
    {
        if (message.HasValue)
        {
            FollowMessage(message.Value);
        }
        if (command.Kind == BattleActionKind.Spear)
        {
            Land(actor);
        }
        FinishWithoutPerformance(command, actor, executed: false);
    }

    private void FinishWithoutPerformance(Command command, BattleUnit actor, bool executed)
    {
        FinishOrder(command, actor, executed);
        if (!actor.Queued)
        {
            actor.CancelStance();
        }
    }

    private void ReleaseGauge(Command command, BattleUnit actor)
    {
        if (command.Reaction || command.CommandId is 57 or 58)
        {
            return;
        }
        BattleActionKind kind = command.Kind;
        // Jump retains its gauge until landing. The status timer runs
        // independently as soon as the takeoff command starts.
        if (kind is BattleActionKind.Jump or BattleActionKind.Spear && actor.Has(BattleCondition.Jump))
        {
            return;
        }
        if (DoubleCast(command.CommandId) && _commands.Any(next => next.Slot == actor.Slot && next.CommandId == command.CommandId))
        {
            return;
        }

        if (command.PlayerOrder || kind == BattleActionKind.EnemyCommand)
        {
            actor.Queued = false;
            actor.Atb = Assisted(actor) ? actor.MaxAtb - 1 : 0;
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
        FinishOrder(current, actor, executed: true);
        if (timing.Kind == BattleActionKind.Spear)
        {
            if (actor.Has(BattleCondition.Trance))
            {
                StartJump(actor, actor.JumpTargets);
                LeaveGround(actor);
            }
            else
            {
                Land(actor);
            }
        }
    }

    private void FinishOrder(Command current, BattleUnit actor, bool executed)
    {
        if (Assisted(actor))
        {
            actor.Atb = actor.MaxAtb - 1;
        }
        if (current.CommandId == 57)
        {
            StartEidolon(actor, current);
            return;
        }
        if (current.Reaction || current.CommandId == 58)
        {
            return;
        }
        ReleaseGauge(current, actor);
        if (actor.IsPlayer && current.PlayerOrder && current.Kind != BattleActionKind.Jump && actor.Has(BattleCondition.Trance))
        {
            if (!Assisted(actor))
            {
                actor.Trance = BattleTrance.Remaining(actor.Trance, actor.Level, actor.Spirit, DoubleCast(current.CommandId));
            }
            if (executed && current.CommandId == 18 && actor.Trance > 0)
            {
                StartEidolon(actor, current);
            }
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
            Record(command, sequence.Program);
            return;
        }

        if (command.Kind == BattleActionKind.Jump)
        {
            LeaveGround(actor);
            Record(command, 0);
            return;
        }

        if (command.Kind == BattleActionKind.Defend)
        {
            actor.Status |= (uint)BattleCondition.Defend;
            actor.Stance = new BattleStance(12, 0, false);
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
        bool weaponStrike = command.Kind == BattleActionKind.Attack || _guestCast?.Current.UseWeapon == true;
        if (weaponStrike)
        {
            ItemWeapon weapon = actor.Weapon ?? throw new InvalidDataException("A physical attack requires a weapon.");
            program = weapon.Program;
            power = weapon.Power;
            shortRange = (weapon.Category & 3) == 1;
            if (program is < 1 or > 7)
            {
                throw new NotSupportedException($"Unsupported weapon program {program} with element {weapon.Element}.");
            }
        }
        else
        {
            program = ability.Program;
            power = ability.Power;
            shortRange = _guestCast?.Current.RequiresReach ?? true;
            if (Performance is { Sequence: not null, HasCalculation: false })
            {
                Record(command, program);
                return;
            }
        }

        if (program == 57)
        {
            Flee(command);
            return;
        }
        if (program == 61)
        {
            Charge(command);
            return;
        }
        if (program == 45)
        {
            Sacrifice(actor, command);
            return;
        }
        if (program == 41)
        {
            WhiteDraw(command);
            return;
        }
        int? breath = null;
        if (program == 40)
        {
            BattleUnit source = Unit(BitOperations.TrailingZeroCount((uint)command.TargetMask));
            breath = Math.Min(9999, source.MaxHp - source.Hp);
            command = command with { TargetMask = Units.Where(IsEnemyTarget).Sum(unit => unit.Mask) };
        }

        long damage = 0;
        bool critical = false;
        bool missed = true;
        foreach (BattleUnit target in Units)
        {
            if ((target.Mask & command.TargetMask) == 0)
            {
                continue;
            }

            int? result = null;
            int stolen = byte.MaxValue;
            int? mpDamage = null;
            bool directHp = false;
            bool damageAtZero = false;
            BattleImpactSymbol symbols = BattleImpactSymbol.None;
            bool trouble = SpreadsTroubleDamage(program) && target.Has(BattleCondition.Trouble);
            bool targetCritical = false;
            uint weaponStatus = 0;
            if (_guestCast?.Current.TargetLevelMultiple is > 0 and int divisor && target.Level % divisor != 0)
            {
                result = null;
            }
            else if (breath.HasValue)
            {
                result = breath;
                damageAtZero = true;
            }
            else if (command.Kind == BattleActionKind.Steal || _guestCast?.Current is { Steal: true, UseWeapon: false, Attack.Program: 0 })
            {
                result = Steal(actor, target, out stolen);
                damageAtZero = result.HasValue;
                missed = stolen == byte.MaxValue;
            }
            else if (program == 6 && (target == actor || target.Has(BattleCondition.Petrify | BattleCondition.Death)))
            {
                result = null;
            }
            else if (program is >= 1 and <= 8 or 42 or 100 && target.Has(BattleCondition.Freeze) && !target.Has(BattleCondition.Petrify))
            {
                // A frozen target shatters before accuracy, damage and drain.
                target.Hp = 0;
                target.UpdateHealth();
                FollowMessage(19);
                result = 0;
            }
            else if (command.Kind == BattleActionKind.Throw)
            {
                result = ThrowDamage(actor, target, _catalog.Weapons[command.Ability]);
            }
            else if (_guestCast?.Current.StatusOnly == true)
            {
                if (Hits(actor, target))
                {
                    result = ApplyStatus(target, AbilityStatuses(ability), out symbols);
                }
            }
            else if (!weaponStrike && program is not (8 or 100 or 107))
            {
                result = ApplyAbility(actor, target, ability, out mpDamage, out symbols, out directHp, out damageAtZero);
            }
            else if (program is 100 or 107 || command.Kind == BattleActionKind.Attack && actor.Supports(SupportAbility.Accuracy) || Hits(actor, target))
            {
                CombatContact? contact = _guestCast?.Current.SourceContact;
                bool weaponElement = weaponStrike || contact?.UsesWeaponElement == true;
                int element = weaponElement ? actor.Weapon!.Element : ability.Element;
                byte? elementPercent = weaponElement ? actor.Guest?.WeaponElementPercent : contact?.ElementPercent;
                result = Damage(actor, target, program, power, shortRange, out targetCritical, element, elementPercent);
                if (!result.HasValue)
                {
                    symbols = BattleImpactSymbol.Guard;
                }
                else
                {
                    critical |= targetCritical;
                    if (program == 6)
                    {
                        ApplyHpDamage(actor, -result.Value);
                        actor.UpdateHealth();
                        actor.ShowImpact(Frame, -result.Value, false, 0);
                    }
                    else if (weaponStrike && actor.Guest is { WeaponStatuses: not 0 } visitor && visitor.WeaponStatusChance > _random.Word() % 100)
                    {
                        weaponStatus = (uint)visitor.WeaponStatuses;
                    }
                    else if (command.Kind == BattleActionKind.Attack && actor.Supports(SupportAbility.AddStatus) && actor.Weapon!.Rate > _random.Word() % 100)
                    {
                        weaponStatus = _catalog.AddedStatuses[actor.Weapon.AddedStatus];
                    }
                    if (program == 107 && target.IsPlayer)
                    {
                        target.Row = 0;
                    }
                    if (program is 8 or 100 or 107 && ability.Rate > _random.Word() % 100)
                    {
                        symbols |= AlterStatus(target, ability) & BattleImpactSymbol.Death;
                    }
                }
            }

            if (result > 0 && program is >= 1 and <= 5 or 7 or 8 or 42 or 48 && actor.HealsWithWeapon && !IsUndead(target))
            {
                target.FaceOpponent();
                result = -result.Value;
            }
            if (symbols == BattleImpactSymbol.Guard)
            {
                missed = false;
            }
            if (_guestCast?.Current is { Steal: true, Attack.Program: not 0 } && target.Monster != null)
            {
                Steal(actor, target, out stolen);
            }
            bool showZeroHp = false;
            bool hitMotion = false;
            bool counter = CounterAttack(target, actor, command, ability);
            if (result is int amount)
            {
                missed = false;
                amount = ResolveContactAmount(actor, target, ability, amount, directHp, damageAtZero, ref mpDamage, out showZeroHp);
                // Life and Death on undead assign HP without a damage reaction. A direct
                // reduction to a nonzero HP value can still trigger the target's hit pose.
                bool setHp = directHp && program is 22 or 25 or 27 && ability.Power != 0;
                bool damageContact = directHp ? setHp || program is 93 or 105 : amount > 0 || amount == 0 && damageAtZero;
                if (setHp || !directHp && damageContact && target != actor && !target.Has(BattleCondition.Petrify))
                {
                    // A rear hit turns its recipient at contact, before a second
                    // attacker can benefit from the same opening.
                    target.FaceOpponent();
                }
                result = amount;
                // Capture the recipient's pose before a fatal hit changes its state.
                hitMotion = damageContact && target.CanPlayHitMotion(actor, ability.Category, weaponStatus);
                damage += amount;
                bool alive = target.Alive;
                (int hp, int mp) = _guestCast?.ActiveLinks?.Absorb?.Invoke(amount, target.Hp, target.Mp) ?? default;
                if (amount <= 0 || directHp || !AbsorbChargeDamage(target, amount))
                {
                    ApplyHpDamage(target, amount, directHp);
                }
                if (mpDamage is int mana)
                {
                    ApplyMpDamage(target, mana);
                }
                target.UpdateHealth();
                if (alive && !target.Alive && !target.IsPlayer)
                {
                    _guestCast?.Command.DefeatedTarget?.Invoke();
                }
                if (hp != 0 || mp != 0)
                {
                    actor.Hp = Math.Clamp(actor.Hp + hp, 0, actor.MaxHp);
                    actor.Mp = Math.Clamp(actor.Mp + mp, 0, actor.MaxMp);
                    actor.UpdateHealth();
                    actor.ShowImpact(Frame, hp == 0 ? null : -hp, false, 0, mp == 0 ? null : -mp);
                }
                if (amount > 0 && trouble)
                {
                    ShareTroubleDamage(target, amount);
                }
                if (damageContact && !actor.IsPlayer && target.IsPlayer)
                {
                    if (target.Alive && amount > 0)
                    {
                        target.Guest?.Gauge?.ReceiveHit(amount, target.MaxHp, target.Status, _random.Word);
                    }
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
            // A weapon can put its victim to sleep after the same strike woke it.
            // Death from the blow itself prevents the secondary application.
            if (weaponStatus != 0 && target.Alive && ((weaponStatus & (uint)BattleCondition.Death) == 0 || !target.Has(BattleCondition.EasyKill)))
            {
                symbols |= AlterStatus(target, weaponStatus) & BattleImpactSymbol.Death;
            }
            if (result.HasValue || symbols == BattleImpactSymbol.None)
            {
                RestoreAssistedVitals(target);
            }
            if (command.Kind != BattleActionKind.Steal || result.HasValue)
            {
                // Direct HP assignments can produce a hit pose without
                // displaying a numerical damage figure.
                target.ShowImpact(Frame, result, targetCritical, ability.Type, mpDamage, symbols, directHp, showZeroHp, hitMotion);
            }

            VoiceContact(command, actor, target, result, targetCritical, symbols, stolen);
            NotifyEnemy(actor, target, command);
        }

        Performance!.Miss = missed;
        if (program == 52 && Performance != null)
        {
            Performance.ItemSpent = true;
        }
        Record(command, program, (int)Math.Clamp(damage, int.MinValue, int.MaxValue), missed, critical);
    }

    private void ChargeTrance(BattleUnit target)
    {
        if (!BattleTrance.CanCharge(target.Spirit, (BattleCondition)target.Status))
        {
            return;
        }
        target.Trance = BattleTrance.Charge(target.Trance, target.Spirit, target.Supports(SupportAbility.HighTide), _random.Word);
        if (target.Trance == byte.MaxValue)
        {
            ChangeTrance(target, true);
        }
    }

    private void ChangeTrance(BattleUnit target, bool active)
    {
        target.Trance = active ? byte.MaxValue : 0;
        if (active)
        {
            if (AlterStatus(target, (uint)BattleCondition.Trance) != BattleImpactSymbol.None)
            {
                return;
            }
        }
        else
        {
            if (RemoveStatuses(target, (uint)BattleCondition.Trance) == 0)
            {
                return;
            }
            ClearEidolon(target);
        }
        if (ReadySlot == target.Slot && _choices.Count > 0)
        {
            ResetSelection();
        }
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

        return RandomTarget(alternatives);
    }

    private int ResolveContactAmount(BattleUnit actor, BattleUnit target, BattleAttack ability, int amount, bool directHp, bool damageAtZero, ref int? mpDamage, out bool showZeroHp)
    {
        showZeroHp = false;
        int? contactLimit = directHp ? null : _guestCast?.Current.DamageLimit;
        if (!directHp && _guestCast?.ActiveLinks?.ScaleDamage is { } scale)
        {
            amount = Math.Clamp(scale(amount), -NativeDamageLimit, contactLimit ?? NativeDamageLimit);
        }
        else if (contactLimit is int limit)
        {
            // Fixed damage bypasses the formula-specific caps.
            amount = Math.Min(amount, limit);
        }
        if (!directHp && _guestCast?.Current.DamageMultiplier is int factor && factor != 1)
        {
            amount = (int)Math.Clamp((long)amount * factor, -NativeDamageLimit, contactLimit ?? NativeDamageLimit);
        }
        if ((ability.Category & 8) != 0)
        {
            RemoveStatuses(target, (uint)(BattleCondition.Confuse | BattleCondition.Sleep));
        }
        if ((ability.Category & 16) != 0)
        {
            target.Status &= ~((uint)BattleCondition.Vanish & ~target.PermanentStatuses);
        }
        if (!directHp && Performance?.Reflection is { } reflection && reflection.Counts[target.Slot] > 0)
        {
            int multiplier = reflection.Counts[target.Slot] * (actor.Supports(SupportAbility.ReflectDouble) ? 2 : 1);
            amount = (int)Math.Clamp((long)amount * multiplier, -NativeDamageLimit, contactLimit ?? NativeDamageLimit);
        }
        if (!directHp && target.Guest is { } recipient)
        {
            amount = recipient.Modifiers.Incoming(amount);
        }
        if (!directHp && _currentCommand is { } action)
        {
            amount = FinalHpDamage(actor, action.CommandId, amount, damageAtZero);
        }
        if (!directHp && target.Has(BattleCondition.Petrify))
        {
            showZeroHp = amount != 0;
            amount = 0;
            if (mpDamage.HasValue)
            {
                mpDamage = 0;
            }
        }
        showZeroHp |= amount == 0 && damageAtZero;
        return amount;
    }

    private int RandomTarget(int alternatives)
    {
        int index = BattleGuestSelection.RandomIndex(_random.Byte(), BitOperations.PopCount((uint)alternatives));
        for (int i = 0; i < index; i++)
        {
            alternatives &= alternatives - 1;
        }

        return alternatives & -alternatives;
    }

    private bool Hits(BattleUnit actor, BattleUnit target)
    {
        int hit = _guestCast?.Current.Accuracy ?? actor.Guest?.Accuracy ?? 100;
        hit = actor.Guest?.Modifiers.Accuracy(hit) ?? hit;
        if (actor.Has(BattleCondition.Blind | BattleCondition.Confuse))
        {
            hit /= 2;
        }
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
        return _random.Word() % 100 < hit && (_random.Word() % 100 >= evasion || actor == target);
    }

    private static int PhysicalStatusMultiplier(BattleUnit actor, BattleUnit target, int strength)
    {
        return PhysicalStatusMultiplier((BattleCondition)actor.Status, (BattleCondition)target.Status, strength);
    }

    private static int PhysicalStatusMultiplier(BattleCondition actor, BattleCondition target, int strength)
    {
        if ((actor & BattleCondition.Mini) != 0)
        {
            strength = 1;
        }
        else if ((actor & (BattleCondition.Trance | BattleCondition.Berserk)) != 0)
        {
            strength = BattleTrance.Boost(strength);
        }
        return TargetStatusMultiplier(target, strength);
    }

    private static int TargetStatusMultiplier(BattleCondition target, int strength)
    {
        if ((target & (BattleCondition.Defend | BattleCondition.Protect)) != 0)
        {
            strength /= 2;
        }
        if ((target & (BattleCondition.Sleep | BattleCondition.Mini)) != 0)
        {
            strength += strength / 2;
        }
        return strength;
    }

    private int ThrowDamage(BattleUnit actor, BattleUnit target, ItemWeapon weapon)
    {
        int variation = StrengthVariation(actor.Level, actor.Strength, _random.Word());
        return ThrowDamage(actor, target, weapon, variation);
    }

    private static int ThrowDamage(BattleUnit actor, BattleUnit target, ItemWeapon weapon, int variation)
    {
        return ThrowDamage(actor.Strength + variation, actor.Supports(SupportAbility.PowerThrow), weapon.Power, (BattleCondition)actor.Status, (BattleCondition)target.Status, target.Defense, (target.Monster!.Category & 128) != 0);
    }

    private static int ThrowDamage(int strength, bool powerThrow, int weaponPower, BattleCondition actor, BattleCondition target, int defense, bool flying)
    {
        if (powerThrow)
        {
            strength += strength / 2;
        }
        strength = PhysicalStatusMultiplier(actor, target, strength);
        if (flying)
        {
            strength += strength / 2;
        }
        int power = Math.Max(1, weaponPower * 2 - defense);
        return Math.Min(9999, Math.Max(1, strength) * power);
    }

    private bool CannotReach(BattleUnit actor)
    {
        return Resources.Scene.Flags.HasFlag(BattleSceneFlags.NoCloseAttacks) && (actor.Weapon!.Category & 1) != 0;
    }

    private int WeaponPower(BattleUnit actor, int power)
    {
        if (actor.Weapon!.Program == 7)
        {
            power += actor.Level;
        }
        return Resources.Scene.Flags.HasFlag(BattleSceneFlags.ReverseAttack) ? Math.Max(1, 60 - power) : power;
    }

    private static bool IsWeaponStrike(int program) => program is >= 1 and <= 7;

    private static int PhysicalSpread(BattleUnit actor, int program)
    {
        return (actor.Level + actor.Strength) >> (program is 8 or 100 or 102 or 107 ? 2 : 3);
    }

    private int PhysicalStrength(BattleUnit actor, BattleUnit target, int program, int strength)
    {
        strength = PhysicalStatusMultiplier(actor, target, strength);
        if (IsWeaponStrike(program) && program != 6 && actor.Has(BattleCondition.Trance))
        {
            strength = BattleTrance.Weapon(actor.Member?.Slot, strength);
        }
        // Holding escape exposes the whole party at contact, even members unable to run.
        // It shares the rear attack bonus regardless of the displayed pose.
        if (program != 19 && (actor.Heading == target.Heading || _escapeHeld && target.IsPlayer))
        {
            strength += strength / 2;
        }
        return strength;
    }

    private static int RowStrength(BattleUnit actor, BattleUnit target, int strength, bool shortRange)
    {
        return shortRange && !actor.Supports(SupportAbility.LongReach) && Math.Abs(actor.Row - target.Row) > 1 ? strength / 2 : strength;
    }

    private const int NativeDamageLimit = 9999;

    private int HitPointLimit(bool recovery)
    {
        return recovery ? NativeDamageLimit : _guestCast?.Current.DamageLimit ?? NativeDamageLimit;
    }

    private static int PhysicalAmount(int strength, int power, int defense, int limit = NativeDamageLimit)
    {
        return Math.Min(limit, Math.Max(1, power - defense) * Math.Max(1, strength));
    }

    private readonly record struct PhysicalStrike(int Strength, int Defense, bool Absorb, bool Blocked, int NeutralStrength, int NeutralDefense, byte ElementPercent)
    {
        public int Amount(int power, bool critical)
        {
            int scale = critical ? 2 : 1;
            int elemental = Blocked ? 0 : PhysicalAmount(Strength * scale, power, Defense, int.MaxValue);
            if (Absorb)
            {
                elemental = -elemental;
            }
            if (ElementPercent == 100)
            {
                return elemental;
            }
            int neutral = PhysicalAmount(NeutralStrength * scale, power, NeutralDefense, int.MaxValue);
            return CombatAffinities.MixPhysicalDamage(neutral, elemental, ElementPercent);
        }
    }

    private static PhysicalStrike PrepareStrike(BattleUnit actor, BattleUnit target, int strength, int defense, int element, bool shortRange, byte? elementPercent, int? boostElement = null)
    {
        // The elemental part may ignore defense on absorption. Both parts use the same variance and critical roll.
        strength = RowStrength(actor, target, strength, shortRange);
        int neutralStrength = strength;
        int neutralDefense = defense;
        bool absorb = false;
        BoostElement(actor, boostElement ?? element, ref strength);
        bool blocked = element != 0 && elementPercent != 0 && !ApplyElement(target, element, ref strength, ref defense, ref absorb);
        return new PhysicalStrike(strength, defense, absorb, blocked, neutralStrength, neutralDefense, elementPercent ?? 100);
    }

    private int? Damage(BattleUnit actor, BattleUnit target, int program, int power, bool shortRange, out bool critical, int element = 0, byte? elementPercent = null, int? boostElement = null)
    {
        int spread = PhysicalSpread(actor, program);
        int variation = _random.Word() % (spread + 1);
        int basis = program switch
        {
            1 or 6 or 7 or 8 or 19 or 100 or 102 or 107 => actor.Strength,
            2 => (actor.Strength + actor.Spirit) / 2,
            3 => (actor.Strength + actor.Dexterity) / 2,
            4 => (actor.Strength + actor.Magic) / 2,
            5 => _random.Word() % Math.Max(1, actor.Strength),
            _ => throw new NotSupportedException($"Unsupported attack program {program}.")
        };

        int strength = basis + variation;
        bool weaponStrike = IsWeaponStrike(program);
        if (weaponStrike)
        {
            power = WeaponPower(actor, power);
            strength = actor.WeaponPowerMultiplier(target, strength);
        }
        strength = PhysicalStrength(actor, target, program, strength);

        int defense = _guestCast?.Current.IgnoreDefense == true ? 0 : target.Defense;
        if (program != 19 && defense > 0 && target.Supports(SupportAbility.GambleDefense))
        {
            defense = _random.Word() % (defense * 2);
        }
        if (program == 6)
        {
            element = 0;
        }
        else if (program is 8 or 100 or 107 && actor.Supports(SupportAbility.MagicElementNull))
        {
            boostElement = element;
            element = 0;
        }
        PhysicalStrike strike = PrepareStrike(actor, target, strength, defense, element, shortRange, elementPercent, boostElement);
        if (strike is { Blocked: true, ElementPercent: 100 })
        {
            critical = false;
            return null;
        }
        if (!strike.Blocked && elementPercent != 0)
        {
            RemoveElementalAilments(target, element);
        }
        if (weaponStrike && actor.Mp > 0 && actor.Supports(SupportAbility.MpAttack))
        {
            int cost = actor.MaxMp / 8;
            actor.Mp = cost == 0 ? 0 : Math.Max(0, actor.Mp - cost);
        }

        int criticalRange = actor.Spirit / 4;
        critical = _guestCast?.Current.ForceCritical == true || program is not (19 or 100 or 102 or 107) && criticalRange > 0 && _random.Word() % criticalRange > _random.Word() % 100;
        int amount = strike.Amount(power, critical);
        bool recovery = amount < 0;

        if (program == 6)
        {
            recovery = IsUndead(target);
        }
        amount = Math.Min(Math.Abs(amount), HitPointLimit(recovery));
        return recovery ? -amount : amount;
    }

    private void Record(Command command, int program, int damage = 0, bool missed = false, bool critical = false)
    {
        _actions.Add(new BattleAction(Frame, command.Kind, command.Slot, command.TargetMask, command.Ability, program, damage, missed, critical));
    }
}
