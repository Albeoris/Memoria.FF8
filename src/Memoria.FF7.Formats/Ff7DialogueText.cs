using System.Globalization;
using System.Text;

namespace Memoria.FF7.Formats;

/// <summary>Translator-facing FFVII text. Control arguments are decimal, braces are doubled in prose.</summary>
public static class Ff7DialogueText
{
    public static string Export(IReadOnlyList<FieldTextToken> tokens, Func<byte, string>? glyph = null)
    {
        StringBuilder text = new();
        foreach (FieldTextToken token in tokens)
        {
            switch (token.Kind)
            {
                case FieldTextTokenKind.Glyph:
                    string value = token.Code < 0xE0 && glyph is not null ? glyph(token.Code) : token.Text;
                    text.Append(value.Replace("{", "{{").Replace("}", "}}"));
                    break;
                case FieldTextTokenKind.NewLine:
                    text.Append('\n');
                    break;
                case FieldTextTokenKind.Tab:
                    text.Append('\t');
                    break;
                case FieldTextTokenKind.ControllerButton:
                    text.Append($"{{Button {token.Code - 0xF6}}}");
                    break;
                case FieldTextTokenKind.CharacterName:
                case FieldTextTokenKind.PartyName:
                case FieldTextTokenKind.Color:
                case FieldTextTokenKind.Wait:
                    text.Append($"{{{token.Kind} {token.Argument}}}");
                    break;
                case FieldTextTokenKind.MemoryString:
                    text.Append($"{{MemoryString {token.Argument} {token.Argument2}}}");
                    break;
                default:
                    text.Append('{').Append(token.Kind).Append('}');
                    break;
            }
        }
        return text.ToString();
    }

    public static IReadOnlyList<FieldTextToken> Parse(string text)
    {
        List<FieldTextToken> tokens = [];
        for (int i = 0; i < text.Length; i++)
        {
            char current = text[i];
            if (current is '\n' or '\r' or '\t')
            {
                tokens.Add(current == '\t' ? new(FieldTextTokenKind.Tab, i, 0xE1, 0, 0, "") : new(FieldTextTokenKind.NewLine, i, 0xE7, 0, 0, ""));
                if (current == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }
            }
            else if (current is '{' or '}' && i + 1 < text.Length && current == text[i + 1])
            {
                tokens.Add(Glyph(i, current.ToString()));
                i++;
            }
            else if (current == '{')
            {
                int end = text.IndexOf('}', i + 1);
                if (end < 0 || end - i > 48)
                {
                    throw new InvalidDataException($"Invalid FFVII text tag at character {i}.");
                }
                tokens.Add(Control(text[(i + 1)..end], i));
                i = end;
            }
            else
            {
                if (current == '}' || char.IsControl(current) || !Rune.TryGetRuneAt(text, i, out _))
                {
                    throw new InvalidDataException($"Unexpected FFVII text character at {i}.");
                }
                int length = StringInfo.GetNextTextElementLength(text, i);
                tokens.Add(Glyph(i, text.Substring(i, length)));
                i += length - 1;
            }
        }
        return tokens.AsReadOnly();
    }

    private static FieldTextToken Glyph(int offset, string value) => new(FieldTextTokenKind.Glyph, offset, 0, 0, 0, value) { GlyphBank = -1 };

    private static FieldTextToken Control(string tag, int offset)
    {
        string[] fields = tag.Split(' ');
        int Number(int index, int maximum)
        {
            if (!ushort.TryParse(fields[index], NumberStyles.None, CultureInfo.InvariantCulture, out ushort value) || value > maximum)
            {
                throw new InvalidDataException($"Invalid FFVII control argument in {{{tag}}} at {offset}.");
            }
            return value;
        }

        FieldTextToken Simple(FieldTextTokenKind kind, byte code) => new(kind, offset, code, 0, 0, "");
        FieldTextToken Indexed(FieldTextTokenKind kind, int code, int max)
        {
            int value = Number(1, max);
            return new(kind, offset, (byte)(code + value), value, 0, "");
        }

        return fields switch
        {
            ["ChoiceTab"] => Simple(FieldTextTokenKind.ChoiceTab, 0xE0),
            ["NewPage"] => Simple(FieldTextTokenKind.NewPage, 0xE8),
            ["CharacterName", _] => Indexed(FieldTextTokenKind.CharacterName, 0xEA, 8),
            ["PartyName", _] => Indexed(FieldTextTokenKind.PartyName, 0xF3, 2),
            ["Button", _] => FieldText.Read([(byte)(0xF6 + Number(1, 3))])[0] with { Offset = offset },
            ["Color", _] => Indexed(FieldTextTokenKind.Color, 0xD2, 7),
            ["Flash"] => Simple(FieldTextTokenKind.Flash, 0xDA),
            ["Rainbow"] => Simple(FieldTextTokenKind.Rainbow, 0xDB),
            ["Pause"] => Simple(FieldTextTokenKind.Pause, 0xDC),
            ["Wait", _] => new(FieldTextTokenKind.Wait, offset, 0xDD, Number(1, ushort.MaxValue), 0, ""),
            ["DecimalVariable"] => Simple(FieldTextTokenKind.DecimalVariable, 0xDE),
            ["HexVariable"] => Simple(FieldTextTokenKind.HexVariable, 0xDF),
            ["Scroll"] => Simple(FieldTextTokenKind.Scroll, 0xE0),
            ["RightAlignedVariable"] => Simple(FieldTextTokenKind.RightAlignedVariable, 0xE1),
            ["MemoryString", _, _] => new(FieldTextTokenKind.MemoryString, offset, 0xE2, Number(1, ushort.MaxValue), Number(2, ushort.MaxValue), ""),
            ["FixedSpacing"] => Simple(FieldTextTokenKind.FixedSpacing, 0xE9),
            _ => throw new InvalidDataException($"Unknown FFVII control {{{tag}}} at {offset}.")
        };
    }

    public static IReadOnlyList<FieldTextToken> ReadSource(ReadOnlySpan<byte> original, bool japanese)
    {
        // Unassigned font cells are visible to translators. Controls and operands still require a valid encoding.
        return FieldText.Read(original, japanese, allowUnassignedGlyphs: true);
    }

    public static IReadOnlyList<FieldTextToken> Resolve(ReadOnlySpan<byte> original, bool japanese, string? translation)
    {
        if (translation is null)
        {
            return FieldText.Read(original, japanese);
        }
        IReadOnlyList<FieldTextToken> tokens = Parse(translation);
        ValidateParameters(ReadSource(original, japanese), tokens);
        return tokens;
    }

    public static void ValidateParameters(IReadOnlyList<FieldTextToken> source, IReadOnlyList<FieldTextToken> target)
    {
        static IEnumerable<(FieldTextTokenKind, int, int)> Parameters(IReadOnlyList<FieldTextToken> tokens)
        {
            return tokens.Where(token => token.Kind is FieldTextTokenKind.MemoryString or FieldTextTokenKind.DecimalVariable or FieldTextTokenKind.HexVariable or FieldTextTokenKind.RightAlignedVariable)
                .Select(token => (token.Kind, token.Argument, token.Argument2));
        }
        if (!Parameters(source).SequenceEqual(Parameters(target)))
        {
            throw new InvalidDataException("A translated FFVII message must retain its numeric and memory parameters in native order.");
        }
    }
}
