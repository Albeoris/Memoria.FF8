namespace Memoria.FF7.Resources;

public static class Ff7MusicResources
{
    public static IReadOnlyList<string> AvailableTitleTracks(Ff7Installation installation, IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(installation);
        ArgumentNullException.ThrowIfNull(names);
        string directory = installation.GetRequired(Ff7ResourceRole.Music).Path;
        return names.Select(name => name.ToLowerInvariant()).Distinct(StringComparer.Ordinal).Where(name => installation.HasReplacement($"music/{name}") || File.Exists(Path.Combine(directory, name + ".ogg"))).ToArray();
    }

    public static string ResolvePath(Ff7Installation installation, string name)
    {
        ArgumentNullException.ThrowIfNull(installation);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        string stem = name.ToLowerInvariant();
        if (stem != Path.GetFileName(stem) || stem.Contains('.') || stem.Contains('\\'))
        {
            throw new InvalidDataException("FFVII music requires a native catalog file stem.");
        }
        return installation.Replacement($"music/{stem}") ?? ResolveOriginalPath(installation, stem);
    }

    internal static string ResolveOriginalPath(Ff7Installation installation, string stem)
    {
        string ogg = Path.Combine(installation.GetRequired(Ff7ResourceRole.Music).Path, stem + ".ogg");
        if (File.Exists(ogg))
        {
            return ogg;
        }
        string waveDirectory = Path.Combine(installation.DataDirectory, "music");
        string catalog = Path.Combine(waveDirectory, "music.idx");
        string wave = Path.Combine(waveDirectory, stem + ".wav");
        if (File.Exists(wave) && File.Exists(catalog) && File.ReadLines(catalog).Any(entry => entry.Trim().Equals(stem, StringComparison.OrdinalIgnoreCase)))
        {
            return wave;
        }
        return ogg;
    }
}
