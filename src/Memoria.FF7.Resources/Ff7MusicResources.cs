using System.Globalization;
using System.Text;

namespace Memoria.FF7.Resources;

public static class Ff7MusicResources
{
    public static bool HasMainMenuTrack(Ff7Installation installation) => installation.HasReplacement("music/main_menu");

    public static byte[] ReadPsfBios(Ff7Installation installation)
    {
        string path = installation.Replacement("music/hebios.bin") ?? throw new InvalidDataException("A PSF track requires the selected BIOS.");
        using Stream stream = File.OpenRead(path);
        return ReadBounded(stream, 524288);
    }

    public static byte[] ReadPsfLibrary(Ff7Installation installation, string dependency)
    {
        string path = installation.Replacement(LibraryPath(dependency)) ?? throw new InvalidDataException($"Missing FFVII PSF library: {dependency}.");
        using Stream stream = File.OpenRead(path);
        return ReadPsfBytes(stream);
    }

    public static string LibraryPath(string dependency)
    {
        if (!dependency.EndsWith(".psflib", StringComparison.OrdinalIgnoreCase) || dependency.Length <= ".psflib".Length || dependency.AsSpan().ContainsAny("/\\:*?\"<>|") || dependency.Any(char.IsControl))
        {
            throw new InvalidDataException("FFVII PSF libraries must be siblings of the selected track.");
        }
        return "music/psf/" + dependency.ToLowerInvariant();
    }

    public static byte[] ReadPsfBytes(Stream stream) => ReadBounded(stream, 16 * 1024 * 1024);

    private static byte[] ReadBounded(Stream stream, int maximum)
    {
        using MemoryStream data = new();
        byte[] buffer = new byte[8192];
        int read;
        while ((read = stream.Read(buffer)) > 0)
        {
            if (data.Length + read > maximum)
            {
                throw new InvalidDataException("FFVII music input exceeds its supported size.");
            }
            data.Write(buffer, 0, read);
        }
        return data.ToArray();
    }

    public static double ReadRelativeSpeed(Ff7Installation installation, string track)
    {
        if (installation.Replacement("music/psf/config.toml") is not { } config)
        {
            return 1;
        }
        using Stream stream = File.OpenRead(config);
        return ReadRelativeSpeeds(stream).GetValueOrDefault(track, 1);
    }

    public static IReadOnlyDictionary<string, double> ReadRelativeSpeeds(Stream stream)
    {
        Dictionary<string, double> speeds = new(StringComparer.OrdinalIgnoreCase);
        string? track = null;
        using StringReader input = new(new UTF8Encoding(false, true).GetString(ReadBounded(stream, 65536)).TrimStart('\uFEFF'));
        while (input.ReadLine() is { } raw)
        {
            string line = raw.Split('#', 2)[0].Trim();
            if (line.Length == 0)
            {
                continue;
            }
            if (line.StartsWith('[') && line.EndsWith(']') && line.Length > 2 && line[1..^1].All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
            {
                track = line[1..^1];
                continue;
            }
            if (track is null || line.Split('=', StringSplitOptions.TrimEntries) is not ["relative_speed", string value]
                || !double.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double speed)
                || !double.IsFinite(speed) || speed is <= 0 or > 16 || !speeds.TryAdd(track, speed))
            {
                throw new NotSupportedException("FFVII PSF configuration supports one positive relative_speed per track.");
            }
        }
        return speeds;
    }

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
