using System.Collections;
using System.Globalization;
using System.Resources;
using System.Text;
using Memoria.FF8.Platform;

namespace Memoria.Launcher.Tests;

public sealed class LauncherUiLocalizationTests
{
    [Theory]
    [InlineData(null, "ru-RU", "ru-RU")]
    [InlineData("", "fr-CA", "fr-CA")]
    [InlineData(null, "pt-BR", "en")]
    [InlineData("unsupported", "de-AT", "de-AT")]
    [InlineData("JA", "en-US", "ja")]
    [InlineData("en", "ru-RU", "en")]
    public void ResolvesPreferenceAndOperatingSystemLanguage(string? preference, string system, string expected)
    {
        Assert.Equal(expected, Ui.ResolveCulture(preference, CultureInfo.GetCultureInfo(system)).Name);
    }

    [Fact]
    public void EmbeddedCatalogsCoverEveryLauncherLanguage()
    {
        Assert.Equal(GameResourceLanguages.Supported.Append("ru").Order(), Ui.Languages.Order());
        Dictionary<string, string> english = ReadCatalog("en");
        foreach (string language in Ui.Languages)
        {
            CultureInfo culture = CultureInfo.GetCultureInfo(language);
            Dictionary<string, string> translated = ReadCatalog(language);
            Assert.Equal(english.Keys.Order(), translated.Keys.Order());
            foreach ((string key, string neutral) in english)
            {
                string translation = translated[key];
                Assert.False(string.IsNullOrWhiteSpace(translation), $"{language}: {key}");
                int expectedArguments = CompositeFormat.Parse(neutral).MinimumArgumentCount;
                Assert.Equal(expectedArguments, CompositeFormat.Parse(translation).MinimumArgumentCount);
                string[] arguments = Enumerable.Range(0, expectedArguments).Select(index => $"<argument:{index}>").ToArray();
                string rendered = Ui.Get(culture, key, arguments);
                Assert.Equal(string.Format(culture, translation, arguments), rendered);
                string neutralRendered = string.Format(CultureInfo.InvariantCulture, neutral, arguments);
                foreach (string argument in arguments)
                {
                    Assert.Equal(neutralRendered.Contains(argument, StringComparison.Ordinal), rendered.Contains(argument, StringComparison.Ordinal));
                }
            }
        }
    }

    [Fact]
    public void RussianUsesLocalizedTextAndNumbers()
    {
        CultureInfo culture = CultureInfo.GetCultureInfo("ru-RU");
        Assert.Equal("Настройки", Ui.Get(culture, "Core.Settings"));
        Assert.Equal("Обслуживание", Ui.Get(culture, "Maintenance.Title"));
        Assert.Equal("Загрузка FFmpeg — получено 1,5 МиБ", Ui.Get(culture, "Core.FfmpegDownloading", 1.5));
        Assert.Equal("Settings", Ui.Get(CultureInfo.GetCultureInfo("ko-KR"), "Core.Settings"));
        Assert.Equal("Maintenance", Ui.Get(CultureInfo.GetCultureInfo("ko-KR"), "Maintenance.Title"));
    }

    [Fact]
    public void RussianUpdatePromptNamesTheCancelButton()
    {
        CultureInfo culture = CultureInfo.GetCultureInfo("ru-RU");
        string cancel = Ui.Get(culture, "Dialogs.Cancel");
        Assert.EndsWith("Нажмите «Отмена», чтобы сделать это потом.", Ui.Get(culture, "Updates.RestartLauncher", cancel));
        Assert.Contains("Нажмите «Отмена», чтобы продолжить игру.", Ui.Get(culture, "Updates.RestartGame", cancel));
    }

    [Fact]
    public void SavingAnInterfaceLanguagePreservesTheGameLanguage()
    {
        string path = Path.Combine(Path.GetTempPath(), "memoria-launcher-language-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, """{"LastGameDirectory":"game","ResourceLanguage":"ja","Appearance":"Dark"}""");
            LauncherSettings old = LauncherSettings.Load(path);
            Assert.Null(old.InterfaceLanguage);
            (old with { InterfaceLanguage = "ru" }).Save(path);

            LauncherSettings saved = LauncherSettings.Load(path);
            Assert.Equal("ru", saved.InterfaceLanguage);
            Assert.Equal("ja", saved.LegacyResourceLanguageFor("game"));
            Assert.Equal("Dark", saved.Appearance);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static Dictionary<string, string> ReadCatalog(string language)
    {
        string suffix = language == "en" ? "" : "." + language;
        string name = $"Memoria.Launcher.Localization.LauncherStrings{suffix}.resources";
        using Stream stream = typeof(Ui).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException(name);
        using ResourceReader reader = new(stream);
        return reader.Cast<DictionaryEntry>().ToDictionary(entry => (string)entry.Key, entry => (string)entry.Value!);
    }
}
