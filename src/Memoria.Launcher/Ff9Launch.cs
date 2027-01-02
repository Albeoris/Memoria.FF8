using System.Globalization;
using Memoria.FF7.Runtime;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.Launcher;

internal sealed record Ff9Launch(string Directory, string Language, string? ResumePath)
{
    internal static string DefaultLanguage(CultureInfo culture)
    {
        return culture.TwoLetterISOLanguageName switch
        {
            "en" when culture.Name.Equals("en-GB", StringComparison.OrdinalIgnoreCase) => "UK",
            "ja" => "JP",
            "de" => "GR",
            "fr" => "FR",
            "es" => "ES",
            "it" => "IT",
            _ => "US"
        };
    }

    internal static string? MissingResource(string directory)
    {
        string data = Path.Combine("x64", "FF9_Data");
        string[] required =
        [
            Path.Combine(data, "Managed", "Assembly-CSharp.dll"),
            Path.Combine(data, "resources.assets"),
            Path.Combine(data, "Plugins", "FF9SpecialEffectPlugin.dll")
        ];
        foreach (string relative in required)
        {
            if (!File.Exists(Path.Combine(directory, relative)))
            {
                return relative;
            }
        }
        foreach (int bundle in new[] { 2, 3, 4, 5, 7, 11, 12, 13, 14, 15, 16, 17, 18, 19 })
        {
            string relative = Path.Combine("StreamingAssets", $"p0data{bundle}.bin");
            if (!File.Exists(Path.Combine(directory, relative)))
            {
                return relative;
            }
        }
        return null;
    }

    internal static Ff9Launch Prepare(string directory, string newGameLanguage, string? resumePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        if (resumePath is not null)
        {
            using FileStream save = File.OpenRead(resumePath);
            if (CombinedSessionCodec.HasSignature(save))
            {
                byte[] payload = CombinedSessionCodec.Read(save).Ff9Payload ?? throw new InvalidDataException("This save has no FFIX continuation.");
                using MemoryStream data = new(payload, writable: false);
                return new Ff9Launch(directory, Ff9Session.ReadSaveLanguage(data), resumePath);
            }
            return new Ff9Launch(directory, Ff9Session.ReadSaveLanguage(save), resumePath);
        }
        if (!Ff9Resources.SupportsLanguage(newGameLanguage))
        {
            throw new ArgumentException($"Unsupported FFIX language {newGameLanguage}.", nameof(newGameLanguage));
        }
        return new Ff9Launch(directory, newGameLanguage, null);
    }
}
