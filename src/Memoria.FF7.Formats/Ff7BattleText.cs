using System.Buffers.Binary;
using System.Text;

namespace Memoria.FF7.Formats;

/// <summary>Expanded kernel strings and inline scene messages use the same battle substitution tokens.</summary>
public static class Ff7BattleText
{
    private static readonly string[] Parameters = ["character", "item", "number", "actor", "target", "occurrence", "element", "parameter"];

    public static string Parameter(byte code, ushort operand = ushort.MaxValue)
    {
        string name = Parameters[code - 0xEA];
        return operand == ushort.MaxValue ? $"{{{name}}}" : $"{{{name}:{operand}}}";
    }

    public static void ValidateParameters(string source, string target)
    {
        if (!Markers(source).SequenceEqual(Markers(target), StringComparer.Ordinal))
        {
            throw new InvalidDataException("A translated FFVII battle string must retain its substitution and color markers in order.");
        }

        static IEnumerable<string> Markers(string text)
        {
            int position = 0;
            while (position < text.Length)
            {
                int start = text.IndexOfAny(['{', '}'], position);
                if (start < 0)
                {
                    yield break;
                }
                int end = text.IndexOf('}', start + 1);
                if (text[start] != '{' || end < 0 || text.AsSpan(start + 1, end - start - 1).Contains('{'))
                {
                    throw new InvalidDataException("A FFVII battle text marker is malformed.");
                }
                yield return text[start..(end + 1)];
                position = end + 1;
            }
        }
    }

    public static string Decode(ReadOnlySpan<byte> source, bool japanese = false, Func<byte, string>? glyph = null, bool fixedWidth = false)
    {
        StringBuilder text = new();
        for (int position = 0; position < source.Length; position++)
        {
            byte code = source[position];
            if (code == 0xFF)
            {
                return text.ToString();
            }
            if (!japanese && glyph is not null && code < 0xE0)
            {
                text.Append(glyph(code));
            }
            else if (KernelTextArchive.TryReadGlyph(source, ref position, japanese, out string value))
            {
                text.Append(value);
            }
            else if (code == 0xF8 && position + 1 < source.Length)
            {
                text.Append($"{{color:{source[++position]:X2}}}");
            }
            else if (code is >= 0xEA and <= 0xF1 && position + 2 < source.Length)
            {
                text.Append(Parameter(code, BinaryPrimitives.ReadUInt16BigEndian(source[(position + 1)..])));
                position += 2;
            }
            else
            {
                throw new InvalidDataException($"Unsupported or truncated FFVII battle text token {code:X2}.");
            }
        }
        if (fixedWidth)
        {
            return text.ToString();
        }
        throw new InvalidDataException("A FFVII battle string lacks its terminator.");
    }

    public static string Plain(string text)
    {
        int position = 0;
        while ((position = text.IndexOf("{color:", position, StringComparison.Ordinal)) >= 0)
        {
            if (position + 10 > text.Length || !char.IsAsciiHexDigit(text[position + 7]) || !char.IsAsciiHexDigit(text[position + 8]) || text[position + 9] != '}')
            {
                throw new InvalidDataException("A FFVII battle color requires a two-digit hexadecimal parameter.");
            }
            text = text.Remove(position, 10);
        }
        return text;
    }

    /// <summary>Locate complete 93h messages by walking instructions, skipping immediates and debug strings.</summary>
    public static IReadOnlyList<Range> MessageRanges(ReadOnlySpan<byte> script, bool japanese = false)
    {
        List<Range> ranges = [];
        // A callback can have multiple returns. Follow each branch independently so padding and
        // unreachable operands do not become messages, even after an unsupported instruction.
        Stack<int> pending = new();
        pending.Push(0);
        HashSet<int> visited = [];
        while (pending.TryPop(out int position))
        {
            if (position >= script.Length || !visited.Add(position))
            {
                continue;
            }
            byte opcode = script[position++];
            if (opcode == 0x93)
            {
                int start = position;
                while (position < script.Length)
                {
                    byte code = script[position++];
                    if (code == 0xFF)
                    {
                        ranges.Add(start..position);
                        break;
                    }
                    position += code is >= 0xEA and <= 0xF1 ? 2 : code == 0xF8 || japanese && code is >= 0xFA and <= 0xFE ? 1 : 0;
                }
                if (ranges.Count == 0 || ranges[^1].Start.Value != start)
                {
                    throw new InvalidDataException("A FFVII AI message lacks its terminator.");
                }
            }
            else if (opcode == 0xA0)
            {
                int length = position >= script.Length ? -1 : script[(position + 1)..].IndexOf((byte)0);
                if (length < 0)
                {
                    throw new InvalidDataException("A FFVII AI debug message lacks its terminator.");
                }
                position += 2 + length;
            }
            else if (opcode is >= 0x70 and <= 0x72)
            {
                if (position + 2 > script.Length)
                {
                    throw new InvalidDataException("A FFVII battle AI branch is truncated.");
                }
                pending.Push(BinaryPrimitives.ReadUInt16LittleEndian(script[position..]));
                if (opcode == 0x72)
                {
                    continue;
                }
                position += 2;
            }
            else
            {
                int width = opcode switch
                {
                    <= 3 or >= 0x10 and <= 0x13 => 2,
                    >= 0x60 and <= 0x62 => opcode - 0x5F,
                    >= 0x30 and <= 0x37 or >= 0x40 and <= 0x45 or >= 0x50 and <= 0x52 or 0x75 or >= 0x80 and <= 0x87 or >= 0x90 and <= 0x96 => 0,
                    _ => -1
                };
                if (width < 0)
                {
                    continue;
                }
                position += width;
            }
            if (position > script.Length)
            {
                throw new InvalidDataException("A FFVII battle AI instruction is truncated.");
            }
            pending.Push(position);
        }
        ranges.Sort(static (left, right) => left.Start.Value.CompareTo(right.Start.Value));
        return ranges;
    }
}
