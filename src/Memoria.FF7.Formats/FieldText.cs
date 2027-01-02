using System.Text;

namespace Memoria.FF7.Formats;

public enum FieldTextTokenKind
{
    Glyph,
    ChoiceTab,
    Tab,
    NewLine,
    NewPage,
    CharacterName,
    PartyName,
    ControllerButton,
    Color,
    Flash,
    Rainbow,
    Pause,
    Wait,
    DecimalVariable,
    HexVariable,
    Scroll,
    RightAlignedVariable,
    MemoryString,
    FixedSpacing
}

public sealed record FieldTextToken(FieldTextTokenKind Kind, int Offset, byte Code, int Argument, int Argument2, string Text)
{
    public int GlyphBank { get; init; }
}

public static class FieldText
{
    private static readonly Encoding Roman = CodePagesEncodingProvider.Instance.GetEncoding(10000) ?? throw new InvalidOperationException("Mac Roman encoding is unavailable.");

    public static IReadOnlyList<FieldTextToken> Read(ReadOnlySpan<byte> source, bool japanese = false) => Read(source, japanese, false);

    internal static IReadOnlyList<FieldTextToken> Read(ReadOnlySpan<byte> source, bool japanese, bool allowUnassignedGlyphs)
    {
        BinaryCursor cursor = new(source);
        List<FieldTextToken> tokens = new();
        while (cursor.Remaining > 0)
        {
            int offset = cursor.Position;
            byte code = cursor.U8();
            if (code == 255)
            {
                break;
            }
            if (japanese && IsJapaneseGlyph(code, cursor.Remaining > 0 ? source[cursor.Position] : null))
            {
                int bank = code < 0xFA ? 0 : code - 0xF9;
                byte glyph = bank == 0 ? code : cursor.U8();
                string letter = allowUnassignedGlyphs && !Ff7JapaneseGlyphs.IsAssigned(bank, glyph) ? "\uFFFD" : DecodeJapaneseGlyph(bank, glyph).ToString();
                tokens.Add(new FieldTextToken(FieldTextTokenKind.Glyph, offset, glyph, 0, 0, letter) { GlyphBank = bank });
                continue;
            }
            if (!japanese && code < 0xE0)
            {
                tokens.Add(new FieldTextToken(FieldTextTokenKind.Glyph, offset, code, 0, 0, DecodeEnglishGlyph(code)));
                continue;
            }
            if (allowUnassignedGlyphs && code is 0xE5 or 0xE9)
            {
                tokens.Add(new FieldTextToken(FieldTextTokenKind.Glyph, offset, code, 0, 0, "\uFFFD"));
                continue;
            }
            FieldTextToken token;
            if (code == 0xFE)
            {
                byte control = cursor.U8();
                FieldTextTokenKind kind = control switch
                {
                    >= 0xD2 and <= 0xD9 => FieldTextTokenKind.Color,
                    0xDA => FieldTextTokenKind.Flash,
                    0xDB => FieldTextTokenKind.Rainbow,
                    0xDC => FieldTextTokenKind.Pause,
                    0xDD => FieldTextTokenKind.Wait,
                    0xDE => FieldTextTokenKind.DecimalVariable,
                    0xDF => FieldTextTokenKind.HexVariable,
                    0xE0 => FieldTextTokenKind.Scroll,
                    0xE1 => FieldTextTokenKind.RightAlignedVariable,
                    0xE2 => FieldTextTokenKind.MemoryString,
                    0xE9 => FieldTextTokenKind.FixedSpacing,
                    _ => throw new InvalidDataException($"Unsupported FF7 text control FE {control:X2} at offset {offset}.")
                };
                int argument = kind is FieldTextTokenKind.Wait or FieldTextTokenKind.MemoryString ? cursor.U16() : kind == FieldTextTokenKind.Color ? control - 0xD2 : 0;
                int argument2 = kind == FieldTextTokenKind.MemoryString ? cursor.U16() : 0;
                token = new FieldTextToken(kind, offset, control, argument, argument2, "");
            }
            else
            {
                FieldTextTokenKind kind = code switch
                {
                    0xE0 => FieldTextTokenKind.ChoiceTab,
                    0xE1 => FieldTextTokenKind.Tab,
                    0xE2 or 0xE3 or 0xE4 or 0xE6 => FieldTextTokenKind.Glyph,
                    0xE7 => FieldTextTokenKind.NewLine,
                    0xE8 => FieldTextTokenKind.NewPage,
                    >= 0xEA and <= 0xF2 => FieldTextTokenKind.CharacterName,
                    >= 0xF3 and <= 0xF5 => FieldTextTokenKind.PartyName,
                    >= 0xF6 and <= 0xF9 => FieldTextTokenKind.ControllerButton,
                    _ => throw new InvalidDataException($"Unsupported FF7 text byte {code:X2} at offset {offset}.")
                };
                int argument = kind == FieldTextTokenKind.CharacterName ? code - 0xEA : kind == FieldTextTokenKind.PartyName ? code - 0xF3 : 0;
                string text = code switch
                {
                    0xE2 => ", ",
                    0xE3 => ".\"",
                    0xE4 => "…\"",
                    0xE6 => "⑬",
                    0xF6 => "〇",
                    0xF7 => "△",
                    0xF8 => "☐",
                    0xF9 => "✕",
                    _ => ""
                };
                token = new FieldTextToken(kind, offset, code, argument, 0, text);
            }
            tokens.Add(token);
        }
        return tokens.AsReadOnly();
    }

    public static int FindTerminatedLength(ReadOnlySpan<byte> source, bool japanese = false)
    {
        BinaryCursor cursor = new(source);
        while (cursor.Remaining > 0)
        {
            byte code = cursor.U8();
            if (code == 0xFF)
            {
                return cursor.Position - 1;
            }
            if (japanese && code is >= 0xFA and <= 0xFD)
            {
                cursor.Skip(1);
            }
            else if (code == 0xFE)
            {
                byte control = cursor.U8();
                if (control == 0xDD)
                {
                    cursor.Skip(2);
                }
                else if (control == 0xE2)
                {
                    cursor.Skip(4);
                }
            }
        }
        throw new InvalidDataException("FF7 field text has no terminator.");
    }

    internal static bool IsJapaneseGlyph(byte code, byte? next) => code < 0xE7 || code is >= 0xFA and <= 0xFD || code == 0xFE && next is < 0xD2;

    internal static char DecodeJapaneseGlyph(int bank, byte code) => Ff7JapaneseGlyphs.Decode(bank, code);

    public static bool TryEncodeJapaneseGlyph(char character, out int bank, out byte code) => Ff7JapaneseGlyphs.TryEncode(character, out bank, out code);

    public static bool TryEncodeName(string value, bool japanese, Span<byte> destination)
    {
        int position = 0;
        foreach (char character in value)
        {
            int bank = 0;
            byte code;
            if (japanese)
            {
                if (!Ff7JapaneseGlyphs.TryEncode(character, out bank, out code))
                {
                    return false;
                }
            }
            else if (character >= ' ' && character <= '~')
            {
                code = (byte)(character - ' ');
            }
            else
            {
                return false;
            }
            if (destination.Length - position <= (bank == 0 ? 1 : 2))
            {
                return false;
            }
            if (bank != 0)
            {
                destination[position++] = (byte)(bank + 0xF9);
            }
            destination[position++] = code;
        }
        destination[position..].Fill(byte.MaxValue);
        return true;
    }

    public static string DecodeEnglishGlyph(byte code)
    {
        if (code >= 0xE0)
        {
            throw new ArgumentOutOfRangeException(nameof(code));
        }
        return code switch
        {
            < 0x5F => ((char)(code + 32)).ToString(),
            0x5F or 0xAA or 0xD0 => " ",
            0x80 => "⌘",
            0x84 => "Ù",
            0x85 => "Û",
            0x86 => "¶",
            _ => Roman.GetString([(byte)(code + 32)])
        };
    }
}
