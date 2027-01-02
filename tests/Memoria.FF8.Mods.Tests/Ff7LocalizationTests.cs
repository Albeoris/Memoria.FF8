using System.Text;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Localization.Authoring;
using Memoria.FF8.Mods.Localization;
using Memoria.FF8.Resources.Localization;

namespace Memoria.FF8.Mods.Tests;

public sealed class Ff7LocalizationTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "ff7-language-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void TextRoundTripPreservesAllFieldControlsAndLiteralBraces()
    {
        byte[] source = [0x5B, 0x5D, 0xE0, 0xE1, 0xE2, 0xE7, 0xE8, 0xEB, 0xF5, 0xF7, 0xFE, 0xD9, 0xFE, 0xDA, 0xFE, 0xDB, 0xFE, 0xDC, 0xFE, 0xDD, 0xFF, 0, 0xFE, 0xDE, 0xFE, 0xDF, 0xFE, 0xE0, 0xFE, 0xE1, 0xFE, 0xE2, 0xFF, 0x01, 4, 0, 0xFE, 0xE9, 0xFF];
        string text = Ff7DialogueText.Export(FieldText.Read(source));
        Assert.Contains("{{}}", text);
        Assert.Contains("{Wait 255}", text);
        Assert.Contains("{MemoryString 511 4}", text);
        var translated = Ff7DialogueText.Resolve(source, false, "Привет! " + text);
        Assert.Equal("Привет! " + text, Ff7DialogueText.Export(translated));
        Assert.Equal(-1, translated[0].GlyphBank);
        Assert.Equal(2, Ff7DialogueCursor.NumericParameterIndex(translated, translated.Single(token => token.Kind == FieldTextTokenKind.RightAlignedVariable)));
        Assert.Throws<InvalidDataException>(() => Ff7DialogueText.Resolve(source, false, text.Replace("511", "512")));
    }

    [Theory]
    [InlineData("{Wait 65536}")]
    [InlineData("{CharacterName 9}")]
    [InlineData("{PartyName -1}")]
    [InlineData("{Button 4}")]
    [InlineData("{MemoryString 0}")]
    [InlineData("{Color 8}")]
    [InlineData("{Unknown}")]
    [InlineData("{")]
    [InlineData("}")]
    public void UnknownOrInvalidControlsFailBeforePublication(string target)
    {
        Assert.Throws<InvalidDataException>(() => LocalizationProjectIO.Validate(Project(target)));
    }

    [Theory]
    [InlineData("ff7.field", "$fr_ff7.field_md1stin.0")]
    [InlineData("ff7.typo", "$en_ff7.typo_md1stin.0")]
    public void InvalidResourceIdentitiesFailBeforeWrite(string file, string key)
    {
        LocalizationProject project = Project("Test");
        Assert.Throws<InvalidDataException>(() => LocalizationProjectIO.Validate(project with { Entries = [project.Entries[0] with { File = file, Key = key }] }));
    }

    [Fact]
    public void UnassignedGlyphsAreVisibleDuringExportWithoutChangingNativeDecoding()
    {
        byte[] source = [0x21, 0xE9, 0x22, 0xFE, 0xDE];
        Assert.Throws<InvalidDataException>(() => FieldText.Read(source));
        Assert.Equal("A\uFFFDB{DecimalVariable}", Ff7DialogueText.Export(Ff7DialogueText.ReadSource(source, false)));
        Assert.Equal("\uFFFD", Ff7DialogueText.Export(Ff7DialogueText.ReadSource([0xFD, 0xFF], true)));
        Assert.Throws<InvalidDataException>(() => Ff7DialogueText.Resolve(source, false, "Lost parameter"));
        Assert.Equal("OK{DecimalVariable}", Ff7DialogueText.Export(Ff7DialogueText.Resolve(source, false, "OK{DecimalVariable}")));
    }

    [Fact]
    public void ChangingTranslationsRebindsOnlyMessagePresentation()
    {
        Ff7Dialogue original = new(7, 1, 12, 1, 2, 2, Page: 2, TokenPosition: 90, AwaitingInput: true, Presentation: new(6, 250, 90));
        Ff7Window window = new(1, 0, 0, 250, 90);
        const string text = "Да\nНет";
        var tokens = Ff7DialogueText.Parse(text);
        Ff7Dialogue translated = Ff7DialogueCursor.Rebind(original, tokens, text, window);
        Assert.True(translated.ChoiceReady);
        Assert.Equal(original.Selected, translated.Selected);
        Assert.Equal(original.RequestId, translated.RequestId);
        Assert.Equal(tokens.Count, translated.TokenPosition);
        Assert.Equal(translated, Ff7DialogueCursor.Rebind(translated, tokens, text, window));
        Assert.True(Ff7DialogueCursor.Confirm(translated, tokens).Presentation!.ConfirmPending);
        var restored = Ff7DialogueCursor.Rebind(translated, FieldText.Read([0x21, 0xE7, 0x22]), null, window);
        Assert.Null(restored.TranslationRevision);
        Assert.Equal(3, restored.TokenPosition);
    }

    [Theory]
    [InlineData("json", "split")]
    [InlineData("xlsx", "single")]
    public void DisabledTranslationUsesSeparateDiscoveryAndRetainsLastValidGeneration(string format, string layout)
    {
        string package = Path.Combine(root, "Mods", "Memoria", "localized");
        Ff7Localization.WriteNew(Project("Привет, {CharacterName 0}!"), package, format, layout, TestContext.Current.CancellationToken);
        using ModRuntime runtime = new(applicationBaseDirectory: root, modsDirectory: Path.Combine(root, "Mods"), watch: false, isCompatible: _ => false);
        Publish(runtime);
        ModPackage found = Assert.Single(runtime.Catalog.Packages, package => package.HasFf7Localization);
        Assert.False(found.RequestedEnabled);
        Assert.False(found.HasLocalization);
        ModCatalogScope seven = new(ModCatalogGame.Ff7, null);
        ModCatalogScope eight = new(ModCatalogGame.Ff8, null);
        Assert.True(seven.Includes(found));
        Assert.False(eight.Includes(found));
        Assert.True(new ModCatalogScope(ModCatalogGame.CrossWorld, null).Includes(found));
        ModPackage mixed = found with { HasLocalization = true };
        Assert.True(seven.Includes(mixed));
        Assert.True(eight.Includes(mixed));
        Assert.False(seven.Includes(mixed with { HasFf7Localization = false }));
        Assert.Equal("ru", found.Ff7TargetLanguage);
        Assert.Equal("en", found.Ff7SourceLanguage);
        Assert.True(runtime.SetEnabled(found.Id, true).Success);
        Publish(runtime);
        Assert.Equal(ModEffectiveStatus.Active, runtime.Catalog.Packages.Single(package => package.Id == found.Id).Status);
        Assert.Equal(Path.Combine(package, "ff7"), Ff7Localization.ProjectDirectory(package));
        LocalizationProject loaded = LocalizationProjectIO.Read(Ff7Localization.ProjectDirectory(package));
        Assert.Equal("Привет, {CharacterName 0}!", Assert.Single(loaded.Entries).Target);
        if (format == "json")
        {
            string file = Path.Combine(package, "ff7", loaded.Manifest.Payloads.Single().Path);
            string json = File.ReadAllText(file, new UTF8Encoding(false, true));
            Assert.Contains("Привет", json);
            ModCatalogSnapshot previous = runtime.Catalog;
            File.WriteAllText(file, json.Replace("CharacterName 0", "CharacterName 999"));
            runtime.Refresh();
            Assert.False(runtime.PreparePending(force: true));
            Assert.Same(previous, runtime.Catalog);
            Assert.Contains(runtime.Diagnostics, item => item.Code == "Memoria.InvalidFf7Localization");
        }
    }

    [Theory]
    [InlineData("json", "split")]
    [InlineData("xlsx", "single")]
    public async Task WorkshopEditsBecomeVisibleInTheNextTranslationGeneration(string format, string layout)
    {
        string package = Path.Combine(root, "Mods", "Memoria", "Example");
        Ff7Localization.WriteNew(Project(""), package, format, layout, TestContext.Current.CancellationToken);
        string id;
        using (ModRuntime mods = new(root, watch: false))
        {
            Publish(mods);
            id = mods.Catalog.Packages.Single(item => item.HasFf7Localization).Id;
            Assert.True(mods.SetEnabled(id, true).Success);
            Publish(mods);
            Assert.False(mods.Catalog.HasFf7Translation(id));
        }
        string directory = Ff7Localization.ProjectDirectory(package);
        LocalizationProjectStore store = new(directory);
        LocalizationRowSnapshot row = await store.ReadRowAsync(new("FF7", "ff7.field", "$en_ff7.field_md1stin.0"), TestContext.Current.CancellationToken);
        LocalizationCommitResult result = await store.CommitAsync(row, new(true, "Платформа"), TestContext.Current.CancellationToken);
        Assert.Equal(LocalizationCommitStatus.Saved, result.Status);
        Assert.Equal("Платформа", Assert.Single(LocalizationProjectIO.Read(directory).Entries).Target);
        using ModRuntime reopened = new(root, watch: false);
        Publish(reopened);
        Assert.True(reopened.Catalog.HasFf7Translation(id));
    }

    [Fact]
    public void SelectedTranslationChangesFieldAndKernelWithoutChangingGameData()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(directory), "Select an installed FFVII resource set.");
        Ff7Installation original = Ff7Installation.Discover(directory!, "en");
        LocalizationProject project = Project("Станция");
        project = project with { Entries = [.. project.Entries, new() { Category = "FF7", File = "ff7.kernel", Key = "$en_ff7.kernel_item.name.0", Target = "Зелье" }] };
        string package = Path.Combine(root, "Mods", "Memoria", "localized");
        Ff7Localization.WriteNew(project, package, "json", "single", TestContext.Current.CancellationToken);
        using ModRuntime runtime = new(applicationBaseDirectory: root, modsDirectory: Path.Combine(root, "Mods"), watch: false);
        Publish(runtime);
        string id = runtime.Catalog.Packages.Single(package => package.HasFf7Localization).Id;
        Assert.True(runtime.SetEnabled(id, true).Success);
        Publish(runtime);
        Ff7Installation selected = Ff7Localization.Apply(original, runtime.Catalog);
        Assert.Equal("en", selected.Language);
        Assert.Equal("Зелье", selected.KernelText.ReadSection(10)[0]);
        Assert.Equal(original.KernelText.ReadSection(10)[1], selected.KernelText.ReadSection(10)[1]);
        var scripts = Ff7FieldResources.Load(selected, "md1stin").Scripts;
        Assert.Equal("Станция", Ff7DialogueText.Export(scripts.ReadText(0)));
        Assert.Equal("Platform", Ff7DialogueText.Export(FieldText.Read(scripts.Texts[0].Span)));
        Assert.True(runtime.SetEnabled(id, false).Success);
        Publish(runtime);
        Assert.Same(original, Ff7Localization.Apply(original, runtime.Catalog));
        Assert.Equal("Зелье", selected.KernelText.ReadSection(10)[0]);
    }

    private static void Publish(ModRuntime runtime)
    {
        Assert.True(runtime.PreparePending(force: true), string.Join("\n", runtime.Diagnostics));
        Assert.True(runtime.CommitPending());
    }

    private static LocalizationProject Project(string target) => new()
    {
        Manifest = new()
        {
            MappingVersion = "ff7-1",
            TargetLanguage = "ru",
            ExtensionData = new() { ["packageName"] = JsonSerializer.SerializeToElement("Example") }
        },
        Entries = [new() { Category = "FF7", File = "ff7.field", Key = "$en_ff7.field_md1stin.0", Source = "Platform", Target = target }]
    };

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, true);
        }
    }
}
