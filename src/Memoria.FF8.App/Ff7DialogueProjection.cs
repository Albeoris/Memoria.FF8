using System.Text;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8;

internal readonly struct Ff7DialogueProjection(Ff7Dialogue dialogue, IReadOnlyList<FieldTextToken> tokens, bool nativeFont)
{
    public Enumerator GetEnumerator()
    {
        int start = 0;
        int page = 0;
        for (int index = 0; index < tokens.Count && page < dialogue.Page; index++)
        {
            if (IsPageBoundary(tokens[index].Kind, nativeFont))
            {
                page++;
                start = index + 1;
            }
        }
        int expansion = dialogue.Presentation?.ExpansionOffset ?? 0;
        int limit = nativeFont ? Math.Min(dialogue.TokenPosition + (expansion > 0 ? 1 : 0), tokens.Count) : tokens.Count;
        if (!nativeFont && page != dialogue.Page)
        {
            start = limit;
        }
        return new(tokens, nativeFont, start, limit, dialogue.TokenPosition, expansion);
    }

    private static bool IsPageBoundary(FieldTextTokenKind kind, bool nativeFont)
    {
        return kind == FieldTextTokenKind.NewPage || nativeFont && kind == FieldTextTokenKind.Scroll;
    }

    public struct Enumerator(IReadOnlyList<FieldTextToken> tokens, bool nativeFont, int start, int limit, int tokenPosition, int expansion)
    {
        private int index = start - 1;
        private FieldTextToken? current;

        public readonly Ff7ProjectedDialogueToken Current => new(current!, index < tokenPosition, index == tokenPosition ? expansion : 0);

        public bool MoveNext()
        {
            index++;
            if (index >= limit)
            {
                return false;
            }
            current = tokens[index];
            // Shape a contiguous translated run together, stopping at the reveal cursor or a layout command.
            if (nativeFont && IsTranslatedGlyph(current) && index + 1 < limit && IsTranslatedGlyph(tokens[index + 1]))
            {
                StringBuilder run = new(current.Text);
                while (index + 1 < limit && IsTranslatedGlyph(tokens[index + 1]))
                {
                    run.Append(tokens[++index].Text);
                }
                current = current with { Text = run.ToString() };
            }
            return !IsPageBoundary(current.Kind, nativeFont);
        }

        private static bool IsTranslatedGlyph(FieldTextToken token) => token is { Kind: FieldTextTokenKind.Glyph, GlyphBank: -1 };
    }
}

internal readonly record struct Ff7ProjectedDialogueToken(FieldTextToken Token, bool FullyVisible, int ExpansionOffset)
{
    public bool UsesAtlasCode(bool japanese) => Token is { Kind: FieldTextTokenKind.Glyph, GlyphBank: >= 0 } && (japanese || Token.Code < 0xE0);

    public bool HasText => Token.Kind is FieldTextTokenKind.Glyph or FieldTextTokenKind.CharacterName or FieldTextTokenKind.PartyName or
        FieldTextTokenKind.DecimalVariable or FieldTextTokenKind.HexVariable or FieldTextTokenKind.RightAlignedVariable;

    public string VisibleText(string text)
    {
        if (FullyVisible)
        {
            return text;
        }
        int remaining = ExpansionOffset;
        return remaining == 0 ? "" : UiTextReveal.VisiblePrefix(text, ref remaining);
    }

    public int VisibleCharacterCount(string text)
    {
        return FullyVisible || ExpansionOffset != 0 ? UiTextReveal.CharacterCount(VisibleText(text)) : 0;
    }
}
