using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

/// <summary>Original movie identity and optional native camera member; video and PCM decoding belong to the presentation backend.</summary>
public sealed record Ff7MovieResources(string Path, IReadOnlyList<PcMovieCamera>? Cameras)
{
    public bool IsVideoReplacement { get; init; }
    public string? ExternalAudioPath { get; init; }
    public string? ExternalVoicePath { get; init; }

    /// <summary>Startup films are addressed by filename and have no field camera or script timeline.</summary>
    public static Ff7MovieResources? FindOpeningMovie(Ff7Installation installation, string name)
    {
        if (name is not ("eidoslogo" or "sqlogo" or "explode"))
        {
            throw new ArgumentOutOfRangeException(nameof(name));
        }
        string? selected = installation.Replacement($"movies/{name}.avi");
        string path = selected ?? ResolveOriginalPath(installation, name + ".avi");
        if (selected is null && !File.Exists(path))
        {
            string? directory = System.IO.Path.GetDirectoryName(path);
            if (!Directory.Exists(directory))
            {
                return null;
            }
            string? original = Directory.EnumerateFiles(directory, name + ".avi", new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive }).SingleOrDefault();
            if (original is null)
            {
                return null;
            }
            path = original;
        }
        return SelectMovie(installation, name, path, selected is not null, null);
    }

    public static Ff7MovieResources Load(Ff7Installation installation, int movieId, Ff7PcExecutableData? native = null, int disc = 1)
    {
        ArgumentNullException.ThrowIfNull(installation);
        native ??= Ff7PcExecutableData.Load(installation);
        (string name, string? cameraName) = native.ReadMovie(movieId, disc);
        string? video = installation.Replacement($"movies/{name}");
        string stem = System.IO.Path.GetFileNameWithoutExtension(name);
        string path = video ?? ResolveOriginalPath(installation, name);
        if (cameraName is null)
        {
            return SelectMovie(installation, stem, path, video is not null, null);
        }
        using LgpArchive archive = installation.OpenArchive(Ff7ResourceRole.MovieCameraArchive);
        IReadOnlyList<LgpEntry> members = archive.Find(cameraName);
        IReadOnlyList<PcMovieCamera>? cameras = members.Count switch
        {
            0 => null,
            1 => PcMovieCameras.Read(archive.ReadEntry(members[0])),
            _ => throw new InvalidDataException("The FFVII movie identity has ambiguous native camera members.")
        };
        if (cameras is { Count: > 0 } && installation.HasArchiveReplacements(Ff7ResourceRole.MovieCameraArchive))
        {
            using Stream? original = installation.OpenOriginal("moviecam/" + cameraName);
            if (original is not null && original.Length > 0 && original.Length < cameras.Count * 40L)
            {
                byte[] bytes = new byte[original.Length];
                original.ReadExactly(bytes);
                cameras = SelectLogicalCameras(cameras, PcMovieCameras.Read(bytes));
            }
        }
        return SelectMovie(installation, stem, path, video is not null, cameras);
    }

    private static Ff7MovieResources SelectMovie(Ff7Installation installation, string stem, string path, bool replacement, IReadOnlyList<PcMovieCamera>? cameras)
    {
        return new(path, cameras)
        {
            IsVideoReplacement = replacement,
            ExternalAudioPath = installation.Replacement($"movies/{stem}.ogg"),
            ExternalVoicePath = installation.Replacement($"movies/{stem}_va.ogg")
        };
    }

    // Some video packs insert camera samples between the original records. Both the scene and the field VM
    // index cameras by logical frame, including after a save is loaded. Only reduce a proven interpolation.
    private static IReadOnlyList<PcMovieCamera> SelectLogicalCameras(IReadOnlyList<PcMovieCamera> selected, IReadOnlyList<PcMovieCamera> original)
    {
        if (original.Count == 0 || selected.Count % original.Count != 0)
        {
            return selected;
        }
        int stride = selected.Count / original.Count;
        for (int frame = 0; frame < original.Count; frame++)
        {
            if (selected[frame * stride] != original[frame])
            {
                return selected;
            }
        }
        return original;
    }

    internal static string ResolveOriginalPath(Ff7Installation installation, string name)
    {
        string localized = System.IO.Path.Combine(installation.DataDirectory, $"lang-{installation.Language}", "movies", name);
        return File.Exists(localized) ? localized : System.IO.Path.Combine(installation.GetRequired(Ff7ResourceRole.Movies).Path, name);
    }
}
