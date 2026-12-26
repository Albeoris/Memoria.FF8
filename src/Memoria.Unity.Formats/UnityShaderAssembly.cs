using System.Globalization;

namespace Memoria.Unity.Formats;

public sealed record UnityAssemblyInstruction(string Opcode, bool Saturate, bool PartialPrecision, IReadOnlyList<UnityAssemblyOperand> Operands);
public readonly record struct UnityAssemblyOperand(string Register, int Index, string Components, bool Negate, bool Absolute, string? Relative, float? Literal);

/// <summary>Textual shader model 2/3 instructions, including register masks, relative addressing and immediate definitions.</summary>
public sealed record UnityShaderAssembly(string Profile, IReadOnlyList<UnityAssemblyInstruction> Instructions) : UnityShaderCode(Profile)
{
    internal static UnityShaderAssembly Read(UnityShaderProgram program)
    {
        ReadOnlySpan<char> source = program.Body.Span.Trim();
        int end = source.IndexOf('\n');
        if (end < 0)
        {
            throw Invalid();
        }
        string header = source[..end].TrimEnd().ToString();
        bool vertex = program.Stage == "vp";
        if (vertex ? header is not ("vs_2_0" or "vs_3_0") : header is not ("ps_2_0" or "ps_3_0"))
        {
            throw Invalid();
        }

        List<UnityAssemblyInstruction> instructions = [];
        Stack<string> blocks = new();
        foreach (ReadOnlySpan<char> line in source[(end + 1)..].EnumerateLines())
        {
            ReadOnlySpan<char> text = line.Trim();
            if (text.IsEmpty)
            {
                continue;
            }

            int space = text.IndexOfAny(' ', '\t');
            ReadOnlySpan<char> opcode = space < 0 ? text : text[..space];
            bool partial = opcode.EndsWith("_pp", StringComparison.Ordinal);
            if (partial)
            {
                opcode = opcode[..^3];
            }
            bool saturate = opcode.EndsWith("_sat", StringComparison.Ordinal);
            if (saturate)
            {
                opcode = opcode[..^4];
            }
            string operation = opcode.ToString();
            int count = operation switch
            {
                "endloop" or "else" or "endif" => 0,
                "dcl" or "texkill" => 1,
                "abs" or "exp" or "frc" or "if_lt" or "lit" or "log" or "loop" or "mov" or "mova" or "nrm" or "rcp" or "rsq" => 2,
                "add" or "dp3" or "dp4" or "max" or "min" or "mul" or "pow" or "sge" or "slt" or "texld" or "texldb" or "texldl" or "texldp" => 3,
                "cmp" or "dp2add" or "lrp" or "mad" => 4,
                "sincos" => header[3] == '2' ? 4 : 2,
                "def" => 5,
                _ when operation.StartsWith("dcl_", StringComparison.Ordinal) => 1,
                _ => throw new NotSupportedException($"Unsupported Unity shader assembly opcode '{operation}'.")
            };

            switch (operation)
            {
                case "loop":
                case "if_lt":
                    blocks.Push(operation);
                    break;
                case "else":
                    if (!blocks.TryPop(out string? opening) || opening != "if_lt")
                    {
                        throw Invalid();
                    }
                    blocks.Push("else");
                    break;
                case "endif":
                case "endloop":
                    if (!blocks.TryPop(out string? block) || (block == "loop") != (operation == "endloop"))
                    {
                        throw Invalid();
                    }
                    break;
            }

            UnityAssemblyOperand[] operands = new UnityAssemblyOperand[count];
            int i = 0;
            if (space >= 0)
            {
                ReadOnlySpan<char> arguments = text[space..];
                foreach (Range range in arguments.Split(','))
                {
                    if (i == count)
                    {
                        throw Invalid();
                    }
                    ReadOnlySpan<char> operand = arguments[range].Trim();
                    if (operation == "def" && i > 0)
                    {
                        if (!float.TryParse(operand, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) || !float.IsFinite(value))
                        {
                            throw Invalid();
                        }
                        operands[i++] = new("", -1, "", false, false, null, value);
                    }
                    else
                    {
                        operands[i++] = ParseRegister(operand);
                    }
                }
            }
            if (i != count || operation == "def" && operands[0].Register != "c")
            {
                throw Invalid();
            }
            instructions.Add(new UnityAssemblyInstruction(operation, saturate, partial, operands));
        }
        if (blocks.Count != 0 || instructions.Count == 0)
        {
            throw Invalid();
        }
        return new UnityShaderAssembly(header, instructions);
    }

    private static UnityAssemblyOperand ParseRegister(ReadOnlySpan<char> text)
    {
        bool negative = text.StartsWith('-');
        if (negative)
        {
            text = text[1..];
        }
        int start = 0;
        while (start < text.Length && char.IsAsciiLetter(text[start]))
        {
            start++;
        }
        string register = text[..start].ToString();
        int index = -1;
        if (register is not ("aL" or "vPos" or "oPos"))
        {
            int end = start;
            while (end < text.Length && char.IsAsciiDigit(text[end]))
            {
                end++;
            }
            if (register is not ("c" or "a" or "i" or "r" or "v" or "s" or "t" or "o" or "oC" or "oT" or "oD") ||
                !int.TryParse(text[start..end], NumberStyles.None, CultureInfo.InvariantCulture, out index))
            {
                throw Invalid();
            }
            start = end;
        }

        text = text[start..];
        string? relative = null;
        if (text.StartsWith('['))
        {
            int end = text.IndexOf(']');
            if (end < 2)
            {
                throw Invalid();
            }
            relative = text[1..end].ToString();
            if (register != "c" || relative is not ("aL" or "a0.x"))
            {
                throw Invalid();
            }
            text = text[(end + 1)..];
        }
        bool absolute = text.StartsWith("_abs", StringComparison.Ordinal);
        if (absolute)
        {
            text = text[4..];
        }
        if (!text.IsEmpty)
        {
            if (text.Length is < 2 or > 5 || text[0] != '.' || text[1..].ContainsAnyExcept("xyzw"))
            {
                throw Invalid();
            }
            text = text[1..];
        }
        return new UnityAssemblyOperand(register, index, text.ToString(), negative, absolute, relative, null);
    }

    private static InvalidDataException Invalid() => new("Malformed Direct3D 9 shader assembly.");
}
