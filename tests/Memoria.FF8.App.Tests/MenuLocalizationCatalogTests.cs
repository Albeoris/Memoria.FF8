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
    public void PauseAndExitHaveRussianFallbacks()
    {
        string Translate(string id) => SystemTextCatalog.Translate(null, id, SystemTextCatalog.Defaults[id], "ru");

        Assert.Equal("Пауза", Translate("game.paused"));
        Assert.Equal("Выход из игры", Translate("game.exit.title"));
        Assert.Equal("Выйти из игры?\nНесохранённый прогресс будет потерян.", Translate("game.exit.message"));
        Assert.StartsWith("Редактор ещё сохраняет изменения.", Translate("game.exit.pending-save"));
        Assert.Equal("Отмена", Translate("game.exit.cancel"));
        Assert.Equal("Выйти", Translate("game.exit.accept"));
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

    [Theory]
    [InlineData("en", "Clipboard unavailable: ")]
    [InlineData("ru", "Буфер обмена недоступен: ")]
    public void EmbeddedClipboardPrefixPreservesItsExplicitlyEscapedJoiningSpace(string language, string expected)
    {
        string prefix = SystemTextCatalog.Translate(null, "localization.workbench.clipboard.failed", "Clipboard unavailable:", language);
        Assert.Equal(expected, prefix);
    }

    [Theory]
    [InlineData("lighting.editor.no-lights-in-this-field-n-nadd", "\n\n")]
    [InlineData("lighting.editor.select-a-light-in-the-list-or", "\n\n")]
    [InlineData("scene3d.text.this-view-replaces-every-listed-background-state", "\n")]
    public void EmbeddedEnglishHelpDecodesLineBreaks(string id, string lineBreaks)
    {
        string text = SystemTextCatalog.Translate(null, id, "Fallback", "en");
        Assert.Contains(lineBreaks, text);
        Assert.DoesNotContain(@"\n", text);
    }

    [Theory]
    [InlineData("ru")]
    [InlineData("ja")]
    [InlineData("fr")]
    [InlineData("de")]
    [InlineData("it")]
    [InlineData("es")]
    [InlineData("en")]
    public void PlayerSettingRegistryUsesAuthoredLabelsAndHelp(string language)
    {
        MenuController menu = new(() => new MenuData());
        menu.ConnectLocalizationText((_, original) => original, () => language);
        foreach (SettingPlacement item in SettingsPlacement.All.Where(item => item.Audience == SettingsAudience.Player))
        {
            MenuSetting definition = MenuSettings.Definitions.Single(setting => setting.Id == item.LegacyKey);
            string key = "setting." + item.Identity;
            string englishLabel = SystemTextCatalog.Defaults.GetValueOrDefault(key, definition.Id);
            string englishHelp = SystemTextCatalog.Defaults.GetValueOrDefault(key + ".help", definition.Description);
            string label = menu.SystemText(key, definition.Id);
            string help = menu.SystemText(key + ".help", definition.Description);
            Assert.False(string.IsNullOrWhiteSpace(label), $"{item.Identity} label in {language}");
            Assert.False(string.IsNullOrWhiteSpace(help), $"{item.Identity} help in {language}");
            if (language is "ru" or "ja")
            {
                if (item.Identity == "native-atb")
                {
                    Assert.Equal("ATB", label);
                    Assert.Equal("ATB", SystemTextCatalog.Translate(null, key, "Missing ATB translation", language));
                }
                else
                {
                    Assert.False(label == englishLabel || label == definition.Id, $"{item.Identity} label in {language}: {label}");
                }
                Assert.False(help == englishHelp || help == definition.Description, $"{item.Identity} help in {language}: {help}");
            }
        }
    }

    [Theory]
    [InlineData("language.download-apply", "Download and apply", "Скачать и применить", "ダウンロードして適用")]
    [InlineData("mods.library.downloads", "Downloads", "Загрузки", "ダウンロード")]
    [InlineData("settings.workspace.sections", "Sections", "Разделы", "カテゴリ")]
    [InlineData("debug.family.battle", "Battle", "Бой", "バトル")]
    [InlineData("setting.native-atb.option.0", "Active", "Активный", "アクティブ")]
    public void PlayerAndDeveloperSurfacesReadTheCurrentResourceLanguage(string id, string original, string russian, string japanese)
    {
        string? activeLanguage = "ru";
        string Localize(string key, string fallback) => SystemTextCatalog.TranslateCatalogKey(null, key, fallback, activeLanguage);
        MenuController menu = new(() => new MenuData());
        menu.ConnectLocalizationText(Localize, () => activeLanguage);

        Assert.Equal(russian, menu.SystemText(id, original));
        activeLanguage = "jp";
        Assert.Equal(japanese, menu.SystemText(id, original));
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
                Assert.All(fields, value => Assert.False(string.IsNullOrWhiteSpace(value), fields[0]));
                Assert.Contains(SystemTextCatalog.Key(fields[0]), sources);
                Assert.True(LocalizationCompositeFormatValidation.TryReadSource(fields[1], out var format), fields[0]);
                foreach (string translation in fields.Skip(2))
                {
                    LocalizationCompositeFormatValidation.Validate(format, translation, fields[0]);
                }
            }
        }
    }
}
