using Albeoris.Games.FF8.TextEncoding.Tags;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;

namespace Memoria.FF8.App.Tests;

public sealed class DialogueRichTextTests
{
    [Fact]
    public void Button_tags_render_current_keyboard_bindings_with_adjacent_numbers_and_authored_lines()
    {
        const string encoded = "{Key Triangle}4{Line}{Key Square}3 {Key Circle}1{Line}{Key Cross}2";
        Assert.Equal("C4\nS3 V1\nX2", DialogueTextFormatter.Format(encoded));
    }

    [Theory]
    [InlineData(TextTagKey.Triangle, "C")]
    [InlineData(TextTagKey.Circle, "V")]
    [InlineData(TextTagKey.Cross, "X")]
    [InlineData(TextTagKey.Square, "S")]
    [InlineData(TextTagKey.L1, "H")]
    [InlineData(TextTagKey.R1, "G")]
    [InlineData(TextTagKey.UpKey, "Up")]
    [InlineData(TextTagKey.RightKey, "Right")]
    [InlineData(TextTagKey.DownKey, "Down")]
    [InlineData(TextTagKey.LeftKey, "Left")]
    public void Named_and_numeric_button_bindings_preserve_color_and_blink(TextTagKey key, string expected)
    {
        foreach (string parameter in new[] { key.ToString(), ((byte)key).ToString() })
        {
            DialogueRun run = Assert.Single(Assert.Single(Assert.Single(DialogueTextFormatter.Parse($"{{Color GreenBlink}}{{Key {parameter}}}").Pages).Lines).Runs);
            Assert.Equal(new DialogueRun(expected, Color.Lime, true, IsButton: true), run);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Native_inline_icons_keep_their_width_and_reveal_order(bool originalCompatible)
    {
        const string encoded = "A{Color GreenBlink}{Key 64}{Key JunctionMarker}{Key 66}{Key 67}B";
        DialogueDocument document = DialogueTextFormatter.Parse(encoded, buttonBindingHint: _ => throw new InvalidOperationException(), originalCompatible: originalCompatible);
        Assert.Equal("A\uFFFC\uFFFC\uFFFC\uFFFCB", document.Text);
        var dialogue = new Events.DialogueState(0, 0, encoded, 0, 0);
        var pages = originalCompatible
            ? DialogueLayout.CreateNative(document, dialogue, null, 16, text => text.Length * 4, iconWidth: _ => 7)
            : DialogueLayout.Create(document, dialogue, null, 16, text => text.Length * 4, iconWidth: _ => 7);
        DialogueVisualLine line = Assert.Single(Assert.Single(pages).Lines);
        Assert.Equal([0f, 4f, 11f, 18f, 25f, 32f], line.Runs.Select(run => run.X));
        Assert.Equal([7, 192, 6, 175], line.Runs.Skip(1).Take(4).Select(run => run.Run.Icon!.Value));
        Assert.All(line.Runs.Skip(1).Take(4), run =>
        {
            Assert.Equal(Color.Lime, run.Run.Color);
            Assert.True(run.Run.Blink);
        });
        Assert.Equal(6, DialoguePager.CharacterCount(pages[0]));
        int remaining = 1;
        Assert.Equal("{Key 64}", ButtonPrompt.VisibleText(line.Runs[1].Run, ref remaining));
        Assert.Empty(ButtonPrompt.VisibleText(line.Runs[2].Run, ref remaining));
    }

    [Fact]
    public void Unsupported_key_tags_remain_visible_in_legacy_text()
    {
        Assert.Equal("{Key 255}/{Key Unknown}", DialogueTextFormatter.Format("{Key 255}/{Key Unknown}"));
    }

    [Fact]
    public void Page_and_next_boundaries_preserve_source_lines_and_plain_text()
    {
        const string encoded = "One{Line}{Line}Two{Page}Three{Next}Four{End}";
        DialogueDocument document = DialogueTextFormatter.Parse(encoded);
        Assert.Equal("One\n\nTwo\nThree\nFour", DialogueTextFormatter.Format(encoded));
        Assert.Equal([DialoguePageBoundary.Initial, DialoguePageBoundary.Page, DialoguePageBoundary.Next], document.Pages.Select(page => page.Boundary));
        Assert.Equal([0, 1, 2, 3, 4], document.Pages.SelectMany(page => page.Lines).Select(line => line.SourceLineIndex));
        Assert.Equal(3, document.Pages[0].Lines.Count);
        Assert.Single(document.Pages[1].Lines);
        Assert.Single(document.Pages[2].Lines);
    }

    [Fact]
    public void Empty_pages_and_trailing_lines_are_retained()
    {
        DialogueDocument document = DialogueTextFormatter.Parse("{Page}{Next}{Line}");
        Assert.Equal(3, document.Pages.Count);
        Assert.Equal(2, document.Pages[2].Lines.Count);
        Assert.Equal("\n\n\n", document.Text);
        Assert.Equal("One\nTwo\nThree", DialogueTextFormatter.Format("One\r\nTwo\rThree"));
    }

    [Fact]
    public void Character_and_misc_name_references_use_the_native_naming_subjects()
    {
        Dictionary<int, string> names = new() { [0] = "Leon", [1] = "Cecilia", [2] = "Dog", [3] = "Unrelated" };
        const string encoded = "{Char Squall}/{Char Rinoa}/{Char Angelo1}/{Char Angelo2}/{Char Zell}/{Char Quistis}/{Name Squall}/{Name Rinoa}/{Name Angelo}/{Name Shiva}";
        Assert.Equal("Leon/Cecilia/Dog/Dog/Zell/Quistis/Leon/Cecilia/Dog/Shiva", DialogueTextFormatter.Format(encoded, names));
        Assert.Equal("Squall/Rinoa/Angelo", DialogueTextFormatter.Format("{Char Squall}/{Char Rinoa}/{Char Angelo2}"));
    }

    [Theory]
    [InlineData(TextTagTermEN.FishermansHorizon, 7)]
    [InlineData(TextTagTermEN.BalambGarden, 14)]
    [InlineData(TextTagTermEN.TrabiaGarden, 10)]
    [InlineData(TextTagTermEN.EastAcademy, 8)]
    [InlineData(TextTagTermEN.EastAcademyStation, 15)]
    [InlineData(TextTagTermEN.DesertPrison, 9)]
    [InlineData(TextTagTermEN.DesertPrisonStation, 17)]
    [InlineData(TextTagTermEN.LunarGate, 18)]
    [InlineData(TextTagTermEN.LunarBase, 11)]
    [InlineData(TextTagTermEN.ShumiVillage, 12)]
    [InlineData(TextTagTermEN.DelingCity, 13)]
    [InlineData(TextTagTermEN.DolletStation, 16)]
    [InlineData(TextTagTermEN.UltimeciaCastle, 29)]
    [InlineData(TextTagTermEN.Balamb, 2)]
    [InlineData(TextTagTermEN.Restores, 19)]
    public void TermReferencesUseTheirNativeDictionaryIndex(TextTagTermEN term, int index)
    {
        NativeTextTerms terms = new("en", Enumerable.Range(0, 32).Select(id => $"Source term {id}"));
        Assert.Equal($"Source term {index}", DialogueTextFormatter.Format($"{{TermEN {term}}}", terms: terms));
    }

    [Fact]
    public void All_defined_colors_have_a_semantic_color_and_independent_blink_flag()
    {
        TextTagColor[] colors = Enum.GetValues<TextTagColor>();
        Assert.Equal(16, colors.Length);
        for (int index = 0; index < 8; index++)
        {
            DialogueRun normal = Assert.Single(Assert.Single(Assert.Single(DialogueTextFormatter.Parse($"{{Color {colors[index]}}}text").Pages).Lines).Runs);
            DialogueRun blinking = Assert.Single(Assert.Single(Assert.Single(DialogueTextFormatter.Parse($"{{Color {colors[index + 8]}}}text").Pages).Lines).Runs);
            Assert.False(normal.Blink);
            Assert.True(blinking.Blink);
            Assert.Equal(normal.Color, blinking.Color);
        }
    }

    [Fact]
    public void Inline_colors_preserve_text_and_persist_across_pages_until_changed()
    {
        DialogueDocument document = DialogueTextFormatter.Parse("White{Color Red}Red{Color Red}Again{Page}Still{Color BlueBlink}Blue{Color White}White");
        Assert.Equal(2, document.Pages[0].Lines[0].Runs.Count);
        Assert.Equal(new DialogueRun("White", Color.White), document.Pages[0].Lines[0].Runs[0]);
        Assert.Equal(new DialogueRun("RedAgain", Color.Red), document.Pages[0].Lines[0].Runs[1]);
        Assert.Equal(new DialogueRun("Still", Color.Red), document.Pages[1].Lines[0].Runs[0]);
        Assert.Equal(new DialogueRun("Blue", Color.CornflowerBlue, true), document.Pages[1].Lines[0].Runs[1]);
        Assert.Equal(new DialogueRun("White", Color.White), document.Pages[1].Lines[0].Runs[2]);
    }

    [Theory]
    [InlineData("\"", "\"")]
    [InlineData("'", "'")]
    [InlineData("“", "”")]
    [InlineData("”", "“")]
    [InlineData("„", "“")]
    [InlineData("‟", "”")]
    [InlineData("‘", "’")]
    [InlineData("‚", "‘")]
    [InlineData("‛", "’")]
    [InlineData("«", "»")]
    [InlineData("»", "«")]
    [InlineData("‹", "›")]
    [InlineData("›", "‹")]
    [InlineData("「", "」")]
    [InlineData("『", "』")]
    [InlineData("｢", "｣")]
    [InlineData("〝", "〞")]
    [InlineData("〝", "〟")]
    [InlineData("＂", "＂")]
    [InlineData("＇", "＇")]
    public void Named_speech_recognizes_codepage_and_unicode_quotes_and_hanging_indent(string opening, string closing)
    {
        DialogueDocument document = DialogueTextFormatter.Parse($"Instructor{{Line}}{opening}First{{Line}}second{{Page}}third{closing}");
        Assert.Equal("Instructor", document.Pages[0].Speaker);
        Assert.Equal("Instructor", document.Pages[1].Speaker);
        Assert.True(document.Pages[0].Lines[0].IsSpeaker);
        DialogueLine first = document.Pages[0].Lines[1];
        Assert.True(first.IsQuoteStart);
        Assert.Equal(opening, first.HangingIndent);
        Assert.False(document.Pages[0].Lines[2].IsQuoteStart);
        Assert.Equal(opening, document.Pages[0].Lines[2].HangingIndent);
        Assert.Equal(opening, document.Pages[1].Lines[0].HangingIndent);
        Assert.False(document.Pages[1].Lines[0].IsSpeaker);
    }

    [Theory]
    [InlineData("Term{Line}Definition{Line}”Quoted phrase“ and{Line}plain explanation.")]
    [InlineData("A ”quoted“ title{Line}”Body“")]
    [InlineData("Instructor{Line}”Unclosed body")]
    [InlineData("Instructor{Line}”Quoted phrase“ and more text")]
    [InlineData("Instructor{Line}”Body“{Line}After")]
    [InlineData("Instructor{Line}{Line}”Body“")]
    [InlineData("”Body{Line}continuation“")]
    public void Ordinary_quotes_do_not_create_speaker_headings_or_hanging_indents(string text)
    {
        DialogueDocument document = DialogueTextFormatter.Parse(text);
        Assert.All(document.Pages, page => Assert.Null(page.Speaker));
        Assert.All(document.Pages.SelectMany(page => page.Lines), line =>
        {
            Assert.False(line.IsSpeaker);
            Assert.False(line.IsQuoteStart);
            Assert.Empty(line.HangingIndent);
        });
    }

    [Theory]
    [InlineData("“Body.”")]
    [InlineData("“Body”.")]
    [InlineData("”Body“!?…")]
    [InlineData("「Body」）")]
    public void Named_dialogue_accepts_closing_quotes_with_associated_punctuation(string body)
    {
        DialoguePage page = Assert.Single(DialogueTextFormatter.Parse($"Instructor{{Line}}{body}").Pages);
        Assert.Equal("Instructor", page.Speaker);
        Assert.True(page.Lines[1].IsQuoteStart);
    }

    [Fact]
    public void Plain_body_is_not_mistaken_for_a_speaker_and_explicit_speaker_is_supported()
    {
        DialoguePage ordinary = Assert.Single(DialogueTextFormatter.Parse("Choose:{Line}Yes{Line}No").Pages);
        Assert.Null(ordinary.Speaker);
        Assert.All(ordinary.Lines, line => Assert.False(line.IsSpeaker));
        DialoguePage explicitSpeaker = Assert.Single(DialogueTextFormatter.Parse("{Speaker}Instructor{Line}Unquoted instruction").Pages);
        Assert.Equal("Instructor", explicitSpeaker.Speaker);
        Assert.True(explicitSpeaker.Lines[0].IsSpeaker);
    }

    [Fact]
    public void Unquoted_field_translation_uses_the_speaker_heading_from_each_source_page()
    {
        const string source = "{Char Squall}{Line}{Pause 12}”First.“{Next}Instructor{Line}「Second";
        const string target = "{Char Squall}{Line}Привет.{Next}Инструктор{Line}До встречи.";
        DialogueDocument document = DialogueTextFormatter.Parse(target, new Dictionary<int, string> { [0] = "Леон" }, fieldSource: source);
        Assert.Equal("Леон", document.Pages[0].Speaker);
        Assert.Equal("Инструктор", document.Pages[1].Speaker);
        Assert.All(document.Pages, page =>
        {
            Assert.True(page.Lines[0].IsSpeaker);
            Assert.False(page.Lines[1].IsQuoteStart);
        });
        Assert.Equal("”", document.Pages[0].Lines[1].HangingIndent);
        Assert.Empty(document.Pages[1].Lines[1].HangingIndent);
        Assert.All(DialogueTextFormatter.Parse(target, originalCompatible: true, fieldSource: source).Pages, page => Assert.Null(page.Speaker));
    }

    [Fact]
    public void Repaginated_translation_inherits_the_first_heading_and_keeps_continuation_lines_in_the_body()
    {
        DialogueDocument document = DialogueTextFormatter.Parse("Сид{Line}Начнём.{Next}Первая часть{Line}продолжения.", fieldSource: "Cid{Line}“Let’s begin.”");
        Assert.All(document.Pages, page => Assert.Equal("Сид", page.Speaker));
        Assert.All(document.Pages[1].Lines, line => Assert.False(line.IsSpeaker));
    }

    [Theory]
    [InlineData("A «title»{Line}“Body”")]
    [InlineData("Title{Line}Plain body")]
    [InlineData("Title{Line}{Line}“Body”")]
    public void Field_translation_requires_a_source_heading(string source)
    {
        Assert.Null(Assert.Single(DialogueTextFormatter.Parse("Название{Line}Текст", fieldSource: source).Pages).Speaker);
    }

    [Fact]
    public void Speaker_can_change_at_a_source_page_and_custom_names_are_resolved_first()
    {
        DialogueDocument document = DialogueTextFormatter.Parse("{Char Squall}{Line}“First.”{Next}{Char Rinoa}{Line}“Second.”", new Dictionary<int, string> { [0] = "Leon", [1] = "Cecilia" });
        Assert.Equal("Leon", document.Pages[0].Speaker);
        Assert.Equal("Cecilia", document.Pages[1].Speaker);
        Assert.True(document.Pages[1].Lines[0].IsSpeaker);
        Assert.Equal(2, document.Pages[1].Lines[0].SourceLineIndex);
    }

    [Fact]
    public void Continuing_quoted_text_cannot_be_inferred_as_a_new_speaker()
    {
        DialogueDocument document = DialogueTextFormatter.Parse("Squall{Line}“First{Next}continued{Line}‘nested’{Line}last.”");
        Assert.Equal("Squall", document.Pages[1].Speaker);
        Assert.All(document.Pages[1].Lines, line => Assert.False(line.IsSpeaker));
        Assert.All(document.Pages[1].Lines, line => Assert.Equal("“", line.HangingIndent));
    }

    [Fact]
    public void Unnamed_quotes_remain_body_text_and_thoughts_do_not_require_a_speaker()
    {
        DialoguePage speech = Assert.Single(DialogueTextFormatter.Parse("「First{Line}second」").Pages);
        Assert.Null(speech.Speaker);
        Assert.False(speech.Lines[0].IsQuoteStart);
        Assert.Empty(speech.Lines[0].HangingIndent);
        DialoguePage thought = Assert.Single(DialogueTextFormatter.Parse("{Color Red}(Thinking.)").Pages);
        Assert.Null(thought.Speaker);
        Assert.True(thought.Lines[0].IsThought);
        Assert.All(thought.Lines[0].Runs, run => Assert.Equal(new Color(208, 208, 208), run.Color));
    }

    [Theory]
    [InlineData("[brackets]")]
    [InlineData("〖brackets〗")]
    public void Brackets_do_not_create_a_speaker_heading_or_quote_indentation(string text)
    {
        DialoguePage page = Assert.Single(DialogueTextFormatter.Parse($"Location{{Line}}{text}").Pages);
        Assert.Null(page.Speaker);
        Assert.All(page.Lines, line => Assert.False(line.IsSpeaker));
        Assert.All(page.Lines, line => Assert.Empty(line.HangingIndent));
    }

    [Theory]
    [InlineData("Press {Key Unknown} to get off.")]
    [InlineData("{Dialog SelectedGF}")]
    [InlineData("{Option 1}")]
    [InlineData("{Unknown 1}")]
    public void Unrelated_placeholders_remain_literal_text_for_their_owning_ui(string encoded)
    {
        Assert.Equal(encoded, DialogueTextFormatter.Format(encoded));
    }

    [Theory]
    [InlineData("(", ")")]
    [InlineData("（", "）")]
    public void Thoughts_are_grey_across_lines_pages_and_explicit_color_changes(string opening, string closing)
    {
        DialogueDocument document = DialogueTextFormatter.Parse($"{{Char Squall}}{{Line}}{{Color Red}}{opening}First{{Line}}{{Color BlueBlink}}nested (thought){{Next}}last{closing}{{Color Green}}Normal");
        Assert.Equal("Squall", document.Pages[0].Speaker);
        Assert.True(document.Pages[0].Lines[0].IsSpeaker);
        Assert.True(document.Pages[0].Lines[1].IsThought);
        Assert.True(document.Pages[0].Lines[2].IsThought);
        Assert.All(document.Pages[0].Lines.Skip(1).SelectMany(line => line.Runs), run => Assert.Equal(new Color(208, 208, 208), run.Color));
        Assert.Equal(new DialogueRun($"last{closing}", new Color(208, 208, 208), true), document.Pages[1].Lines[0].Runs[0]);
        Assert.Equal(new DialogueRun("Normal", Color.Lime), document.Pages[1].Lines[0].Runs[1]);
    }

    [Fact]
    public void Message_variables_are_expanded_before_building_runs()
    {
        NativeMessageVariables bank = NativeMessageVariables.FromColdProcess().WithWrite(1, -1);
        DialogueDocument document = DialogueTextFormatter.Parse("{Color Yellow}{Var 33}/{Var49}/{Var65}", messageVariables: bank);
        Assert.Equal("4,294,967,295/4294967295/FFFFFFFF", document.Text);
        Assert.Equal(Color.Yellow, document.Pages[0].Lines[0].Runs[0].Color);
        Assert.Throws<NotSupportedException>(() => DialogueTextFormatter.Parse("{Var 33}"));
    }

    [Theory]
    [InlineData("{Color Ultraviolet}")]
    [InlineData("{Char UnknownCharacter2}")]
    [InlineData("{Char 255}")]
    [InlineData("{TermEN MissingPlace}")]
    [InlineData("{Name MissingName}")]
    public void Unresolved_supported_references_fail_explicitly(string encoded)
    {
        Assert.Throws<NotSupportedException>(() => DialogueTextFormatter.Parse(encoded));
    }
}
