using System.Numerics;

namespace Memoria.FF9.Events;

/// <summary>Battle list selectors use physical slots 0–3 for the party and 4–7 for enemies.</summary>
public interface IBattleEventHost
{
    int ActiveMask { get; }

    int ReadMember(int slot, int property);

    void WriteMember(int slot, int property, int value);

    int ReadCommand(int property)
    {
        throw new NotSupportedException($"Cannot read battle command property {property}.");
    }

    void WriteCommand(int property, int value)
    {
        throw new NotSupportedException($"Cannot set battle command property {property}.");
    }
}

public enum BattleEvent
{
    Turn,
    Counter,
    Reaction,
    Death
}

public sealed partial class EventMachine
{
    private readonly IBattleEventHost? _battle;

    public int TargetMask => _systemList[0];

    /// <summary>A turn is dispatched at the end of the next scheduler pass. Reactions interrupt immediately.</summary>
    public bool RequestBattleAction(int slot, BattleEvent action, int sourceMask = 0)
    {
        if (_battle == null)
        {
            throw new InvalidOperationException("A battle event host is required.");
        }

        if (slot is < 0 or > 7 || sourceMask is < 0 or > 255)
        {
            throw new ArgumentOutOfRangeException(slot is < 0 or > 7 ? nameof(slot) : nameof(sourceMask));
        }

        EventObject? actor = _objects.Find(candidate => candidate.BattleSlot == slot);
        if (actor == null)
        {
            return false;
        }

        if (action == BattleEvent.Turn)
        {
            if (actor.PendingTurn || actor.Level <= 3 || !actor.HasTag(5))
            {
                return false;
            }

            actor.PendingTurn = true;
            return true;
        }

        (int tag, int level) = action switch
        {
            BattleEvent.Counter => (6, 1),
            BattleEvent.Reaction => (7, 2),
            BattleEvent.Death => (9, 0),
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };
        // The global source selector is written before the scheduler decides
        // whether this interruption can enter the target's script.
        if (action != BattleEvent.Reaction)
        {
            _systemList[0] = (ushort)sourceMask;
        }
        return Call(actor, tag, level, null, false);
    }

    private int ReadList(int index)
    {
        if (_battle == null)
        {
            return _systemList[index];
        }

        return index switch
        {
            2 => _battle.ActiveMask & 15,
            3 => _battle.ActiveMask & 240,
            4 => _battle.ActiveMask & 255,
            6 => _battle.ReadCommand(_systemList[5]),
            _ => _systemList[index]
        };
    }

    private int SelectMember(int mask)
    {
        mask &= 255;
        if (mask == 0)
        {
            return 0;
        }

        int index = (byte)_host.ReadSystem(0) * BitOperations.PopCount((uint)mask) >> 8;
        for (int i = 0; i < index; i++)
        {
            mask &= mask - 1;
        }

        return mask & -mask;
    }

    private int ApplyMembers(int operation, Stack<Operand> stack)
    {
        if (_battle == null)
        {
            throw new NotSupportedException("Battle list operation outside a battle.");
        }

        bool unary = operation is 8 or 9 or 10 or 11 or 15 or 43 or 46 or 67 or 68 or 69 or 75 or 76;
        int argument = 0;
        if (!unary)
        {
            // A second mask/property pair can supply the comparison value.
            // Read its first selected member before filtering the outer mask.
            argument = stack.TryPeek(out Operand right) && right.Format == Operand.Member
                ? ApplyMembers(43, stack)
                : Read(Pop(stack));
        }

        Operand member = Pop(stack);
        if (member.Format != Operand.Member)
        {
            throw new InvalidDataException("A battle list operation requires a member selector.");
        }

        int mask = Read(Pop(stack)) & 255;
        int result = 0;
        int best = operation == 75 ? short.MinValue : short.MaxValue;
        int property = member.Data;
        for (int slot = 0; slot < 8; slot++)
        {
            int bit = 1 << slot;
            if ((mask & bit) == 0)
            {
                continue;
            }

            if (operation == 45)
            {
                result = argument;
                _battle.WriteMember(slot, property, result);
                continue;
            }

            int value = _battle.ReadMember(slot, property);
            switch (operation)
            {
                case 43:
                    return value;
                case 75 or 76:
                    if (operation == 75 ? value > best : value < best)
                    {
                        best = value;
                        result = bit;
                    }

                    break;
                case >= 8 and <= 11:
                {
                    int next = value + ((operation & 1) == 0 ? 1 : -1);
                    _battle.WriteMember(slot, property, next);
                    result = operation <= 9 ? value : next;
                    break;
                }
                case >= 54 and <= 60:
                case >= 64 and <= 66:
                    result = Binary(operation < 64 ? operation - 37 : operation - 28, value, argument);
                    _battle.WriteMember(slot, property, result);
                    break;
                default:
                    if (Matches(operation, value, argument))
                    {
                        result |= bit;
                    }

                    break;
            }
        }

        if (operation is 46 or 67 or 68 or 69)
        {
            Operand target = Pop(stack);
            if (operation != 46)
            {
                result = Binary(operation - 31, Read(target), result);
            }

            Write(target, result);
        }

        return operation is 75 or 76 && result == 0 ? 1 : result;
    }

    private static bool Matches(int operation, int value, int argument)
    {
        return operation switch
        {
            15 => value == 0,
            28 => value < argument,
            29 => value > argument,
            30 => value <= argument,
            31 => value >= argument,
            34 => value == argument,
            35 => value != argument,
            46 or 67 or 68 or 69 => value != 0,
            84 => (value & argument) != 0,
            85 => (value & argument) == 0,
            86 => (value ^ argument) != 0,
            87 => (value | argument) != 0,
            _ => throw new InvalidDataException($"Invalid battle member comparison {operation}.")
        };
    }
}
