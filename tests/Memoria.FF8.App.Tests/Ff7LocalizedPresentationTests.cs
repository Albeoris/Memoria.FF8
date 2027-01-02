using System.Text;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;

namespace Memoria.FF8.App.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class Ff7LocalizedPresentationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TranslatedGlyphsUseUnicodeAtTheSameRevealBoundaryInBothLayouts(bool japanese)
    {
        IReadOnlyList<FieldTextToken> tokens = Ff7DialogueText.Parse("Вперёд{Color 2} сейчас{NewPage}Позже");
        Ff7Dialogue dialogue = new(1, 0, 0, null, null, 0, TokenPosition: 10, Presentation: new(2, 212, 57));
        List<Ff7ProjectedDialogueToken> native = [];
        foreach (Ff7ProjectedDialogueToken projected in new Ff7DialogueProjection(dialogue, tokens, nativeFont: true))
        {
            native.Add(projected);
        }
        Assert.Equal(["Вперёд", "", " се"], native.Select(projected => projected.Token.Text));
        Assert.Equal(FieldTextTokenKind.Color, native[1].Token.Kind);
        Assert.Equal(Color.Red, Ff7CommonDialogueText.TextColor(native[1].Token.Argument));
        Assert.All(native.Where(run => run.HasText), run =>
        {
            Assert.False(run.UsesAtlasCode(japanese));
            Assert.False(Ff7FontRenderer.SupportsPlain(run.Token.Text, japanese));
            Assert.True(SystemTextLayout.MeasureAdvance(run.Token.Text, 10) > 0);
        });
        Ff7CommonDialogueText common = Ff7CommonDialogueText.Create(dialogue, tokens, token => token.Text, _ => "");
        Assert.Equal("Вперёд сейчас", common.Document.Text);
        Assert.Equal("Вперёд се", common.Document.Text[..common.VisibleCharacters]);
    }

    [Fact]
    public void ACombiningMarkDoesNotRevealTheNextLetterEarly()
    {
        const string firstLetter = "И\u0306";
        IReadOnlyList<FieldTextToken> tokens = Ff7DialogueText.Parse(firstLetter + "од");
        Ff7Dialogue dialogue = new(1, 0, 0, null, null, 0, TokenPosition: 2, Presentation: new(2, 212, 57));
        Ff7CommonDialogueText common = Ff7CommonDialogueText.Create(dialogue, tokens, token => token.Text, _ => "");
        int remaining = common.VisibleCharacters;
        Assert.Equal(firstLetter + "о", UiTextReveal.VisiblePrefix(common.Document.Text, ref remaining));
        List<string> native = [];
        foreach (Ff7ProjectedDialogueToken projected in new Ff7DialogueProjection(dialogue, tokens, nativeFont: true))
        {
            native.Add(projected.Token.Text);
        }
        Assert.Equal(firstLetter + "о", Assert.Single(native));
    }

    [Fact]
    public void AtlasLookupKeepsOriginalEncodedGlyphsAndUsesSystemFontsForUnsupportedNames()
    {
        Ff7ProjectedDialogueToken original = new(FieldText.Read([0x21, 0xFF])[0], true, 0);
        Assert.True(original.UsesAtlasCode(false));
        Assert.Equal((0, (byte)0x21), Ff7FontRenderer.PlainGlyph(new Rune('A'), false));
        Assert.True(Ff7FontRenderer.SupportsPlain("Café", false));
        Assert.True(Ff7FontRenderer.SupportsPlain("クラウド", true));
        Assert.False(Ff7FontRenderer.SupportsPlain("Клауд", false));
        Assert.False(Ff7FontRenderer.SupportsPlain("𐍈", true));
    }

    [Theory]
    [InlineData("Клауд", false)]
    [InlineData("Длинное имя", false)]
    [InlineData("Клауд", true)]
    public void LocalizedDefaultCanBeConfirmedWithoutAllowingUnencodableNativeRenames(string name, bool japanese)
    {
        Ff7CharacterDisplayIdentity identity = new(name, name, SessionGame.Ff7, 0, false);
        NamePromptOptions options = Ff7Scene.NamingOptions(identity, new UiImageSource(UiImageKind.HostArtwork, 1), japanese);
        MenuController menu = new();
        string? accepted = null;
        menu.OpenNamePrompt(0, name, value => accepted = value, options);
        Assert.Throws<ArgumentException>(() => menu.SetNameDraft("Другой"));
        Assert.Throws<ArgumentException>(() => menu.SetNameDraft("0123456789"));
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal(name, accepted);
        Assert.False(menu.IsOpen);
    }

    [Fact]
    public void MappingRecognizesLocalizedDefaultsAndKeepsRenames()
    {
        CharacterAppearanceMapping mapping = new(SessionGame.Ff7, 0, SessionGame.Ff8, 0, Ff7ModelAppearance.GeneralFieldProfileVersion);
        Ff7CharacterPresentationIdentity identity = new([mapping], ff7DefaultName: id => id == 0 ? "Клауд" : "Имя");
        Assert.Equal("Squall", identity.Resolve(0, "Клауд").Name);
        Assert.Equal("Neo", identity.Resolve(0, "Neo").Name);
        Assert.Equal("Cloud", identity.Resolve(0, "Cloud").Name);
        Assert.Equal("Имя", identity.Resolve(1, "Имя").DefaultName);
    }

    [Fact]
    public void TranslatedCreditsKeepCenterAndColumnPositionsAndFitLongNames()
    {
        string family = SystemFontCatalog.DefaultFamily;
        Ff7CreditTextLayout center = Ff7CreditTextLayout.Create("Перевод", 40, Vector2.One, family);
        var (text, offset) = Assert.Single(center.Columns);
        Assert.Equal("Перевод", text);
        Assert.InRange(offset + SystemTextLayout.MeasureAdvance(text, center.Size, family) / 2, 319, 321);
        Ff7CreditTextLayout pair = Ff7CreditTextLayout.Create("Первая колонка\t" + new string('Я', 64), 20, new Vector2(2), family);
        Assert.Equal([0f, 640f], pair.Columns.Select(column => column.Offset));
        Assert.All(pair.Columns, column => Assert.InRange(SystemTextLayout.MeasureAdvance(column.Text, pair.Size, family), 1, 641));
    }
}
