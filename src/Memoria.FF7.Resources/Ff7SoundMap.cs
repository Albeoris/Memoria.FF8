using System.Globalization;
using System.Text;

namespace Memoria.FF7.Resources;

public sealed record Ff7ExternalSound(string Name, string Path, double FadeIn = 0, double FadeOut = 0);

/// <summary>FFNx SFX and ambient configuration. Each playback owner has independent sequence cursors.</summary>
public sealed class Ff7SoundMap
{
    private sealed record Rule(string[] Names, double FadeIn, double FadeOut);

    private readonly Dictionary<string, Rule> rules = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> cursors = new(StringComparer.OrdinalIgnoreCase);
    private readonly bool ambient;

    private Ff7SoundMap(bool ambient)
    {
        this.ambient = ambient;
    }

    public static Ff7SoundMap Load(Ff7Installation installation, bool ambient)
    {
        string? config = installation.Replacement(ambient ? "ambient/config.toml" : "sfx/config.toml");
        if (config is null)
        {
            return new(ambient);
        }
        using Stream input = File.OpenRead(config);
        return Read(input, ambient);
    }

    public static Ff7SoundMap Read(Stream input, bool ambient)
    {
        const int limit = 2 * 1024 * 1024;
        using MemoryStream data = new();
        byte[] buffer = new byte[8192];
        int count;
        while ((count = input.Read(buffer)) != 0)
        {
            if (data.Length + count > limit)
            {
                throw new InvalidDataException("FFVII sound configuration exceeds the size limit.");
            }
            data.Write(buffer, 0, count);
        }
        data.Position = 0;
        using StreamReader reader = new(data, new UTF8Encoding(false, true));
        Ff7SoundMap result = new(ambient);
        string? key = null;
        string[]? names = null;
        double? fadeIn = null;
        double? fadeOut = null;
        int lineNumber = 0;

        void Finish()
        {
            if (key is null)
            {
                return;
            }
            if (names is null || !result.rules.TryAdd(key, new(names, fadeIn ?? 0, fadeOut ?? 0)))
            {
                throw new InvalidDataException($"Missing or duplicate FFVII sound sequence '{key}'.");
            }
        }

        while (reader.ReadLine() is { } raw)
        {
            lineNumber++;
            string line = raw.Split('#', 2)[0].Trim();
            if (line.Length == 0)
            {
                continue;
            }
            if (line.StartsWith('[') && line.EndsWith(']') && ValidName(line[1..^1]))
            {
                Finish();
                key = line[1..^1];
                names = null;
                fadeIn = fadeOut = null;
                continue;
            }
            if (key is not null && line.Split('=', 2, StringSplitOptions.TrimEntries) is [string property, string value])
            {
                if (property == "sequential" && names is null && value.StartsWith('[') && value.EndsWith(']'))
                {
                    names = value[1..^1].Split(',', StringSplitOptions.TrimEntries);
                    for (int i = 0; i < names.Length; i++)
                    {
                        string token = names[i];
                        if (ambient && token.Length > 2 && token[0] == '"' && token[^1] == '"' && ValidName(token[1..^1]))
                        {
                            names[i] = token[1..^1];
                        }
                        else if (!ambient && int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out int id))
                        {
                            names[i] = id.ToString(CultureInfo.InvariantCulture);
                        }
                        else
                        {
                            throw new InvalidDataException($"Invalid FFVII sound sequence at line {lineNumber}.");
                        }
                    }
                    continue;
                }
                if (ambient && double.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double seconds) && seconds is >= 0 and <= 60)
                {
                    if (property == "fade_in" && fadeIn is null)
                    {
                        fadeIn = seconds;
                        continue;
                    }
                    if (property == "fade_out" && fadeOut is null)
                    {
                        fadeOut = seconds;
                        continue;
                    }
                }
            }
            throw new NotSupportedException($"Unsupported FFVII sound configuration at line {lineNumber}.");
        }
        Finish();
        return result;
    }

    private static bool ValidName(string name) => name.Length is > 0 and <= 64 && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    public Ff7ExternalSound? Select(Ff7Installation installation, string key)
    {
        string name = key;
        if (rules.TryGetValue(key, out Rule? rule))
        {
            int index = cursors.GetValueOrDefault(key);
            name = rule.Names[index];
            cursors[key] = (index + 1) % rule.Names.Length;
        }
        return installation.ExternalSoundPath(name, ambient) is { } path ? new(name, path, rule?.FadeIn ?? 0, rule?.FadeOut ?? 0) : null;
    }

    public Ff7ExternalSound? SelectFieldSound(Ff7Installation installation, string field, int triangle, int id)
    {
        return Select(installation, $"{field}_{triangle}_{id}") ?? Select(installation, $"{field}_{id}") ?? Select(installation, id.ToString(CultureInfo.InvariantCulture));
    }

    public Ff7ExternalSound? SelectWorldStep(Ff7Installation installation, int model, int terrain)
    {
        return Select(installation, $"wm_footsteps_{model}_{terrain}_159") ?? Select(installation, $"wm_footsteps_{terrain}_159");
    }
}
