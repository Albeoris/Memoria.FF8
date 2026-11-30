using Memoria.FF8.GameUi;
using Memoria.FF8.Mods.Localization;
using Memoria.FF8.Resources.Localization;

namespace Memoria.FF8.App.Tests;

public sealed class MenuLocalizationCatalogTests
{
    [Theory]
    [InlineData("en", "Sections")]
    [InlineData("fr", "Rubriques")]
    [InlineData("ja", "カテゴリ")]
    [InlineData("JP", "カテゴリ")]
    [InlineData("ru", "Разделы")]
    public void SettingsAndGeneratedAliasesUseTheActiveAuthoredLocale(string language, string expected)
    {
        MenuController menu = new(() => new MenuData());
        menu.ConnectLocalizationText((_, original) => original, () => language);

        Assert.Equal(expected, menu.SystemText("settings.workspace.sections", "Sections"));
        Assert.Equal(expected, menu.SystemText("debug.ff7.sections", "Sections"));
        Assert.Equal(expected, menu.SystemText("generated.workspace.section-button", "Sections"));
        Assert.Equal("Vulkan", menu.SystemText("settings.preview-api.example", "Vulkan"));
        Assert.Equal("150%", menu.SystemText("settings.preview-scale.example", "150%"));
        Assert.Equal(expected, SystemTextCatalog.TranslateCatalogKey(null, SystemTextCatalog.Key("settings.workspace.sections"), "Sections", language));
    }

    [Fact]
    public void ModOverridesAndLegacyKeysTakePrecedenceOverAuthoredCopy()
    {
        string? activeTranslation = "Override";
        string language = "fr";
        MenuController menu = new(() => new MenuData());
        menu.ConnectLocalizationText((key, original) => key == SystemTextCatalog.Key("common.back") && activeTranslation is not null ? activeTranslation : original, () => language);

        Assert.Equal("Override", menu.SystemText("debug.rebuildrows.value.back", "Back"));
        activeTranslation = null;
        Assert.Equal("Retour", menu.SystemText("debug.rebuildrows.value.back", "Back"));
        language = "ru";
        Assert.Equal("Назад", menu.SystemText("debug.rebuildrows.value.back", "Back"));
        Assert.Equal("Back", SystemTextCatalog.Translate(null, "common.back", "Back", "unsupported"));
    }

    [Fact]
    public void StandaloneAuthoringConsumersResolveWithTheirHostCallback()
    {
        string LocalizeResource(string key, string original) => key == SystemTextCatalog.Key("common.cancel") ? "Override" : original;
        string HostLookup(string key, string original) => SystemTextCatalog.TranslateCatalogKey(LocalizeResource, key, original, "fr");

        Assert.Equal("Retour", SystemTextCatalog.Translate(HostLookup, "debug.rebuildrows.value.back", "Back"));
        Assert.Equal("Override", SystemTextCatalog.Translate(HostLookup, "save.gf-export.cancel", "Cancel"));
        Assert.Equal("Fallback", SystemTextCatalog.Translate(HostLookup, "unknown.extension.caption", "Fallback"));
        Assert.Equal("Native", HostLookup("$fr_0000_0000", "Native"));
    }

    [Fact]
    public void MenuCatalogsSupplyExportableEnglishAndPreserveFormatArgumentsAcrossLanguages()
    {
        var assembly = typeof(SystemTextCatalog).Assembly;
        string[] catalogs = assembly.GetManifestResourceNames().Where(name => name.StartsWith("Memoria.FF8.Resources.Localization.Menu.", StringComparison.Ordinal) && name.EndsWith(".tsv", StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(catalogs);
        IReadOnlyDictionary<string, LocalizationSourceEntry> sources = SystemTextCatalog.SourceEntries().ToDictionary(row => row.Key, StringComparer.Ordinal);
        Assert.Equal("Sections", sources[SystemTextCatalog.Key("settings.workspace.sections")].Text);
        foreach (string catalog in catalogs)
        {
            using StreamReader reader = new(assembly.GetManifestResourceStream(catalog)!);
            Assert.Equal("id\ten\tfr\tde\tit\tes\tja\tru", reader.ReadLine());
            while (reader.ReadLine() is { } line)
            {
                if (line.Length == 0)
                {
                    continue;
                }

                string[] fields = line.Split('\t');
                Assert.Equal(8, fields.Length);
                Assert.Contains(SystemTextCatalog.Key(fields[0]), sources);
                Assert.True(LocalizationCompositeFormatValidation.TryReadSource(fields[1], out var format), fields[0]);
                foreach (string translation in fields.Skip(2).Where(text => text.Length > 0))
                {
                    LocalizationCompositeFormatValidation.Validate(format, translation, fields[0]);
                }
            }
        }
    }
}
