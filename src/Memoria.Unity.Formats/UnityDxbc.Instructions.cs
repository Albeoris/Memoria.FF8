namespace Memoria.Unity.Formats;

public enum UnityDxbcRegister
{
    Temporary = 0,
    Input = 1,
    Output = 2,
    Immediate32 = 4,
    Sampler = 6,
    Resource = 7,
    ConstantBuffer = 8
}

public readonly record struct UnityDxbcOperand(UnityDxbcRegister Register, int Components, int SelectionMode, int Selection, bool Negate, bool Absolute, int Index, int Element, ReadOnlyMemory<uint> Immediate);
public sealed record UnityDxbcInstruction(int Opcode, int Controls, IReadOnlyList<UnityDxbcOperand> Operands, int? Declaration);

public sealed partial record UnityDxbc
{
    private static IReadOnlyList<UnityDxbcInstruction> ReadInstructions(ReadOnlySpan<byte> code, bool vertex, UnityDxbcSlots slots)
    {
        if (Word(code, 0) != (vertex ? 0x10040 : 0x40) || Word(code, 4) != code.Length / 4)
        {
            throw Invalid();
        }

        int textures = 0;
        int buffers = 0;
        int samplers = 0;
        int conditionals = 0;
        List<UnityDxbcInstruction> result = [];
        for (int position = 8; position < code.Length;)
        {
            int header = Word(code, position);
            int opcode = header & 0x7ff;
            int size = (header >> 24 & 0x7f) * 4;
            if (header < 0 || size == 0 || size > code.Length - position)
            {
                throw Invalid();
            }

            // Declarations can end with a system value, typed return mask or temporary count.
            int payload = opcode is 88 or 103 or 104 ? 4 : 0;
            if (size < 4 + payload)
            {
                throw Invalid();
            }
            ReadOnlySpan<byte> data = code.Slice(position + 4, size - 4 - payload);
            int count = opcode switch
            {
                21 or 62 or 104 => 0,
                13 or 31 or 88 or 89 or 90 or 95 or 98 or 101 or 103 => 1,
                25 or 26 or 54 or 64 or 65 or 68 or 75 => 2,
                0 or 1 or 14 or 15 or 16 or 17 or 29 or 49 or 52 or 56 or 57 => 3,
                50 or 55 or 69 => 4,
                71 => 5,
                _ => throw new NotSupportedException($"Unsupported shader model 4 opcode {opcode}.")
            };
            UnityDxbcOperand[] operands = new UnityDxbcOperand[count];
            for (int i = 0; i < count; i++)
            {
                operands[i] = Operand(ref data);
            }
            if (!data.IsEmpty)
            {
                throw Invalid();
            }
            switch (opcode)
            {
                case 31:
                    conditionals++;
                    break;
                case 21:
                    if (--conditionals < 0)
                    {
                        throw Invalid();
                    }
                    break;
                case 88:
                    textures = Math.Max(textures, NextSlot(operands[0], UnityDxbcRegister.Resource));
                    break;
                case 89:
                    buffers = Math.Max(buffers, NextSlot(operands[0], UnityDxbcRegister.ConstantBuffer));
                    break;
                case 90:
                    samplers = Math.Max(samplers, NextSlot(operands[0], UnityDxbcRegister.Sampler));
                    break;
            }
            position += size;
            result.Add(new UnityDxbcInstruction(opcode, header >> 11 & 0x1fff, operands, payload == 0 ? null : Word(code, position - 4)));
        }
        // The header describes slot ranges. For example, textures 0 and 15 require sixteen slots.
        if (textures != slots.Textures || buffers != slots.ConstantBuffers || samplers != slots.Samplers || slots.UnorderedAccess != 0 ||
            conditionals != 0 || result.Count == 0 || result[^1].Opcode != 62)
        {
            throw Invalid();
        }
        return result;
    }

    private static int NextSlot(UnityDxbcOperand operand, UnityDxbcRegister register)
    {
        if (operand.Register != register || operand.Index is < 0 or >= byte.MaxValue)
        {
            throw Invalid();
        }
        return operand.Index + 1;
    }

    private static UnityDxbcOperand Operand(ref ReadOnlySpan<byte> code)
    {
        int token = Take(ref code);
        int modifier = 0;
        if (token < 0)
        {
            int extension = Take(ref code);
            if ((extension & 63) != 1 || extension is < 0 or > 193)
            {
                throw Invalid();
            }
            modifier = extension >> 6;
        }
        int components = (token & 3) switch
        {
            0 => 0,
            1 => 1,
            2 => 4,
            _ => throw Invalid()
        };
        UnityDxbcRegister register = (UnityDxbcRegister)(token >> 12 & 0xff);
        int dimensions = token >> 20 & 3;
        int required = register switch
        {
            UnityDxbcRegister.Immediate32 => 0,
            UnityDxbcRegister.ConstantBuffer => 2,
            UnityDxbcRegister.Input or UnityDxbcRegister.Output or UnityDxbcRegister.Temporary or UnityDxbcRegister.Resource or UnityDxbcRegister.Sampler => 1,
            _ => throw Invalid()
        };
        if (dimensions != required || (token & 0x7fc00000) != 0)
        {
            throw Invalid();
        }
        int index = dimensions > 0 ? Take(ref code) : -1;
        int element = dimensions > 1 ? Take(ref code) : -1;
        if (dimensions > 0 && index < 0 || dimensions > 1 && element < 0)
        {
            throw Invalid();
        }
        ReadOnlyMemory<uint> immediate = default;
        if (register == UnityDxbcRegister.Immediate32)
        {
            if (components == 0)
            {
                throw Invalid();
            }
            uint[] values = new uint[components];
            for (int i = 0; i < values.Length; i++)
            {
                values[i] = (uint)Take(ref code);
            }
            immediate = values;
        }
        return new UnityDxbcOperand(register, components, token >> 2 & 3, token >> 4 & 255, (modifier & 1) != 0, (modifier & 2) != 0, index, element, immediate);
    }

    private static int Take(ref ReadOnlySpan<byte> code)
    {
        int value = Word(code, 0);
        code = code[4..];
        return value;
    }
}
