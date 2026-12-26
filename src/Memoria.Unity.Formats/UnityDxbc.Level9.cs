using System.Buffers.Binary;

namespace Memoria.Unity.Formats;

public readonly record struct UnityLevel9Sampler(byte Resource, byte Sampler, byte Register);
public readonly record struct UnityLevel9Constants(ushort Buffer, ushort First, ushort Count, ushort Register, uint Flags);
public readonly record struct UnityLevel9Operand(int RegisterType, int Index, bool IsDestination, int Selection, int Modifier, int Shift);
public sealed record UnityLevel9Instruction(int Opcode, int Controls, IReadOnlyList<UnityLevel9Operand> Operands, uint? Declaration, ReadOnlyMemory<float> Constants);
public sealed record UnityLevel9Shader(IReadOnlyList<UnityLevel9Sampler> Samplers, IReadOnlyList<UnityLevel9Constants> Constants, IReadOnlyList<uint> RuntimeConstants, IReadOnlyList<UnityLevel9Instruction> Instructions);

public sealed partial record UnityDxbc
{
    private static UnityLevel9Shader ReadLevel9(ReadOnlySpan<byte> table, bool vertex)
    {
        int version = unchecked((int)(vertex ? 0xfffe0200u : 0xffff0200u));
        int start = Word(table, 12);
        if (start < 36 || start > table.Length - 8 || Word(table, 0) != table.Length || Word(table, 4) != version || Word(table, 8) != table.Length - start || Word(table, start) != version)
        {
            throw Invalid();
        }

        int position = 36;
        ReadOnlySpan<byte> map = Mappings(table, 3, 4, ref position);
        List<UnityLevel9Sampler> samplers = [];
        for (int i = 0; i < map.Length; i += 4)
        {
            if (map[i + 3] != 0)
            {
                throw Invalid();
            }
            samplers.Add(new(map[i], map[i + 1], map[i + 2]));
        }

        map = Mappings(table, 0, 12, ref position);
        List<UnityLevel9Constants> constants = [];
        for (int i = 0; i < map.Length; i += 12)
        {
            ushort buffer = BinaryPrimitives.ReadUInt16LittleEndian(map[i..]);
            ushort first = BinaryPrimitives.ReadUInt16LittleEndian(map[(i + 2)..]);
            ushort count = BinaryPrimitives.ReadUInt16LittleEndian(map[(i + 4)..]);
            ushort register = BinaryPrimitives.ReadUInt16LittleEndian(map[(i + 6)..]);
            constants.Add(new(buffer, first, count, register, (uint)Word(map, i + 8)));
        }

        if (!Mappings(table, 1, 4, ref position).IsEmpty || !Mappings(table, 2, 4, ref position).IsEmpty)
        {
            throw Invalid();
        }
        map = Mappings(table, 4, 4, ref position);
        List<uint> runtime = [];
        for (int i = 0; i < map.Length; i += 4)
        {
            runtime.Add((uint)Word(map, i));
        }
        if (position != start)
        {
            throw Invalid();
        }
        return new UnityLevel9Shader(samplers, constants, runtime, ReadLevel9Instructions(table[(start + 4)..]));
    }

    private static ReadOnlySpan<byte> Mappings(ReadOnlySpan<byte> data, int index, int stride, scoped ref int position)
    {
        uint descriptor = (uint)Word(data, 16 + 4 * index);
        int size = (int)(descriptor & 0xffff) * stride;
        if ((descriptor >> 16) != position || size > data.Length - position)
        {
            throw Invalid();
        }
        position += size;
        return data.Slice(position - size, size);
    }

    private static IReadOnlyList<UnityLevel9Instruction> ReadLevel9Instructions(ReadOnlySpan<byte> code)
    {
        List<UnityLevel9Instruction> result = [];
        int position = 0;
        while (position < code.Length)
        {
            int header = Word(code, position);
            position += 4;
            if (header == 0xffff && position == code.Length && result.Count > 0)
            {
                return result;
            }
            int opcode = header & 0xffff;
            int count = opcode switch
            {
                31 or 65 or 81 => 1,
                1 or 6 or 7 or 14 or 19 or 35 or 36 => 2,
                2 or 5 or 8 or 9 or 10 or 11 or 12 or 66 => 3,
                4 or 18 or 88 => 4,
                _ => throw Invalid()
            };
            int length = count + (opcode == 31 ? 1 : opcode == 81 ? 4 : 0);
            if ((header >> 24) != length || length > (code.Length - position) / 4)
            {
                throw Invalid();
            }

            uint? declaration = null;
            if (opcode == 31)
            {
                declaration = (uint)Word(code, position);
                position += 4;
            }

            UnityLevel9Operand[] operands = new UnityLevel9Operand[count];
            for (int i = 0; i < count; i++)
            {
                int word = Word(code, position);
                position += 4;
                if (word >= 0 || (word & (1 << 13)) != 0)
                {
                    throw Invalid();
                }
                int type = (word >> 28 & 7) | (word >> 8 & 24);
                int shift = word >> 24 & 15;
                operands[i] = i == 0
                    ? new(type, word & 2047, true, word >> 16 & 15, word >> 20 & 15, shift)
                    : new(type, word & 2047, false, word >> 16 & 255, shift, 0);
            }
            float[] values = [];
            if (opcode == 81)
            {
                values = new float[4];
                for (int i = 0; i < 4; i++)
                {
                    values[i] = BitConverter.Int32BitsToSingle(Word(code, position));
                    position += 4;
                }
            }

            result.Add(new(opcode, header >> 16 & 255, operands, declaration, values));
        }
        throw Invalid();
    }
}
