using System.Buffers.Binary;
using System.Text;

namespace Memoria.FF7.Formats;

public static class KernelTextArchive
{
    public static IReadOnlyList<ReadOnlyMemory<byte>> Read(ReadOnlySpan<byte> source, int maximumDecodedBytes = 4 * 1024 * 1024)
    {
        byte[] decoded = Lzss.DecodeLengthFramed(source, maximumDecodedBytes);
        BinaryCursor cursor = new(decoded);
        List<ReadOnlyMemory<byte>> sections = new(18);
        for (int index = 0; index < 18; index++)
        {
            uint length = cursor.U32();
            if (length > int.MaxValue)
            {
                throw new InvalidDataException("A kernel text section exceeds its supported length.");
            }
            sections.Add(cursor.Take((int)length).ToArray());
        }
        if (cursor.Remaining != 0)
        {
            throw new InvalidDataException("The kernel text archive has data after its eighteen sections.");
        }
        return sections.AsReadOnly();
    }

    public static IReadOnlyList<string> ReadPlainStrings(ReadOnlySpan<byte> source, int count, int maximumStringBytes = 65536, bool japanese = false)
    {
        IReadOnlyList<ReadOnlyMemory<byte>> expandedStrings = ReadExpandedStrings(source, count, maximumStringBytes, japanese);
        List<string> strings = new(count);
        foreach (ReadOnlyMemory<byte> expandedString in expandedStrings)
        {
            ReadOnlySpan<byte> expanded = expandedString.Span;
            StringBuilder text = new();
            for (int position = 0; position < expanded.Length; position++)
            {
                byte code = expanded[position];
                if (code == 0xFF)
                {
                    break;
                }
                if (TryReadGlyph(expanded, ref position, japanese, out string glyph))
                {
                    text.Append(glyph);
                }
                else if (code == 0xF8)
                {
                    if (++position >= expanded.Length)
                    {
                        throw new InvalidDataException("A kernel color token is truncated.");
                    }
                }
                else
                {
                    throw new NotSupportedException($"Kernel plaintext token {code:X2} requires its native dynamic substitution owner.");
                }
            }
            strings.Add(text.ToString());
        }
        return strings.AsReadOnly();
    }

    public static bool TryReadGlyph(ReadOnlySpan<byte> source, ref int position, bool japanese, out string glyph)
    {
        byte code = source[position];
        if (japanese && (code < 0xE7 || code is >= 0xFA and <= 0xFE))
        {
            int bank = code < 0xFA ? 0 : code - 0xF9;
            if (bank != 0 && ++position >= source.Length)
            {
                throw new InvalidDataException("A kernel Japanese glyph is truncated.");
            }
            glyph = FieldText.DecodeJapaneseGlyph(bank, source[position]).ToString();
            return true;
        }
        if (!japanese && code < 0xE0)
        {
            glyph = FieldText.DecodeEnglishGlyph(code);
            return true;
        }
        glyph = "";
        return false;
    }

    /// <summary>Expands native dictionary references while preserving text controls and their operands.</summary>
    public static IReadOnlyList<ReadOnlyMemory<byte>> ReadExpandedStrings(ReadOnlySpan<byte> source, int count, int maximumStringBytes = 65536, bool japanese = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfNegative(maximumStringBytes);
        if (count > source.Length / 2)
        {
            throw new InvalidDataException("The kernel text offset directory is truncated.");
        }
        byte[] data = source.ToArray();
        List<ReadOnlyMemory<byte>> strings = new(count);
        for (int index = 0; index < count; index++)
        {
            int offset = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(index * 2));
            List<byte> expanded = new();
            if (!Expand(offset, data.Length, 0))
            {
                throw new InvalidDataException("A kernel text string has no native terminator.");
            }
            strings.Add(expanded.ToArray());

            bool Expand(int start, int end, int depth)
            {
                if (start < count * 2 || start >= data.Length || end < start || end > data.Length || depth >= 64)
                {
                    throw new InvalidDataException("A kernel text dictionary reference is invalid or recursive.");
                }
                for (int position = start; position < end;)
                {
                    byte code = data[position++];
                    if (code == 0xF9)
                    {
                        if (position >= end)
                        {
                            throw new InvalidDataException("A kernel text dictionary token is truncated.");
                        }
                        byte packed = data[position++];
                        int length = ((packed >> 6) * 2) + 4;
                        int reference = position - (packed & 63) - 3;
                        if (Expand(reference, reference + length, depth + 1))
                        {
                            return true;
                        }
                    }
                    else
                    {
                        Append(code);
                        if (code == 0xFF)
                        {
                            return true;
                        }
                        int operands = code is >= 0xEA and <= 0xF1 ? 2 : code == 0xF8 || japanese && code is >= 0xFA and <= 0xFE ? 1 : 0;
                        if (operands > end - position)
                        {
                            throw new InvalidDataException("A kernel text control token is truncated.");
                        }
                        for (int operand = 0; operand < operands; operand++)
                        {
                            Append(data[position++]);
                        }
                    }
                }
                return false;
            }

            void Append(byte value)
            {
                if (expanded.Count >= maximumStringBytes)
                {
                    throw new InvalidDataException("A kernel text string exceeds its expansion limit.");
                }
                expanded.Add(value);
            }
        }
        return strings.AsReadOnly();
    }
}
