using Memoria.FF9.Events;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Battle
{
    bool IEventHost.IsWaiting(EventObject thread) => _messageOwner?.Actor == thread.Id && _messageOwner.Level == thread.Level;

    private int _messagePriority;
    public bool BattleTitle { get; private set; }

    private void ShowBattleMessage(int id, int priority = 3, bool title = false)
    {
        string text = Resources.Messages.TryGetValue(id, out string? value) ? value : throw new InvalidDataException($"Missing battle message {id}.");
        SetBattleText(text, priority, title);
        if (!title && BattleMessage == text && _currentCommand is { Kind: BattleActionKind.EnemyCommand } command && Resources.Scene.Attacks[command.Ability].Program == 64)
        {
            ReadGemRequest(text);
        }
    }

    private void ShowCommandTitle(Command command)
    {
        if (command.ReturnMagic)
        {
            ShowBattleMessage(Resources.Scene.Monsters.Count + command.Ability, 1, true);
            return;
        }

        string? title = command.Kind is BattleActionKind.Item or BattleActionKind.Throw
            ? _progress.ItemName(Resources.Assets, command.Ability)
            : Resources.Assets.BattleCommandTitle(command.Ability);
        SetBattleText(title, 1, true);
    }

    private void SetBattleText(string? text, int priority, bool title = false)
    {
        if (string.IsNullOrEmpty(text) || priority < _messagePriority)
        {
            return;
        }

        _messagePriority = priority;
        BattleTitle = title;
        BattleMessage = text;
        _messageDuration = Resources.Assets.BattleMessageTicks * Ff9Session.FieldTicksPerSecond / 15;
    }

    private ushort _reactionCommand;

    // The enemy event interpreter reads the last contact, even after the
    // animation completes or another character starts a command.
    private void NotifyEnemy(BattleUnit actor, BattleUnit target, Command command)
    {
        if (target.IsPlayer)
        {
            return;
        }
        int slot = target.MasterSlot;

        _reactionCommand = PackCommand(command);
        if (actor.IsPlayer && !target.Has(BattleCondition.Petrify | BattleCondition.Venom | BattleCondition.Stop | BattleCondition.Freeze))
        {
            if (target.Hp == 0 && (target.Monster!.Flags & 1) != 0)
            {
                _machine.RequestBattleAction(slot, BattleEvent.Death, actor.Mask);
            }
            else if (target.Hp != 0 && (_reactionCommand >> 8) < 48)
            {
                _machine.RequestBattleAction(slot, BattleEvent.Counter, actor.Mask);
            }
        }
        _machine.RequestBattleAction(slot, BattleEvent.Reaction);
    }

    private static ushort PackCommand(Command command)
    {
        int id = command.Reaction ? command.CommandId : command.Kind switch
        {
            BattleActionKind.Attack => 1,
            BattleActionKind.Defend => 4,
            BattleActionKind.Item => 14,
            BattleActionKind.EnemyCommand => 47,
            BattleActionKind.Counter => 53,
            BattleActionKind.Death => 54,
            BattleActionKind.Trance => 59,
            _ => command.CommandId
        };
        return (ushort)(id << 8 | command.Ability & 255);
    }

    int IEventHost.ReadSystem(int index)
    {
        return index switch
        {
            0 => _random.Byte(),
            6 or 33 => _progress.Gil,
            8 => _signal,
            9 => _choice,
            17 => _progress.TimerSeconds,
            20 => (int)Math.Min(8388607, _progress.Ticks / Ff9Session.FieldTicksPerSecond),
            21 => _progress.TimerVisible ? 1 : 0,
            24 => Resources.Id,
            25 => SequencePlaying ? 1 : 0,
            26 => _inResult ? 1 : 0,
            27 => Result,
            28 => _reactionCommand >> 8,
            29 => _reactionCommand & 255,
            32 => (int)StartType,
            36 or 37 or 38 or 39 => ReadAction(index),
            41 => Rewards.Experience,
            42 => LastPhoenixActive ? 1 : 0,
            44 => Rewards.AbilityPoints,
            30 or 34 => Phase,
            31 => PatternIndex,
            40 => _initialized ? 1 | 8 | 16 : 1,
            _ => throw new NotSupportedException($"Unsupported battle system variable {index}.")
        };
    }

    private int ReadAction(int index)
    {
        if (_currentCommand is not Command current)
        {
            return -1;
        }

        return index switch
        {
            36 => 1 << current.Slot,
            37 => current.TargetMask,
            38 => Unit(current.Slot).Weapon?.Element ?? -1,
            39 when Unit(current.Slot).Supports(SupportAbility.MagicElementNull) => 0,
            39 when current.Kind == BattleActionKind.Item => BattleItem(current.Ability)?.Element ?? -1,
            39 when !current.UsesAbility => 0,
            39 => ResolveAbility(current).Element,
            _ => throw new ArgumentOutOfRangeException(nameof(index))
        };
    }

    private int FindAbilityCommand(BattleUnit actor, int ability)
    {
        PartyMember member = actor.Member!;
        int[] commands = actor.Has(BattleCondition.Trance) ? _catalog.TranceMenus[member.MenuType] : member.Commands;
        return commands.First(id => _catalog.Commands[id].Abilities.Contains(ability));
    }

    int IEventHost.ReadObject(int id, int property)
    {
        int slot = _machine.Find(id)?.BattleSlot ?? -1;
        return ((IBattleEventHost)this).ReadMember(slot, property);
    }

    int IEventHost.Evaluate(EventObject actor, int operation, int[] operands)
    {
        return operation switch
        {
            100 => _progress.ItemCount(operands[0]),
            107 => _progress.Party.Contains(operands[0]) ? 1 : 0,
            _ => throw new NotSupportedException($"Unsupported battle expression {operation}.")
        };
    }

    int IBattleEventHost.ReadMember(int slot, int property)
    {
        BattleUnit unit = Unit(slot);
        return property switch
        {
            35 => unit.MaxHp,
            36 => unit.Hp,
            37 => unit.MaxMp,
            38 => unit.Mp,
            39 => unit.MaxAtb,
            40 => unit.Atb,
            41 => unit.Level,
            42 => (int)(unit.ImmuneStatuses >> 24),
            43 => (int)(unit.ImmuneStatuses & 0xFFFFFF),
            44 => (int)(unit.PermanentStatuses >> 24),
            45 => (int)(unit.PermanentStatuses & 0xFFFFFF),
            46 => (int)(unit.Status >> 24),
            47 => (int)(unit.Status & 0xFFFFFF),
            48 => unit.Elements.Immune,
            49 => unit.Elements.Absorb,
            50 => unit.Elements.Half,
            51 => unit.Elements.Weak,
            52 => unit.Targetable ? 1 : 0,
            53 => unit.Hidden ? 1 : 0,
            57 => unit.Monster?.ModelId ?? Resources.Assets.Catalog.BattleModels.PlayerModel(unit.Member!.SerialId),
            58 => unit.HiddenMeshes,
            64 => unit.Row,
            65 => unit.Position,
            66 => unit.Member?.SerialId ?? throw new NotSupportedException("Player serial requested for an enemy."),
            67 => unit.Member?.Category ?? throw new NotSupportedException("Player category requested for an enemy."),
            68 => unit.Monster?.Category ?? throw new NotSupportedException("Enemy class requested for a player."),
            69 => unit.StandAnimation,
            70 => unit.Member?.Slot ?? slot - 4,
            72 => unit.Strength,
            73 => unit.Magic,
            74 => unit.Defense,
            75 => unit.Evasion,
            76 => unit.MagicDefense,
            77 => unit.MagicEvasion,
            _ => throw new NotSupportedException($"Unsupported battle member read {property}.")
        };
    }

    void IBattleEventHost.WriteMember(int slot, int property, int value)
    {
        BattleUnit unit = Unit(slot);
        switch (property)
        {
            case 32:
                unit.Active = true;
                break;
            case 33:
                unit.Active = false;
                goto case 34;
            case 34:
                for (int i = _commands.Count; i > 0; i--)
                {
                    Command command = _commands.Dequeue();
                    if (command.Slot != slot || command.Kind is BattleActionKind.ScriptSequence or BattleActionKind.Death)
                    {
                        _commands.Enqueue(command);
                    }
                }

                unit.Queued = false;
                break;
            case 35:
                unit.MaxHp = (ushort)value;
                break;
            case 36:
                unit.Hp = Math.Clamp(value, 0, unit.MaxHp);
                unit.UpdateHealth();
                break;
            case 37:
                unit.MaxMp = (short)value;
                break;
            case 38:
                unit.Mp = Math.Clamp(value, 0, unit.MaxMp);
                break;
            case 40:
                unit.Atb = Math.Clamp(value, 0, unit.MaxAtb);
                break;
            case 48:
                unit.Elements = unit.Elements with { Immune = (byte)value };
                break;
            case 49:
                unit.Elements = unit.Elements with { Absorb = (byte)value };
                break;
            case 50:
                unit.Elements = unit.Elements with { Half = (byte)value };
                break;
            case 51:
                unit.Elements = unit.Elements with { Weak = (byte)value };
                break;
            case 52:
                unit.Targetable = value != 0;
                break;
            case 53:
                unit.Hidden = value != 0;
                unit.SequenceFade = null;
                break;
            case 54:
                unit.ShadowVisible = value != 0;
                break;
            case 55:
                unit.Scale = value;
                break;
            case 56:
                unit.Scale = 4096;
                break;
            case 59:
                unit.HiddenMeshes |= (ushort)value;
                break;
            case 60:
                unit.HiddenMeshes &= ~(ushort)value;
                break;
            case 61:
            case 63:
                unit.TextureAnimations[value] = new TexturePlayback(unit.TextureFrame, property == 61);
                break;
            case 62:
                unit.TextureAnimations.Remove(value);
                break;
            case 69:
                unit.StandAnimation = value;
                break;
            case 71:
                RegisterBonus(unit);
                break;
            case 72:
                unit.Strength = (byte)value;
                break;
            case 73:
                unit.Magic = (byte)value;
                break;
            case 74:
                unit.Defense = (byte)value;
                break;
            case 75:
                unit.Evasion = (byte)value;
                break;
            case 76:
                unit.MagicDefense = (byte)value;
                break;
            case 77:
                unit.MagicEvasion = (byte)value;
                break;
            case 78:
                _awaitingSummon = false;
                unit.Atb = unit.MaxAtb;
                unit.Queued = true;
                unit.Status &= ~(uint)BattleCondition.Defend;
                _commands.Enqueue(new Command(BattleActionKind.Spell, slot, (ushort)value, 187, 20));
                if (ReadySlot == slot)
                {
                    ReadySlot = null;
                    ResetSelection();
                }
                break;
            default:
                throw new NotSupportedException($"Unsupported battle member write {property}.");
        }
    }

    EventResult IEventHost.Execute(EventObject actor, int opcode, EventArguments args)
    {
        switch (opcode)
        {
            case 0x1B:
                _progress.BattleFlags = args.Byte() == 0 ? _progress.BattleFlags & ~8 : _progress.BattleFlags | 8;
                break;
            case 0x1F:
            case 0x20:
            {
                int window = args.Byte();
                int flags = args.Byte();
                OpenDialog(args.UInt16(), actor.Id, flags);
                if (opcode == 0x1F)
                {
                    _messageOwner = new DialogWait(actor.Id, actor.Level, window);
                    return EventResult.Yield;
                }

                break;
            }
            case 0x38:
            case 0xE5:
            {
                int ability = args.Byte();
                if ((uint)ability >= Resources.Scene.Attacks.Count || actor.BattleSlot < 0)
                {
                    throw new InvalidDataException($"Invalid battle action {ability} by event {actor.Id}.");
                }

                BattleActionKind kind = opcode == 0xE5 ? BattleActionKind.ScriptSequence : actor.Level switch
                {
                    0 => BattleActionKind.Death,
                    1 => BattleActionKind.Counter,
                    3 => BattleActionKind.EnemyCommand,
                    _ => throw new InvalidDataException($"Invalid battle command priority {actor.Level}.")
                };
                _commands.Enqueue(new Command(kind, actor.BattleSlot, _machine.TargetMask, ability));
                break;
            }
            case 0x4A:
                return Control(args.Byte(), args.Int16());
            case 0x4C:
            {
                BattleUnit target = Unit(ActorSlot(args.Byte()));
                target.AttachedTo = ActorSlot(args.Byte());
                target.AttachmentBone = args.Byte();
                break;
            }
            case 0x4D:
                Unit(ActorSlot(args.Byte())).AttachedTo = null;
                break;
            case 0x66:
                MessageValues[args.Byte()] = args.Int16();
                break;
            case 0xD0:
                ShowBattleMessage(args.UInt16());
                break;
            case 0xE1:
                if (!_inResult)
                {
                    throw new InvalidDataException("Unexpected termination outside the battle result event.");
                }

                Finished = true;
                return EventResult.Stop;
            case 0xEB:
                CloseDialog();
                break;
            case 0xEC:
                Fade = new ScreenFade(args.Byte(), args.Byte(), args.Byte(), args.Byte(), args.Byte(), args.Byte()).Begin(Frame, Fade);
                break;
            default:
                throw new NotSupportedException($"Unsupported battle command 0x{opcode:X2}.");
        }

        return EventResult.Continue;
    }

    private static int ActorSlot(int id)
    {
        return id switch
        {
            >= 0 and < 8 => id,
            >= 128 and < 132 => id - 124,
            >= 251 and < 255 => id - 251,
            _ => throw new InvalidDataException($"Unsupported battle actor ID {id}.")
        };
    }

    private EventResult Control(int code, int value)
    {
        switch (code)
        {
            case 32:
                CancelCommands();
                Phase = ScriptPhase;
                break;
            case 33:
                if (Phase == ScriptPhase)
                {
                    _pendingResult = value;
                    return EventResult.Stop;
                }

                break;
            case 34:
                if (Phase == ScriptPhase)
                {
                    Phase = DefeatPhase;
                    return EventResult.Stop;
                }

                break;
            case 35:
                if (Phase == ScriptPhase)
                {
                    Phase = ActivePhase;
                    _awaitingSummon = _machine.Globals[193] != 0;
                }

                break;
            case 36:
                if (Phase == ScriptPhase)
                {
                    Camera = value;
                    SetActionCamera(value);
                }

                break;
            case 37:
                NextMap = value;
                break;
            case 38:
                _progress.ChangeGil(value);
                break;
            case 39:
                _progress.DragonCount = Math.Min(9999, _progress.DragonCount + 1);
                break;
            case 40:
                FadeMusic();
                break;
            default:
                throw new NotSupportedException($"Unsupported battle control {code}.");
        }

        return EventResult.Continue;
    }
}
