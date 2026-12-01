namespace Memoria.FF7.Events;

/// <summary>Decodes the section-relative destination of a native unconditional field branch.</summary>
public readonly record struct FieldRelativeBranch(int Destination, int NextInstruction, bool Backward)
{
    public static bool TryRead(ReadOnlySpan<byte> code, int pc, out FieldRelativeBranch branch)
    {
        return TryRead(code, pc, out branch, out _);
    }

    internal static FieldRelativeBranch Read(ReadOnlySpan<byte> code, int pc)
    {
        if (TryRead(code, pc, out FieldRelativeBranch branch, out int fault))
        {
            return branch;
        }
        throw new InvalidDataException($"FFVII bytecode read outside section at {fault:X4}.");
    }

    private static bool TryRead(ReadOnlySpan<byte> code, int pc, out FieldRelativeBranch branch, out int fault)
    {
        branch = default;
        fault = pc;
        if ((uint)pc >= code.Length || code[pc] is not (>= 0x10 and <= 0x13))
        {
            return false;
        }
        byte opcode = code[pc];
        int width = 1 + (opcode & 1);
        if (code.Length - pc <= width)
        {
            fault = code.Length;
            return false;
        }
        int distance = code[pc + 1] | (width == 2 ? code[pc + 2] << 8 : 0);
        bool backward = opcode >= 0x12;
        branch = new(backward ? pc - distance : pc + 1 + distance, pc + 1 + width, backward);
        return true;
    }
}
