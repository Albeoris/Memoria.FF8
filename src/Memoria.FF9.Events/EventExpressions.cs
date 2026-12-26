using System.Numerics;

namespace Memoria.FF9.Events;

public sealed partial class EventMachine
{
    // Resolve references when the consuming operator runs. An earlier operator
    // in the same expression may have just changed the referenced variable.
    private readonly record struct Operand(int Data, byte[]? Memory = null, int Format = -1)
    {
        internal const int Object = 8;
        internal const int SystemList = 9;
        internal const int Member = 10;

        internal static Operand Number(int value) => new(value << 6 >> 6);
    }

    internal int Evaluate(EventObject thread, bool suppressStore = false)
    {
        Stack<Operand> stack = new();
        while (true)
        {
            int operation = thread.Next();
            switch (operation)
            {
                case >= 128:
                {
                    byte[] memory = (operation & 3) switch
                    {
                        0 => Globals,
                        1 => MapVariables,
                        2 => thread.Locals,
                        _ => throw new NotSupportedException($"Unsupported variable descriptor 0x{operation:X2}.")
                    };
                    int address = (operation & 32) == 0 ? thread.Next() : thread.Word();
                    int format = (operation >> 2) & 7;
                    stack.Push(new Operand(address, memory, format));
                    break;
                }
                case 127:
                    return Read(Pop(stack));
                case 126:
                    stack.Push(Operand.Number(thread.Word() | (thread.Word() << 16)));
                    break;
                case 125:
                    stack.Push(Operand.Number((short)thread.Word()));
                    break;
                case 122:
                    stack.Push(Operand.Number(_host.ReadSystem(thread.Next())));
                    break;
                case 121:
                    stack.Push(new Operand(thread.Next() & 7, null, Operand.SystemList));
                    break;
                case 120:
                {
                    int id = Resolve(thread, thread.Next());
                    stack.Push(new Operand((id << 8) | thread.Next(), null, Operand.Object));
                    break;
                }
                case 95:
                    stack.Push(Operand.Number(Find(Resolve(thread, thread.Next()))?.Id ?? 0));
                    break;
                case >= 4 and <= 7:
                {
                    Operand target = Pop(stack);
                    int before = Read(target);
                    int after = before + ((operation & 1) == 0 ? 1 : -1);
                    Write(target, after);
                    stack.Push(Operand.Number(operation < 6 ? before : after));
                    break;
                }
                case 44:
                case >= 47 and <= 53:
                case >= 61 and <= 63:
                {
                    int value = Read(Pop(stack));
                    Operand destination = Pop(stack);
                    if (operation != 44)
                    {
                        int arithmetic = operation < 61 ? operation - 30 : operation - 25;
                        value = Binary(arithmetic, Read(destination), value);
                    }

                    if (!suppressStore)
                    {
                        Write(destination, value);
                    }
                    stack.Push(Operand.Number(suppressStore ? 0 : value));
                    break;
                }
                case 12 or 13 or 14 or 16 or 42 or 80 or 81 or 98 or 99:
                    stack.Push(Operand.Number(Unary(operation, Read(Pop(stack)))));
                    break;
                case >= 17 and <= 27:
                case 32 or 33:
                case >= 36 and <= 40:
                {
                    int right = Read(Pop(stack));
                    Operand left = Pop(stack);
                    if (operation == 39 && right == 0 || operation == 40 && right != 0)
                    {
                        stack.Push(Operand.Number(operation == 39 ? 0 : 1));
                    }
                    else
                    {
                        stack.Push(Operand.Number(Binary(operation, Read(left), right)));
                    }

                    break;
                }
                case 96 or 97 or 112 or 113:
                    stack.Push(Operand.Number(_host.Evaluate(ActorFor(thread), operation, [Resolve(thread, Read(Pop(stack)))])));
                    break;
                case 41:
                    stack.Push(new Operand(thread.Next(), null, Operand.Member));
                    break;
                case >= 8 and <= 11:
                case 15 or 34 or 35 or 43 or 45 or 46 or 75 or 76:
                case >= 28 and <= 31:
                case >= 54 and <= 60:
                case >= 64 and <= 69:
                case >= 84 and <= 87:
                    stack.Push(Operand.Number(ApplyMembers(operation, stack)));
                    break;
                case 77:
                    stack.Push(Operand.Number(SelectMember(Read(Pop(stack)))));
                    break;
                case 79 or 82 or 83 or 88 or 89 or 90 or 91 or 92 or 100 or 101 or 106 or 107 or 109 or 110 or 111:
                    stack.Push(Operand.Number(_host.Evaluate(ActorFor(thread), operation, [Read(Pop(stack))])));
                    break;
                case 93 or 94 or 102 or 108:
                {
                    int right = Read(Pop(stack));
                    int left = Read(Pop(stack));
                    stack.Push(Operand.Number(_host.Evaluate(ActorFor(thread), operation, [left, right])));
                    break;
                }
                default:
                    throw new NotSupportedException($"Unsupported expression operation 0x{operation:X2} at offset {thread.ProgramCounter - 1}.");
            }
        }
    }

    private static Operand Pop(Stack<Operand> stack)
    {
        return stack.TryPop(out Operand value) ? value : throw new InvalidDataException("Event expression stack underflow.");
    }

    private static int Unary(int operation, int value)
    {
        return operation switch
        {
            12 => value,
            13 => -value,
            14 => value <= 0 ? 1 : 0,
            16 => ~value,
            42 => BitOperations.PopCount((ushort)value),
            80 or 98 => (int)Math.Round(4096 * Math.Sin(Math.Tau * value / (operation == 80 ? 4096 : 256))),
            81 or 99 => (int)Math.Round(4096 * Math.Cos(Math.Tau * value / (operation == 81 ? 4096 : 256))),
            _ => throw new InvalidDataException($"Invalid unary operator {operation}.")
        };
    }

    private static int Binary(int operation, int left, int right)
    {
        return operation switch
        {
            17 => left * right,
            18 => right == 0 ? left : left / right,
            19 => right == 0 ? left : left % right,
            20 => left + right,
            21 => left - right,
            22 => left << right,
            23 => left >> right,
            24 => left < right ? 1 : 0,
            25 => left > right ? 1 : 0,
            26 => left <= right ? 1 : 0,
            27 => left >= right ? 1 : 0,
            32 => left == right ? 1 : 0,
            33 => left != right ? 1 : 0,
            36 => left & right,
            37 => left ^ right,
            38 => left | right,
            39 => left != 0 && right != 0 ? 1 : 0,
            40 => left != 0 || right != 0 ? 1 : 0,
            _ => throw new InvalidDataException($"Invalid binary operator {operation}.")
        };
    }

    private int Read(Operand operand)
    {
        if (operand.Format == -1)
        {
            return operand.Data;
        }

        if (operand.Format == Operand.Object)
        {
            int id = operand.Data >> 8;
            int property = operand.Data & 255;
            return property switch
            {
                5 => id,
                6 => Find(id)?.Level ?? 0,
                _ => _host.ReadObject(id, property)
            };
        }

        if (operand.Format == Operand.SystemList)
        {
            return ReadList(operand.Data);
        }

        Span<byte> bytes = VariableBytes(operand);
        return operand.Format switch
        {
            0 or 1 => (bytes[0] >> (operand.Data & 7)) & 1,
            2 or 3 => bytes[0] | (bytes[1] << 8) | ((sbyte)bytes[2] << 16),
            4 => (sbyte)bytes[0],
            5 => bytes[0],
            6 => bytes[0] | ((sbyte)bytes[1] << 8),
            7 => bytes[0] | (bytes[1] << 8),
            _ => throw new InvalidDataException("Invalid event variable type.")
        };
    }

    private void Write(Operand target, int value)
    {
        if (target.Format == -1)
        {
            // System reads and computed numbers are values, not variable references.
            // Assignment still evaluates its right-hand side and returns the result.
            return;
        }

        if (target.Format == Operand.Object)
        {
            _host.WriteObject(target.Data >> 8, target.Data & 255, value);
            return;
        }

        if (target.Format == Operand.SystemList)
        {
            _systemList[target.Data] = (ushort)value;
            if (target.Data == 6)
            {
                _battle?.WriteCommand(_systemList[5], value);
            }

            return;
        }

        Span<byte> bytes = VariableBytes(target);
        if (target.Format < 2)
        {
            int mask = 1 << (target.Data & 7);
            bytes[0] = (byte)(value == 0 ? bytes[0] & ~mask : bytes[0] | mask);
            return;
        }

        for (int i = 0; i < bytes.Length; i++)
        {
            bytes[i] = (byte)(value >> (8 * i));
        }
    }

    private static Span<byte> VariableBytes(Operand operand)
    {
        byte[] memory = operand.Memory ?? throw new InvalidDataException("Expected a writable event variable.");
        int address = operand.Format < 2 ? operand.Data >> 3 : operand.Data;
        int length = operand.Format switch
        {
            2 or 3 => 3,
            6 or 7 => 2,
            _ => 1
        };
        if (address + length > memory.Length)
        {
            throw new InvalidDataException($"Event variable at {address} needs {length} bytes in a {memory.Length}-byte block.");
        }

        return memory.AsSpan(address, length);
    }
}
