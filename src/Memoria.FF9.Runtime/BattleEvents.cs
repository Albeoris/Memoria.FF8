using Memoria.FF9.Events;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Battle
{
    bool IEventHost.IsWaiting(EventObject thread) => _messageOwner == thread.Id;

    int IEventHost.ReadSystem(int index)
    {
        return index switch
        {
            0 => _random.Next(256),
            6 or 33 => _progress.Gil,
            24 => Resources.Id,
            25 => _commands.Any(command => command.Kind == BattleActionKind.ScriptSequence) ? 1 : 0,
            26 => _inResult ? 1 : 0,
            27 => Result,
            30 or 34 => Phase,
            31 => PatternIndex,
            // Both the scene and formation have been fully loaded before execution starts.
            40 => 8 | 16,
            _ => throw new NotSupportedException($"Unsupported battle system variable {index}.")
        };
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
            100 => _progress.Inventory.GetValueOrDefault(operands[0]),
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
            46 => (int)(unit.Status >> 24),
            47 => (int)(unit.Status & 0xFFFFFF),
            52 => unit.Targetable ? 1 : 0,
            53 => unit.Hidden ? 1 : 0,
            57 => unit.Monster?.ModelId ?? throw new NotSupportedException("Party battle model identifier required."),
            58 => unit.HiddenMeshes,
            64 => unit.Row,
            65 => slot,
            66 => unit.Member?.SerialId ?? throw new NotSupportedException("Player serial requested for an enemy."),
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
            case 36:
                unit.Hp = Math.Clamp(value, 0, unit.MaxHp);
                unit.UpdateHealth();
                break;
            case 38:
                unit.Mp = Math.Clamp(value, 0, unit.MaxMp);
                break;
            case 40:
                unit.Atb = Math.Clamp(value, 0, unit.MaxAtb);
                break;
            case 52:
                unit.Targetable = value != 0;
                break;
            case 53:
                unit.Hidden = value != 0;
                break;
            case 54:
                unit.ShadowVisible = value != 0;
                break;
            case 59:
                unit.HiddenMeshes |= (ushort)value;
                break;
            case 60:
                unit.HiddenMeshes &= ~(ushort)value;
                break;
            default:
                throw new NotSupportedException($"Unsupported battle member write {property}.");
        }
    }

    EventResult IEventHost.Execute(EventObject actor, int opcode, EventArguments args)
    {
        switch (opcode)
        {
            case 0x1F:
            case 0x20:
            {
                args.Byte();
                args.Byte();
                int id = args.UInt16();
                Message = Resources.Messages.TryGetValue(id, out string? text) ? text : throw new InvalidDataException($"Missing battle message {id}.");
                if (opcode == 0x1F)
                {
                    _messageOwner = actor.Id;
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

                BattleActionKind kind = opcode == 0x38 ? BattleActionKind.EnemyCommand : BattleActionKind.ScriptSequence;
                _commands.Enqueue(new Command(kind, actor.BattleSlot, _machine.TargetMask, ability));
                break;
            }
            case 0x4A:
                return Control(args.Byte(), args.Int16());
            case 0xE1:
                if (!_inResult)
                {
                    throw new InvalidDataException("Unexpected termination outside the battle result event.");
                }

                Finished = true;
                return EventResult.Stop;
            case 0xEB:
                Message = null;
                _messageOwner = null;
                break;
            case 0xEC:
                Fade = new ScreenFade(args.Byte(), args.Byte(), args.Byte(), args.Byte(), args.Byte(), args.Byte());
                break;
            default:
                throw new NotSupportedException($"Unsupported battle command 0x{opcode:X2}.");
        }

        return EventResult.Continue;
    }

    private EventResult Control(int code, int value)
    {
        switch (code)
        {
            case 32:
                _commands.Clear();
                ReadySlot = null;
                Phase = ScriptPhase;
                break;
            case 33:
                if (Phase == ScriptPhase)
                {
                    _pendingResult = value;
                    return EventResult.Stop;
                }

                break;
            case 35:
                if (Phase == ScriptPhase)
                {
                    Phase = ActivePhase;
                }

                break;
            case 37:
                NextMap = value;
                break;
            case 38:
                _progress.Gil = Math.Clamp(_progress.Gil + value, 0, 9999999);
                break;
            default:
                throw new NotSupportedException($"Unsupported battle control {code}.");
        }

        return EventResult.Continue;
    }
}
