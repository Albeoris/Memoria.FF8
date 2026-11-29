using System.Text.RegularExpressions;
using Albeoris.Games.FF8.TextEncoding.Tags;
using Memoria.FF8.Assets;
using Memoria.FF8.Assets.Localization;
using Memoria.FF8.Runtime;
using Memoria.FF8.Resources;
using Memoria.FF8.Resources.Localization;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal static partial class DialogueTextFormatter
{
    private static readonly Color GreyTextColor = new(208, 208, 208);
    private static readonly Func<ushort, string> DefaultButtonBindingHint = new KeyboardInput().NativeButtonBindingHint;

    internal static IReadOnlyDictionary<int, string> LocalizedCharacterNames(string encoded, IReadOnlyDictionary<int, string> names, ResourceService resources, Func<int, string?>? installedName = null)
    {
        if (!encoded.Contains("{Char ", StringComparison.Ordinal) && !encoded.Contains("{Name ", StringComparison.Ordinal))
        {
            return names;
        }
        Dictionary<int, string>? result = null;
        string table = LocalizationSourceExporter.KernelTable("Characters", "Name");
        for (int ordinal = 0; ordinal <= (int)TextTagCharacter.Ward - (int)TextTagCharacter.Squall; ordinal++)
        {
            int subject = GameNames.CharacterSubject(ordinal);
            if (names.ContainsKey(subject))
            {
                continue;
            }
            string original = GameNames.DefaultName(subject);
            string key = LocalizationSourceExporter.IndexedKey(resources.Source.Language, table, ordinal);
            string value = installedName?.Invoke(ordinal) ?? resources.Localize(key, original);
            if (value.EndsWith("{End}", StringComparison.Ordinal))
            {
                value = value[..^"{End}".Length];
            }
            if (value == original || string.IsNullOrWhiteSpace(value) || !GameNames.IsValidDraft(value) || value.Contains('{') || value.Contains('}'))
            {
                continue;
            }
            result ??= new(names);
            result.Add(subject, value);
        }
        return result ?? names;
    }

    public static string Format(string encoded, IReadOnlyDictionary<int, string>? names = null, NativeMessageVariables? messageVariables = null, Func<ushort, string>? buttonBindingHint = null, ITextTermSource? terms = null)
    {
        return Parse(encoded, names, messageVariables, buttonBindingHint, terms).Text;
    }

    internal static string FormatWithPrompts(string encoded, IReadOnlyDictionary<int, string>? names = null, NativeMessageVariables? messageVariables = null, Func<ushort, string>? buttonBindingHint = null, ITextTermSource? terms = null)
    {
        DialogueDocument document = Parse(encoded, names, messageVariables, buttonBindingHint, terms);
        string formatted = LocalizationTextComposition.Join("\n", document.Pages.SelectMany(page => page.Lines).Select(line => LocalizationTextComposition.Concat(line.Runs.Select(run => run.IsButton ? ButtonPromptText.Mark(run.Text) : run.Text).ToArray())));
        return document.Binding is null ? formatted : LocalizationTextTrace.Attach(formatted, document.Binding with { Text = formatted, Fragments = (LocalizationTextTrace.Find(formatted)?.Fragments ?? []).Select(fragment => fragment with { Binding = fragment.Binding with { Names = document.Binding.Names, MessageVariables = document.Binding.MessageVariables } }).ToArray() });
    }

    public static DialogueDocument Parse(string encoded, IReadOnlyDictionary<int, string>? names = null, NativeMessageVariables? messageVariables = null, Func<ushort, string>? buttonBindingHint = null, ITextTermSource? terms = null, bool originalCompatible = false, string? fieldSource = null)
    {
        LocalizationTextBinding? textBinding = LocalizationTextTrace.Find(encoded);
        DialogueDocument Bind(DialogueDocument document)
        {
            if (textBinding is null)
            {
                return document;
            }
            string rendered = document.Text;
            LocalizationTextBinding Capture(LocalizationTextBinding binding) => binding with { Names = names?.ToDictionary(pair => pair.Key, pair => pair.Value) ?? binding.Names, MessageVariables = messageVariables is null ? binding.MessageVariables : Enumerable.Range(0, 8).ToDictionary(slot => slot, slot => messageVariables.At(slot)), Arguments = names is null ? binding.Arguments : binding.Arguments.Append(names.ToDictionary(pair => pair.Key, pair => pair.Value)).ToArray() };
            return document with { Binding = Capture(textBinding) with { Text = rendered, Fragments = (LocalizationTextTrace.Find(rendered)?.Fragments ?? []).Select(fragment => fragment with { Binding = Capture(fragment.Binding) }).ToArray() } };
        }
        string expanded = ExpandVariablesWithSourceSpans(encoded, messageVariables);
        List<DialoguePage> pages = [];
        List<DialogueLine> lines = [];
        List<DialogueRun> runs = [];
        Color color = Color.White;
        bool blink = false;
        bool speakerMarker = false;
        int sourceLine = 0;
        int cursor = 0;
        DialoguePageBoundary boundary = DialoguePageBoundary.Initial;

        void Append(string text)
        {
            IReadOnlyList<string> pieces = ButtonPromptText.SplitLines(text);
            for (int index = 0; index < pieces.Count; index++)
            {
                foreach (DialogueRun run in ButtonPromptText.Runs(pieces[index]))
                {
                    if (run.IsButton)
                    {
                        runs.Add(run with { Color = color, Blink = blink });
                    }
                    else
                    {
                        AddRun(runs, run.Text, color, blink);
                    }
                }
                if (index < pieces.Count - 1)
                {
                    FinishLine();
                }
            }
        }

        void FinishLine()
        {
            lines.Add(new DialogueLine(runs.ToArray(), sourceLine++, IsSpeaker: speakerMarker && !originalCompatible));
            runs.Clear();
            speakerMarker = false;
        }

        void FinishPage(DialoguePageBoundary nextBoundary)
        {
            FinishLine();
            pages.Add(new DialoguePage(lines.ToArray(), Boundary: boundary));
            lines.Clear();
            boundary = nextBoundary;
        }

        DialogueDocument FinishDocument()
        {
            FinishPage(DialoguePageBoundary.Initial);
            if (originalCompatible)
            {
                return Bind(new DialogueDocument(pages));
            }
            IReadOnlyList<DialoguePage> sourcePages = fieldSource is null || fieldSource == encoded ? [] : ReadFieldSourcePages(fieldSource);
            return Bind(Decorate(pages, sourcePages));
        }

        foreach (Match match in InlineTag().Matches(expanded))
        {
            Append(LocalizationTextComposition.Slice(expanded, cursor, match.Index - cursor));
            string sourceToken = LocalizationTextComposition.Slice(expanded, match.Index, match.Length);
            string kind = match.Groups[1].Value;
            string parameter = match.Groups[2].Value;
            switch (kind)
            {
                case "Line":
                    FinishLine();
                    break;
                case "Page":
                    FinishPage(DialoguePageBoundary.Page);
                    break;
                case "Next":
                    FinishPage(DialoguePageBoundary.Next);
                    break;
                case "Speed":
                    if (!byte.TryParse(parameter, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out byte speed) || speed is > 0 and < 32)
                    {
                        throw new NotSupportedException($"Dialogue Speed parameter '{parameter}' is unsupported.");
                    }
                    if (speed == 0)
                    {
                        return FinishDocument();
                    }
                    break;
                case "End":
                case "Pause":
                    break;
                case "Speaker":
                    speakerMarker = true;
                    break;
                case "Color":
                    (color, blink) = ResolveColor(ParseEnum<TextTagColor>(parameter, kind));
                    break;
                case "Char":
                    Append(ExpandSourceToken(sourceToken, CharacterName(ParseEnum<TextTagCharacter>(parameter, kind), names)));
                    break;
                case "Name":
                    Append(ExpandSourceToken(sourceToken, MiscName(ParseEnum<TextTagName>(parameter, kind), names)));
                    break;
                case string termKind when termKind.StartsWith("Term", StringComparison.Ordinal):
                    if (terms is null)
                    {
                        throw new NotSupportedException("Native text terms require their source dictionary.");
                    }
                    if (!Albeoris.Games.FF8.TextEncoding.TextTagTerms.TryGetLanguage(kind, out var language) || !Albeoris.Games.FF8.TextEncoding.TextTagTerms.TryParse(language, parameter, out byte term))
                    {
                        throw new NotSupportedException($"Dialogue Term parameter '{parameter}' is unsupported.");
                    }
                    if (language != Albeoris.Games.FF8.TextEncoding.FF8TextLanguages.Parse(terms.Language))
                    {
                        throw new InvalidDataException("Native term language differs from its source dictionary.");
                    }
                    Append(ExpandSourceToken(sourceToken, terms.Resolve(unchecked((byte)(term - 32)))));
                    break;
                case "Key":
                    ushort buttons = ResolveButton(parameter);
                    if (buttons != 0)
                    {
                        string binding = ExpandSourceToken(sourceToken, (buttonBindingHint ?? DefaultButtonBindingHint)(buttons));
                        runs.AddRange(ButtonPromptText.BindingRuns(binding, color, blink));
                    }
                    else if (Enum.TryParse(parameter, out TextTagKey key) && NativeTextKeys.Icon(key) is int icon)
                    {
                        runs.Add(new DialogueRun(sourceToken, color, blink, Icon: icon));
                    }
                    else
                    {
                        Append(sourceToken);
                    }
                    break;
                default:
                    // Preserve unrelated placeholders until their owning UI supplies a presentation contract.
                    Append(sourceToken);
                    break;
            }
            cursor = match.Index + match.Length;
        }
        Append(LocalizationTextComposition.Slice(expanded, cursor, expanded.Length - cursor));
        return FinishDocument();
    }

    private static T ParseEnum<T>(string value, string tag) where T : struct, Enum
    {
        if (Enum.TryParse(value, out T result) && Enum.IsDefined(result))
        {
            return result;
        }
        throw new NotSupportedException($"Dialogue {tag} parameter '{value}' is unsupported.");
    }

    public static string ExpandButtonBindings(string encoded, Func<ushort, string>? buttonBindingHint = null)
    {
        LocalizationTextBinding? binding = LocalizationTextTrace.Find(encoded);
        string Replacement(Match match)
        {
            if (match.Groups[1].Value != "Key")
            {
                return match.Value;
            }
            ushort buttons = ResolveButton(match.Groups[2].Value);
            return buttons == 0 ? match.Value : (buttonBindingHint ?? DefaultButtonBindingHint)(buttons);
        }
        if (binding is null)
        {
            return InlineTag().Replace(encoded, match => Replacement(match));
        }
        List<string> pieces = [];
        int cursor = 0;
        foreach (Match match in InlineTag().Matches(encoded))
        {
            pieces.Add(LocalizationTextComposition.Slice(encoded, cursor, match.Index - cursor));
            string token = LocalizationTextComposition.Slice(encoded, match.Index, match.Length);
            bool replaces = match.Groups[1].Value == "Key" && ResolveButton(match.Groups[2].Value) != 0;
            pieces.Add(replaces ? ExpandSourceToken(token, Replacement(match)) : token);
            cursor = match.Index + match.Length;
        }
        pieces.Add(LocalizationTextComposition.Slice(encoded, cursor, encoded.Length - cursor));
        string expanded = LocalizationTextComposition.Concat(pieces.ToArray());
        return LocalizationTextTrace.Attach(expanded, binding with { Fragments = LocalizationTextTrace.Find(expanded)?.Fragments ?? [] });
    }

    private static ushort ResolveButton(string parameter)
    {
        return Enum.TryParse(parameter, out TextTagKey key) ? NativeTextKeys.HostButtonMask(key) : (ushort)0;
    }

    private static string CharacterName(TextTagCharacter character, IReadOnlyDictionary<int, string>? names)
    {
        int identity = character switch
        {
            >= TextTagCharacter.Squall and <= TextTagCharacter.Ward => GameNames.CharacterSubject((int)character - (int)TextTagCharacter.Squall),
            TextTagCharacter.Angelo1 or TextTagCharacter.Angelo2 => 2,
            TextTagCharacter.UnknownCharacter3 => GameNames.GrieverSubject,
            _ => -1
        };
        if (identity >= 0 && names?.TryGetValue(identity, out string? customName) == true)
        {
            return customName;
        }
        return character switch
        {
            TextTagCharacter.Angelo1 or TextTagCharacter.Angelo2 => "Angelo",
            TextTagCharacter.UnknownCharacter3 => GameNames.DefaultName(GameNames.GrieverSubject),
            TextTagCharacter.UnknownCharacter2 or TextTagCharacter.UnknownCharacter4 => throw new NotSupportedException($"Dialogue character {character} has no resolved name."),
            _ => character.ToString()
        };
    }

    private static string MiscName(TextTagName name, IReadOnlyDictionary<int, string>? names)
    {
        if (name is >= TextTagName.Quetzacotl and <= TextTagName.Eden)
        {
            int identity = (int)name - (int)TextTagName.Quetzacotl;
            int subject = GameNames.GuardianForceSubject(identity);
            return names?.GetValueOrDefault(subject) ?? GameNames.DefaultName(subject);
        }
        return name switch
        {
            TextTagName.Squall => CharacterName(TextTagCharacter.Squall, names),
            TextTagName.Rinoa => CharacterName(TextTagCharacter.Rinoa, names),
            TextTagName.Angelo => CharacterName(TextTagCharacter.Angelo1, names),
            TextTagName.Boko => names?.GetValueOrDefault(GameNames.BokoSubject) ?? GameNames.DefaultName(GameNames.BokoSubject),
            TextTagName.Griever => names?.GetValueOrDefault(GameNames.GrieverSubject) ?? GameNames.DefaultName(GameNames.GrieverSubject),
            _ => name.ToString()
        };
    }

    private static (Color Color, bool Blink) ResolveColor(TextTagColor color)
    {
        return color switch
        {
            TextTagColor.Disabled => (Color.DarkGray, false),
            TextTagColor.Grey => (GreyTextColor, false),
            TextTagColor.Yellow => (Color.Yellow, false),
            TextTagColor.Red => (Color.Red, false),
            TextTagColor.Green => (Color.Lime, false),
            TextTagColor.Blue => (Color.CornflowerBlue, false),
            TextTagColor.Purple => (Color.Violet, false),
            TextTagColor.White => (Color.White, false),
            TextTagColor.DisabledBlink => (Color.DarkGray, true),
            TextTagColor.GreyBlink => (GreyTextColor, true),
            TextTagColor.YellowBlink => (Color.Yellow, true),
            TextTagColor.RedBlink => (Color.Red, true),
            TextTagColor.GreenBlink => (Color.Lime, true),
            TextTagColor.BlueBlink => (Color.CornflowerBlue, true),
            TextTagColor.PurpleBlink => (Color.Violet, true),
            TextTagColor.WhiteBlink => (Color.White, true),
            _ => throw new NotSupportedException($"Dialogue color {color} is unsupported.")
        };
    }

    private static DialogueDocument Decorate(List<DialoguePage> pages, IReadOnlyList<DialoguePage> sourcePages)
    {
        List<DialoguePage> result = [];
        string? speaker = null;
        string openingQuote = "";
        string closingQuotes = "";
        int thoughtDepth = 0;
        for (int pageIndex = 0; pageIndex < pages.Count; pageIndex++)
        {
            DialoguePage page = pages[pageIndex];
            DialogueLine[] lines = page.Lines.ToArray();
            int first = Array.FindIndex(lines, line => line.Text.Trim().Length > 0);
            int next = first < 0 ? -1 : Array.FindIndex(lines, first + 1, line => line.Text.Trim().Length > 0);
            bool hasSpeechHeading = HasSpeechHeading(lines);
            int quoteLineIndex = hasSpeechHeading ? 1 : speaker is not null ? first : -1;
            bool quotedDialogue = openingQuote.Length == 0 && thoughtDepth == 0 && quoteLineIndex >= 0 && IsQuotedDialogue(pages, pageIndex, quoteLineIndex);
            bool namedThought = openingQuote.Length == 0 && thoughtDepth == 0 && next >= 0 && StartsThought(lines[next].Text) && !IsBlockStart(lines[first].Text);
            // The first page stays aligned even when the translator repaginates the message.
            DialoguePage? sourcePage = sourcePages.Count > 0 && (pageIndex == 0 || sourcePages.Count == pages.Count) ? sourcePages[pageIndex] : null;
            bool sourceHeading = first == 0 && next > 0 && sourcePage is not null
                && openingQuote.Length == 0 && thoughtDepth == 0 && !IsBlockStart(lines[first].Text) && !TryOpeningQuote(lines[next].Text.TrimStart(), out _, out _)
                && HasSpeechHeading(sourcePage.Lines);
            if (first >= 0 && (lines[first].IsSpeaker || (hasSpeechHeading && quotedDialogue) || namedThought || sourceHeading))
            {
                lines[first] = lines[first] with { IsSpeaker = true };
                speaker = lines[first].Text.Trim();
            }
            int indentStart = sourceHeading ? next : first;
            // A single source utterance can occupy several translated pages.
            DialoguePage? speechPage = sourcePage ?? (sourcePages.Count == 1 ? sourcePages[0] : null);
            string sourceIndent = "";
            int indentEnd = lines.Length;
            if (speechPage is not null && speaker is not null && indentStart >= 0 && !quotedDialogue && openingQuote.Length == 0
                && !TryOpeningQuote(lines[indentStart].Text.TrimStart(), out _, out _))
            {
                DialogueLine? body = speechPage.Lines.FirstOrDefault(line => !line.IsSpeaker);
                int trailingLines = speechPage.Lines.Reverse().TakeWhile(line => line.HangingIndent.Length == 0).Count();
                if (sourcePage is not null || trailingLines == 0)
                {
                    sourceIndent = body?.HangingIndent ?? "";
                    indentEnd -= trailingLines;
                }
            }
            for (int index = 0; index < lines.Length; index++)
            {
                DialogueLine line = lines[index];
                if (line.IsSpeaker)
                {
                    continue;
                }
                string trimmed = line.Text.Trim();
                string opening = "";
                string closing = "";
                bool quoteStart = quotedDialogue && index == quoteLineIndex && TryOpeningQuote(trimmed, out opening, out closing);
                if (quoteStart)
                {
                    openingQuote = opening;
                    closingQuotes = closing;
                }
                bool startsThought = thoughtDepth == 0 && StartsThought(trimmed);
                string indent = sourceIndent.Length > 0 && index >= indentStart && index < indentEnd && thoughtDepth == 0 && !startsThought ? sourceIndent : openingQuote;
                line = line with { HangingIndent = indent, IsQuoteStart = quoteStart };
                if (openingQuote.Length > 0 && trimmed.Length > (quoteStart ? openingQuote.Length : 0) && EndsQuotedDialogue(trimmed, closingQuotes))
                {
                    openingQuote = "";
                    closingQuotes = "";
                }
                if (thoughtDepth > 0 || startsThought)
                {
                    List<DialogueRun> thoughtRuns = [];
                    foreach (DialogueRun run in line.Runs)
                    {
                        if (run.IsInlineObject)
                        {
                            thoughtRuns.Add(run);
                            continue;
                        }
                        for (int characterIndex = 0; characterIndex < run.Text.Length; characterIndex++)
                        {
                            char character = run.Text[characterIndex];
                            if (character is '(' or '（')
                            {
                                thoughtDepth++;
                            }
                            AddRun(thoughtRuns, LocalizationTextTrace.Enabled ? LocalizationTextComposition.Slice(run.Text, characterIndex, 1) : character.ToString(), thoughtDepth > 0 ? GreyTextColor : run.Color, run.Blink);
                            if (character is ')' or '）' && thoughtDepth > 0)
                            {
                                thoughtDepth--;
                            }
                        }
                    }
                    line = line with { Runs = thoughtRuns.ToArray(), IsThought = true };
                }
                lines[index] = line;
            }
            result.Add(page with { Lines = lines, Speaker = speaker });
        }
        return new DialogueDocument(result);
    }

    private static bool IsQuotedDialogue(IReadOnlyList<DialoguePage> pages, int pageIndex, int quoteLineIndex)
    {
        DialogueLine openingLine = pages[pageIndex].Lines[quoteLineIndex];
        if (!TryOpeningQuote(openingLine.Text.TrimStart(), out _, out string closing))
        {
            return false;
        }
        for (int index = pageIndex; index < pages.Count; index++)
        {
            DialogueLine? last = pages[index].Lines.LastOrDefault(line => !string.IsNullOrWhiteSpace(line.Text));
            if (last is not null && EndsQuotedDialogue(last.Text, closing))
            {
                return true;
            }
        }
        return false;
    }

    private static bool HasSpeechHeading(IReadOnlyList<DialogueLine> lines)
    {
        return lines.Count >= 2 && HasSpeechHeading(lines[0].Text, lines[1].Text);
    }

    private static IReadOnlyList<DialoguePage> ReadFieldSourcePages(string encoded)
    {
        // Retain speech and page boundaries without resolving the original names, terms or input bindings.
        string structure = InlineTag().Replace(encoded, match => match.Groups[1].Value switch
        {
            "Line" or "Page" or "Next" or "Speaker" or "Speed" => match.Value,
            "Color" or "Pause" or "End" => "",
            _ => "\uFFFC"
        });
        return Parse(structure).Pages;
    }

    private static bool HasSpeechHeading(string firstLine, string secondLine)
    {
        return !string.IsNullOrWhiteSpace(firstLine) && !IsBlockStart(firstLine)
            && !firstLine.Any(character => TryOpeningQuote(character.ToString(), out _, out _) || "’»›」』｣〞〟".Contains(character))
            && TryOpeningQuote(secondLine.TrimStart(), out _, out _);
    }

    private static bool EndsQuotedDialogue(string text, string closing)
    {
        int end = text.Length - 1;
        while (end >= 0 && (char.IsWhiteSpace(text[end]) || ".,!?;:…)]}）】".Contains(text[end])))
        {
            end--;
        }
        return end >= 0 && closing.Contains(text[end]);
    }

    private static bool StartsThought(string text)
    {
        string trimmed = text.TrimStart();
        return trimmed.Length > 0 && trimmed[0] is '(' or '（';
    }

    private static bool IsBlockStart(string text)
    {
        string trimmed = text.TrimStart();
        return trimmed.Length > 0 && (trimmed[0] is '(' or '（' || TryOpeningQuote(trimmed, out _, out _));
    }

    private static bool TryOpeningQuote(string text, out string opening, out string closing)
    {
        opening = text.Length == 0 ? "" : text[..1];
        // European/Russian/Japanese codepages include corner, guillemet and curly quotation marks.
        // Unicode quotation marks cover pasted or translated dialogue, including reversed Russian curls.
        closing = opening switch
        {
            "\"" => "\"",
            "'" => "'",
            "“" => "”",
            "”" => "“”",
            "„" => "“”",
            "‟" => "”",
            "‘" => "’",
            "‚" => "‘’",
            "‛" => "’",
            "«" => "»",
            "»" => "«",
            "‹" => "›",
            "›" => "‹",
            "「" => "」",
            "『" => "』",
            "｢" => "｣",
            "〝" => "〞〟",
            "＂" => "＂",
            "＇" => "＇",
            _ => ""
        };
        return closing.Length > 0;
    }

    private static void AddRun(List<DialogueRun> runs, string text, Color color, bool blink)
    {
        if (text.Length == 0)
        {
            return;
        }
        if (runs.Count > 0 && !runs[^1].IsInlineObject && runs[^1].Color == color && runs[^1].Blink == blink)
        {
            runs[^1] = runs[^1] with { Text = LocalizationTextTrace.Enabled ? LocalizationTextComposition.Concat(runs[^1].Text, text) : runs[^1].Text + text };
        }
        else
        {
            runs.Add(new DialogueRun(text, color, blink));
        }
    }

    [GeneratedRegex(@"\{([^\s}]+)(?:\s+([^}]+))?\}")]
    private static partial Regex InlineTag();
}
