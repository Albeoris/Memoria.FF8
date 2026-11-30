using System.Globalization;
using System.Resources;

namespace Memoria.Launcher;

internal static class Ui
{
    internal static IReadOnlyList<string> Languages { get; } = Array.AsReadOnly(new[] { "en", "fr", "de", "es", "it", "ja", "ru" });

    private const string CatalogName = "Memoria.Launcher.Localization.LauncherStrings";
    private static readonly ResourceManager EnglishCatalog = new(CatalogName, typeof(Ui).Assembly);
    private static readonly IReadOnlyDictionary<string, ResourceManager> Catalogs = ReadLocalizedCatalogs();

    internal static CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("en");

    internal static void Initialize(string? preference)
    {
        Culture = ResolveCulture(preference, CultureInfo.CurrentUICulture);
    }

    internal static CultureInfo ResolveCulture(string? preference, CultureInfo systemLanguage)
    {
        string? supported = NormalizePreference(preference);
        if (supported is not null)
        {
            return CultureInfo.GetCultureInfo(supported);
        }

        for (CultureInfo candidate = systemLanguage; candidate.Name.Length > 0; candidate = candidate.Parent)
        {
            if (Languages.Contains(candidate.Name))
            {
                return systemLanguage;
            }
        }

        return CultureInfo.GetCultureInfo("en");
    }

    internal static string? NormalizePreference(string? preference)
    {
        return Languages.FirstOrDefault(language => string.Equals(language, preference, StringComparison.OrdinalIgnoreCase));
    }

    internal static string Get(string key, params object?[] arguments)
    {
        return Get(Culture, key, arguments);
    }

    internal static string GetMediaMessage(string key, object?[] arguments)
    {
        return Get("Core." + key, arguments);
    }

    internal static string Get(CultureInfo culture, string key, params object?[] arguments)
    {
        string? template = Catalogs.TryGetValue(culture.TwoLetterISOLanguageName, out ResourceManager? catalog)
            ? catalog.GetString(key, CultureInfo.InvariantCulture)
            : null;
        if (string.IsNullOrWhiteSpace(template))
        {
            template = EnglishCatalog.GetString(key, CultureInfo.InvariantCulture) ?? throw new MissingManifestResourceException($"Missing launcher string: {key}");
        }
        return arguments.Length == 0 ? template : string.Format(culture, template, arguments);
    }

    private static IReadOnlyDictionary<string, ResourceManager> ReadLocalizedCatalogs()
    {
        var assembly = typeof(Ui).Assembly;
        HashSet<string> embedded = assembly.GetManifestResourceNames().ToHashSet(StringComparer.Ordinal);
        return Languages.Where(language => embedded.Contains($"{CatalogName}.{language}.resources"))
            .ToDictionary(language => language, language => new ResourceManager($"{CatalogName}.{language}", assembly), StringComparer.Ordinal);
    }
}
