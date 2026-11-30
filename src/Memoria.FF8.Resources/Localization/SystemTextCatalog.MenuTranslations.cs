using System.Text;
using System.Text.RegularExpressions;

namespace Memoria.FF8.Resources.Localization;

public static partial class SystemTextCatalog
{
    /// <summary>Accepts a supported authored menu locale, including the Japanese resource code.</summary>
    public static string? NormalizeMenuLanguage(string? language)
    {
        string? normalized = language?.Trim().ToLowerInvariant();
        return normalized switch
        {
            "jp" => "ja",
            "en" or "fr" or "de" or "it" or "es" or "ja" or "ru" => normalized,
            _ => null
        };
    }

    private static class MenuTranslations
    {
        private const string ResourcePrefix = "Memoria.FF8.Resources.Localization.Menu.";
        private static readonly string[] Languages = ["en", "fr", "de", "it", "es", "ja", "ru"];
        private static readonly Dictionary<string, string[]> Entries = ReadEntries();
        private static readonly Dictionary<string, string>[] Sources = Languages.Select((_, index) => ReadSourceLookup(index)).ToArray();

        public static IEnumerable<KeyValuePair<string, string>> English => Entries.Select(entry => new KeyValuePair<string, string>(entry.Key, entry.Value[0]));

        public static string? Resolve(string id, string original, string language)
        {
            int index = Array.IndexOf(Languages, NormalizeMenuLanguage(language) ?? "en");
            if (Entries.TryGetValue(id, out string[]? entry) || AuthoredPrimaryId(id) is { } primary && Entries.TryGetValue(primary, out entry))
            {
                return entry[index].Length == 0 ? entry[0] : entry[index];
            }

            return Sources[index].GetValueOrDefault(original);
        }

        private static Dictionary<string, string[]> ReadEntries()
        {
            var assembly = typeof(SystemTextCatalog).Assembly;
            Dictionary<string, string[]> entries = new(StringComparer.Ordinal);
            foreach (string name in assembly.GetManifestResourceNames().Where(name => name.StartsWith(ResourcePrefix, StringComparison.Ordinal) && name.EndsWith(".tsv", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
            {
                using Stream stream = assembly.GetManifestResourceStream(name) ?? throw new InvalidDataException($"Missing menu localization resource {name}.");
                using StreamReader reader = new(stream, new UTF8Encoding(false, true));
                if (reader.ReadLine() != "id\t" + string.Join('\t', Languages))
                {
                    throw new InvalidDataException($"Invalid menu localization header in {name}.");
                }

                int lineNumber = 1;
                while (reader.ReadLine() is { } line)
                {
                    lineNumber++;
                    if (line.Length == 0)
                    {
                        continue;
                    }

                    string[] parts = line.Split('\t');
                    if (parts.Length != Languages.Length + 1 || string.IsNullOrWhiteSpace(parts[0]) || string.IsNullOrWhiteSpace(parts[1]))
                    {
                        throw new InvalidDataException($"Invalid menu localization row at {name}:{lineNumber}.");
                    }
                    string[] translations = parts.Skip(1).Select(Decode).ToArray();
                    if (!entries.TryAdd(parts[0], translations))
                    {
                        throw new InvalidDataException($"Duplicate menu localization identity '{parts[0]}' at {name}:{lineNumber}.");
                    }
                }
            }
            return entries;
        }

        private static string Decode(string text)
        {
            if (!text.Contains('\\'))
            {
                return text;
            }

            // A doubled backslash quotes a literal escape, while other unrecognized sequences stay literal.
            return Regex.Replace(text, @"\\(?:u0020|n|\\)", match => match.Value switch
            {
                @"\u0020" => " ",
                @"\n" => "\n",
                _ => @"\"
            });
        }

        private static Dictionary<string, string> ReadSourceLookup(int index)
        {
            Dictionary<string, string> sources = new(StringComparer.Ordinal);
            foreach (var group in Entries.Values.GroupBy(entry => entry[0], StringComparer.Ordinal))
            {
                string[] translations = group.Select(entry => entry[index]).Where(text => text.Length > 0).Distinct(StringComparer.Ordinal).Take(2).ToArray();
                if (translations.Length == 1)
                {
                    sources.Add(group.Key, translations[0]);
                }
            }
            return sources;
        }
    }
}
