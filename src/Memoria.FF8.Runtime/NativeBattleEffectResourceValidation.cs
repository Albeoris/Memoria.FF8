using System.Buffers.Binary;
using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

internal static class NativeBattleEffectResourceValidation
{
    public static void ValidateTim(ImmutableArray<byte> data, uint flags, string context)
    {
        if (Dword(data, 0, context) != 16 || Dword(data, 4, context) != flags)
        {
            throw new InvalidDataException($"{context} texture input has an unexpected TIM header.");
        }
        int cursor = 8;
        for (int block = 0; block < 2; block++)
        {
            int length = checked((int)Dword(data, cursor, context));
            if (length < 12 || length > data.Length - cursor || length != 12 + Word(data, cursor + 8, context) * Word(data, cursor + 10, context) * 2)
            {
                throw new InvalidDataException($"{context} TIM block leaves its input.");
            }
            cursor += length;
        }
        if (cursor != data.Length)
        {
            throw new InvalidDataException($"{context} TIM input has trailing bytes.");
        }
    }

    public static int ValidateGroups(ImmutableArray<byte> data, int cursor, int vertices, string context)
    {
        int[] strides = [12, 12, 20, 24, 20, 24, 28, 36];
        for (int group = 0; group < 8; group++)
        {
            int count = checked((int)Dword(data, cursor, context));
            cursor += 4;
            if (count < 0 || count > (data.Length - cursor) / strides[group])
            {
                throw new InvalidDataException($"{context} geometry group leaves its current source.");
            }
            for (int face = 0; face < count; face++)
            {
                for (int corner = 0; corner < ((group & 1) != 0 ? 4 : 3); corner++)
                {
                    int physical = Word(data, cursor + face * strides[group] + 4 + corner * 2, context) * 4;
                    if ((physical & 7) != 0 || physical > vertices * 8 - 8)
                    {
                        throw new InvalidDataException($"{context} face index leaves its physical vertex rows.");
                    }
                }
            }
            cursor += count * strides[group];
        }
        return cursor;
    }

    public static int ValidateMesh(ImmutableArray<byte> data, string context)
    {
        int vertices = checked((int)Dword(data, 4, context));
        int cursor = checked((int)Dword(data, 0, context));
        if (vertices <= 0 || cursor != checked(8 + vertices * 8) || cursor > data.Length - 32)
        {
            throw new InvalidDataException($"{context} mesh shape rows leave their source.");
        }
        return ValidateGroups(data, cursor, vertices, context);
    }

    public static int ValidateGeometry(ImmutableArray<byte> data, string context)
    {
        int vertices = checked((int)Dword(data, 4, context));
        int shapes = checked((int)Dword(data, 8, context));
        int cursor = checked((int)Dword(data, 0, context));
        if (vertices <= 0 || shapes <= 0 || cursor != checked(12 + vertices * shapes * 8) || cursor > data.Length - 32)
        {
            throw new InvalidDataException($"{context} ACT shape rows leave their source.");
        }
        return ValidateGroups(data, cursor, vertices, context);
    }

    private static uint Dword(ImmutableArray<byte> bytes, int offset, string context) => offset < 0 || offset > bytes.Length - 4 ? throw new InvalidDataException($"{context} DWORD read leaves its source.") : BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset, 4));

    private static ushort Word(ImmutableArray<byte> bytes, int offset, string context) => offset < 0 || offset > bytes.Length - 2 ? throw new InvalidDataException($"{context} WORD read leaves its source.") : BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset, 2));
}
