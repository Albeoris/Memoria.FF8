using System.Collections;

namespace Memoria.FF8.Runtime;

/// <summary>Inspects callback control flow without assuming any particular battle state or evaluating conditions.</summary>
public static class NativeBattleAiReachability
{
    public static (int Callback, int Offset)? FindOpcode(byte[] bytes, ReadOnlySpan<Range> callbacks, byte opcode)
    {
        string? failure = null;
        Stack<int> pending = new();
        for (int callback = 0; callback < callbacks.Length; callback++)
        {
            (int start, int length) = callbacks[callback].GetOffsetAndLength(bytes.Length);
            if (length == 0)
            {
                continue;
            }
            int end = start + length;
            BitArray visited = new(length);
            pending.Push(start);
            while (pending.TryPop(out int pc))
            {
                if (pc < start || pc >= end)
                {
                    failure ??= $"AI callback {callback}, byte {pc - start}: branch outside the callback.";
                    continue;
                }
                if (visited[pc - start])
                {
                    continue;
                }
                visited[pc - start] = true;
                // A replacement may change the searched instruction's operand layout.
                // Its opcode alone establishes reachability, even at the last byte.
                if (bytes[pc] == opcode)
                {
                    return (callback, pc - start);
                }
                if (!NativeBattleAiInstruction.TryDecode(bytes, pc, out NativeBattleAiInstruction instruction, out _) || instruction.NextOffset > end)
                {
                    failure ??= $"AI callback {callback}, byte {pc - start}: truncated opcode {bytes[pc]}.";
                    continue;
                }
                if (!instruction.IsKnownOpcode)
                {
                    failure ??= $"AI callback {callback}, byte {pc - start}: unknown opcode {instruction.Opcode}.";
                    continue;
                }
                switch (instruction.Opcode)
                {
                    case 0:
                        break;
                    case 2:
                        pending.Push(instruction.BranchOffset);
                        pending.Push(instruction.NextOffset);
                        break;
                    case 35:
                        pending.Push(instruction.BranchOffset);
                        break;
                    default:
                        pending.Push(instruction.NextOffset);
                        break;
                }
            }
        }
        if (failure is not null)
        {
            throw new InvalidDataException(failure);
        }
        return null;
    }
}
