using System.Buffers.Binary;
using System.Collections.Immutable;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

/// <summary>A monochrome frame whose rows use bit zero for the leftmost pixel.</summary>
public readonly record struct ChocoboWorldBitmap(int Width, int Height, ImmutableArray<uint> Rows)
{
    internal ImmutableArray<ChocoboWorldTile> Tiles { get; init; }
}

internal readonly record struct ChocoboWorldTile(int X, int Y, ulong Ink, ulong Clear);

public enum ChocoboWorldMusic
{
    Travel,
    Battle,
    Victory
}

/// <summary>Read-only snapshots of selected presentation resources.</summary>
public sealed partial class ChocoboWorldPresentationAssets
{
    private readonly ImmutableDictionary<int, ChocoboWorldBitmap> frames;
    private readonly ImmutableDictionary<int, ImmutableArray<byte>> waves;
    private ImmutableHashSet<int> WaveReplacements { get; init; } = [];
    private ImmutableDictionary<ResourceKey, ResourceContent> MusicReplacements { get; init; } = ImmutableDictionary<ResourceKey, ResourceContent>.Empty;
    internal ImmutableDictionary<ChocoboWorldMusic, ImmutableArray<byte>> MusicStreams { get; init; } = ImmutableDictionary<ChocoboWorldMusic, ImmutableArray<byte>>.Empty;

    internal ChocoboWorldPresentationAssets(ImmutableDictionary<int, ChocoboWorldBitmap> frames, ImmutableDictionary<int, ImmutableArray<byte>> waves)
    {
        this.frames = frames;
        this.waves = waves;
    }

    public bool TryGetFrame(int id, out ChocoboWorldBitmap frame) => frames.TryGetValue(id, out frame);
    public bool TryGetWave(int id, out ImmutableArray<byte> wave) => waves.TryGetValue(id, out wave);
    public bool TryGetWaveReplacement(int id, out ImmutableArray<byte> wave)
    {
        wave = default;
        return WaveReplacements.Contains(id) && waves.TryGetValue(id, out wave);
    }

    public bool TryGetMusicStream(ChocoboWorldMusic track, out ImmutableArray<byte> stream) => MusicStreams.TryGetValue(track, out stream);

    public ResourceContent? FindMusicReplacement(ChocoboWorldMusic track)
    {
        ResourceKey? key = track switch
        {
            ChocoboWorldMusic.Travel => ChocoboWorldPresentationResource.TravelMusicKey,
            ChocoboWorldMusic.Battle => ChocoboWorldPresentationResource.BattleMusicKey,
            ChocoboWorldMusic.Victory => null,
            _ => throw new ArgumentOutOfRangeException(nameof(track))
        };
        return key is { } address ? MusicReplacements.GetValueOrDefault(address) : null;
    }

    internal static ChocoboWorldPresentationAssets? Overlay(ChocoboWorldPresentationAssets? original, IEnumerable<EncodedResource> selected)
    {
        var frames = (original?.frames ?? ImmutableDictionary<int, ChocoboWorldBitmap>.Empty).ToBuilder();
        var waves = (original?.waves ?? ImmutableDictionary<int, ImmutableArray<byte>>.Empty).ToBuilder();
        var waveReplacements = (original?.WaveReplacements ?? ImmutableHashSet<int>.Empty).ToBuilder();
        var musicReplacements = (original?.MusicReplacements ?? ImmutableDictionary<ResourceKey, ResourceContent>.Empty).ToBuilder();
        foreach (EncodedResource resource in selected)
        {
            if (ChocoboWorldPresentationResource.TryFrameId(resource.Key, out int frameId))
            {
                byte[] bytes = ReadResource(resource, ChocoboWorldPresentationResource.FrameBytes);
                ImmutableArray<uint>.Builder rows = ImmutableArray.CreateBuilder<uint>(ChocoboWorldPresentationResource.FrameSize);
                for (int row = 0; row < ChocoboWorldPresentationResource.FrameSize; row++)
                {
                    rows.Add(BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(row * sizeof(uint))));
                }
                frames[frameId] = new(ChocoboWorldPresentationResource.FrameSize, ChocoboWorldPresentationResource.FrameSize, rows.MoveToImmutable());
            }
            else if (ChocoboWorldPresentationResource.TryWaveId(resource.Key, out int waveId))
            {
                byte[] bytes = ReadResource(resource, ChocoboWorldPresentationResource.MaximumWaveBytes);
                waves[waveId] = ImmutableArray.CreateRange(bytes);
                waveReplacements.Add(waveId);
            }
            else if (ChocoboWorldPresentationResource.IsMusic(resource.Key))
            {
                musicReplacements[resource.Key] = resource.Content;
            }
        }
        var musicStreams = original?.MusicStreams ?? ImmutableDictionary<ChocoboWorldMusic, ImmutableArray<byte>>.Empty;
        if (frames.Count == 0 && waves.Count == 0 && musicStreams.IsEmpty && musicReplacements.Count == 0)
        {
            return null;
        }
        return new(frames.ToImmutable(), waves.ToImmutable())
        {
            MusicStreams = musicStreams,
            MusicReplacements = musicReplacements.ToImmutable(),
            WaveReplacements = waveReplacements.ToImmutable(),
            DisplayData = original?.DisplayData,
            CompanionDirectory = original?.CompanionDirectory
        };
    }

    private static byte[] ReadResource(EncodedResource resource, int maximumBytes)
    {
        using Stream input = resource.Content.OpenRead();
        if (!input.CanSeek || input.Length > maximumBytes)
        {
            throw new InvalidDataException($"Invalid Chocobo World resource {resource.Content.Provenance}.");
        }
        byte[] bytes = new byte[(int)input.Length];
        input.ReadExactly(bytes);
        ChocoboWorldPresentationResource.Validate(resource.Key, bytes);
        return bytes;
    }
}

public sealed partial class GameAssets
{
    private const string ChocoboWorldExecutableVariable = "MEMORIA_FF8_CHOCOBO_WORLD_EXE";

    public static ChocoboPresentationText? ChocoboWorldRequirementText(string gameDirectory)
    {
        return ChocoboWorldRequirementText(gameDirectory, Environment.GetEnvironmentVariable(ChocoboWorldExecutableVariable));
    }

    internal static ChocoboPresentationText? ChocoboWorldRequirementText(string gameDirectory, string? configuredExecutable)
    {
        string? executable = FindChocoboWorldExecutable(gameDirectory, configuredExecutable);
        if (File.Exists(Path.Combine(gameDirectory, "main.zzz")))
        {
            return FindChocoboWorldInstrumentBank(Path.GetDirectoryName(executable)) is null ? ChocoboText.Create("chocobo.journey.required-files") : null;
        }
        return executable is null ? ChocoboText.Create("chocobo.journey.required-companion") : null;
    }

    internal static string? FindChocoboWorldInstrumentBank(string? companionDirectory)
    {
        if (companionDirectory is null)
        {
            return null;
        }
        string bank = Path.Combine(companionDirectory, "Data", "Music", "dmusic", "FF8.dls");
        return File.Exists(bank) ? bank : null;
    }

    /// <summary>Finds the recognized companion executable beside the game, at the configured path, or in a sibling Classic installation.</summary>
    public static string? FindChocoboWorldExecutable(string gameDirectory)
    {
        return FindChocoboWorldExecutable(gameDirectory, Environment.GetEnvironmentVariable(ChocoboWorldExecutableVariable));
    }

    internal static string? FindChocoboWorldExecutable(string gameDirectory, string? configuredExecutable)
    {
        return SelectCompanionExecutable(gameDirectory, configuredExecutable, executable =>
            NativeChocoboWorldPresentationReader.TryReadRecognizedExecutable(executable) is null ? null : executable);
    }

    /// <summary>Resolves published presentation replacements and any recognized game installation resources.</summary>
    public ChocoboWorldPresentationAssets? ReadChocoboWorldPresentationAssets()
    {
        return ReadChocoboWorldPresentationAssets(Environment.GetEnvironmentVariable(ChocoboWorldExecutableVariable));
    }

    internal ChocoboWorldPresentationAssets? ReadChocoboWorldPresentationAssets(string? configuredExecutable)
    {
        ChocoboWorldPresentationAssets? original = SelectCompanionExecutable(GameDirectory, configuredExecutable, NativeChocoboWorldPresentationReader.TryRead);
        return ChocoboWorldPresentationAssets.Overlay(original, resources.CaptureEncodedResources());
    }

    private static T? SelectCompanionExecutable<T>(string directory, string? configuredExecutable, Func<string, T?> read) where T : class
    {
        string gameDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        const string filename = "Chocobo_EN.exe";
        string local = Path.Combine(gameDirectory, filename);
        string? common = Directory.GetParent(gameDirectory)?.FullName;
        string? sibling = common is null ? null : Path.Combine(common, "FINAL FANTASY VIII", filename);
        StringComparer comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        foreach (string? candidate in new[] { local, configuredExecutable, sibling }.Distinct(comparer))
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                continue;
            }
            string executable;
            try
            {
                executable = Path.GetFullPath(candidate);
            }
            catch (Exception exception) when (exception is ArgumentException or IOException or NotSupportedException)
            {
                continue;
            }
            try
            {
                if (read(executable) is { } selected)
                {
                    return selected;
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A missing or unreadable optional installation does not preclude the next candidate.
            }
        }
        return null;
    }
}
