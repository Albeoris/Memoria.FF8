using Albeoris.Games.FF8.FlArchives;
using Albeoris.Games.FF8.FlArchives.Abstractions;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets.Remastered;

/// <summary>Owns release-specific storage, localization and replacement selection.</summary>
public sealed partial class RemasteredGameDataSource : IResourceSource, IResourcePrefixSource, IGameArchiveSource, IGameFileSource, IGameArchiveMetadata, IFieldModelSource, IBattleModelSource, ITextureReplacementResolver, INativeWorldStaticTextureSource
{
    private readonly string gameDirectory;
    private readonly string language;
    private readonly object archiveGate = new();
    private readonly ZzzArchive main;
    private readonly ZzzArchive other;
    private readonly GameArchiveCache archives = new(repairRelocatedFieldColors: true);
    private readonly Dictionary<ResourceKey, ResourceContent?> catalog = [];
    private readonly Dictionary<string, string> files = new(StringComparer.OrdinalIgnoreCase);
    private readonly string cacheDirectory = Path.Combine(Path.GetTempPath(), "Memoria.FF8.Resources", Guid.NewGuid().ToString("N"));
    private bool disposed;
    private long mountVersion;

    private readonly bool requireLocalizedArchives;

    public RemasteredGameDataSource(string gameDirectory, string language = "en")
        : this(gameDirectory, language, requireLocalizedArchives: false)
    {
    }

    internal RemasteredGameDataSource(string gameDirectory, string language, bool requireLocalizedArchives)
    {
        if (language is not ("en" or "fr" or "de" or "es" or "it" or "ja"))
        {
            throw new ArgumentException("Unsupported resource language.", nameof(language));
        }
        this.requireLocalizedArchives = requireLocalizedArchives;
        this.gameDirectory = Path.GetFullPath(gameDirectory);
        this.language = language == "ja" ? "jp" : language;
        Descriptor = new("remastered", GameDataEdition.Remastered, ["classic-world-texl", "classic-world-road-region", "classic-world-water-region", "demaster-world-wmset-cloud", "demaster-world-static-sheet", "classic-field-tile", "classic-model", "classic-battle", "demaster-card-artwork", RemasteredArtworkPaths.Layout, "native-battle-stage-page", "native-battle-model-sheet", "native-battle-body-sheet", "native-field-model-sheet", "native-field-background-page", "classic-ffnx", "demaster-content-upload", "native-battle-gf-atlas"], this.language);
        main = new ZzzArchive(Path.Combine(this.gameDirectory, "main.zzz"));
        try
        {
            other = new ZzzArchive(Path.Combine(this.gameDirectory, "other.zzz"));
        }
        catch
        {
            main.Dispose();
            throw;
        }
    }

    public ResourceSourceDescriptor Descriptor { get; }

    public IFlArchive OpenArchive(string family)
    {
        lock (archiveGate)
        {
            return OpenArchiveCore(family);
        }
    }

    private IFlArchive OpenArchiveCore(string family)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        string name = new ResourceKey(family).Path;
        if (name.Contains('/'))
        {
            throw new ArgumentException("An archive family must be a single logical name.", nameof(family));
        }
        string localized = $"data/lang-{language}/{name}";
        string shared = $"data/{name}";
        string stem = Contains(localized + ".fl") || requireLocalizedArchives && name is ("main" or "menu" or "battle") ? localized : shared;
        return OpenTriplet(stem);
    }

    private IFlArchive OpenTriplet(string stem) => OpenTriplet(stem, Open);

    private static IFlArchive OpenTriplet(string stem, Func<string, Stream> open)
    {
        Stream? listing = null;
        Stream? metrics = null;
        Stream? content = null;
        try
        {
            listing = open(stem + ".fl");
            metrics = open(stem + ".fi");
            content = open(stem + ".fs");
            return FlArchive.Open(listing, metrics, content, false, FlArchiveRepresentation.Files);
        }
        catch
        {
            listing?.Dispose();
            metrics?.Dispose();
            content?.Dispose();
            throw;
        }
    }

    public ResourceContent? Find(ResourceKey key)
    {
        lock (archiveGate)
        {
            return FindCached(key);
        }
    }

    private ResourceContent? FindCached(ResourceKey key)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (catalog.TryGetValue(key, out ResourceContent? cached))
        {
            return cached;
        }
        ResourceContent? result = FindCore(key);
        catalog.Add(key, result);
        return result;
    }

    private ResourceContent? FindCore(ResourceKey key)
    {
        if (FindNamedTable(key) is { } table)
        {
            return table;
        }
        string[] parts = key.Path.Split('/');
        if (parts.Length < 2)
        {
            return null;
        }
        if (parts[0] == "magic" && parts.Length == 2 && Contains("data/exe_dat/" + parts[1]))
        {
            return Content(key, "data/exe_dat/" + parts[1]);
        }
        if (parts[0] == "files")
        {
            string file = "data/" + string.Join('/', parts.Skip(1));
            return Contains(file) ? Content(key, file) : null;
        }
        string archivePath = key.Path[..key.Path.LastIndexOf('/')];
        string basename = parts[^1];
        string extension = Path.GetExtension(basename);
        if (FindMemberPath(archivePath, basename) is null)
        {
            return null;
        }
        string origin = IsTextureAuthoringSource ? $"{Descriptor.Id}:{key}" : ArchiveOrigin(parts[0], key);
        long version = mountVersion;
        return new ResourceContent(key, extension.TrimStart('.'), version + 1, origin, () => OpenEntrySnapshot(archivePath, basename, version));
    }

    private IFlArchive? OpenMountedArchive(string family)
    {
        return Contains($"data/lang-{language}/{family}.fl") || Contains($"data/{family}.fl") ? OpenArchiveCore(family) : null;
    }

    private IFlArchiveEntry? FindArchiveEntry(string archivePath, string basename, bool localize)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (archives.Get(archivePath, OpenMountedArchive, IsTextureAuthoringSource) is not { } archive)
        {
            return null;
        }
        bool field = archivePath == "field" || archivePath.StartsWith("field/", StringComparison.Ordinal);
        return localize && field ? FindLocalizedFieldEntry(archive, basename) : GameArchiveCache.FindEntry(archive, basename);
    }

    public ResourcePrefix? ReadPrefix(ResourceKey key, int maximumBytes)
    {
        lock (archiveGate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegative(maximumBytes);
            return archives.ReadFieldPrefix(key.Path.Split('/'), maximumBytes, OpenMountedArchive, FindLocalizedFieldEntry);
        }
    }

    private IFlArchiveEntry? FindLocalizedFieldEntry(IFlArchive archive, string basename)
    {
        string extension = Path.GetExtension(basename);
        if (extension is ".jsm" or ".msd" or ".map" or ".mim" || language == "jp" && extension == ".inf")
        {
            string localized = Path.GetFileNameWithoutExtension(basename) + "_" + language + extension;
            if (GameArchiveCache.FindEntry(archive, localized) is { } translated)
            {
                return translated;
            }
            if (extension is ".jsm" or ".msd")
            {
                return null;
            }
        }
        return GameArchiveCache.FindEntry(archive, basename);
    }

    string? IGameArchiveMetadata.FindMemberPath(string archivePath, string basename)
    {
        lock (archiveGate)
        {
            return FindMemberPath(archivePath, basename);
        }
    }

    private string? FindMemberPath(string archivePath, string basename)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (IsFieldMemberArchive(archivePath))
        {
            return archives.FindFieldMemberPath((archivePath + "/" + basename).Split('/'), IsTextureAuthoringSource, OpenMountedArchive, FindLocalizedFieldEntry);
        }
        return FindArchiveEntry(archivePath, basename, localize: true)?.RelativePath;
    }

    private static bool IsFieldMemberArchive(string archivePath) => archivePath == "field" || archivePath.StartsWith("field/", StringComparison.Ordinal) && !archivePath.AsSpan(6).Contains('/');

    IReadOnlyList<string> IGameArchiveMetadata.ListMemberPaths(string archivePath)
    {
        lock (archiveGate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            IFlArchive archive = archives.Get(archivePath, OpenMountedArchive, IsTextureAuthoringSource) ?? throw new FileNotFoundException($"Archive '{archivePath}' is unavailable.");
            return archive.Entries.Select(entry => entry.RelativePath).ToArray();
        }
    }

    private Stream OpenEntrySnapshot(string archivePath, string basename, long version)
    {
        lock (archiveGate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (version != mountVersion)
            {
                throw new IOException($"The mounted source for '{archivePath}/{basename}' changed. Resolve the resource again.");
            }
            if (IsFieldMemberArchive(archivePath))
            {
                return archives.OpenFieldSnapshot((archivePath + "/" + basename).Split('/'), IsTextureAuthoringSource, OpenMountedArchive, FindLocalizedFieldEntry) ?? throw new FileNotFoundException($"Archive resource '{archivePath}/{basename}' is unavailable.");
            }
            IFlArchiveEntry entry = FindArchiveEntry(archivePath, basename, localize: true) ?? throw new FileNotFoundException($"Archive resource '{archivePath}/{basename}' is unavailable.");
            return GameArchiveCache.OpenSnapshot(entry, IsTextureAuthoringSource);
        }
    }

    private ResourceContent Content(ResourceKey key, string path)
    {
        ExternalFile file = FindExternalFile(path) ?? throw new FileNotFoundException($"Mounted resource '{path}' is unavailable.");
        return new ResourceContent(key, Path.GetExtension(path).TrimStart('.'), file.Revision, file.Origin, file.OpenRead);
    }

    private bool Contains(string path) => FindExternalFile(path) is not null;

    private Stream Open(string path)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return (FindExternalFile(path) ?? throw new FileNotFoundException($"Mounted resource '{path}' is unavailable.")).OpenRead();
    }

    private ExternalFile? FindStockFile(string path)
    {
        ZzzArchiveEntry? first = main.Find(path);
        ZzzArchiveEntry? second = other.Find(path);
        if (first is not null && second is not null)
        {
            throw new InvalidDataException($"Ambiguous mounted resource '{path}'.");
        }
        if (first is not null)
        {
            return new(first.Length, 1, $"main.zzz:{path}", () => main.Open(first));
        }
        return second is null ? null : new(second.Length, 1, $"other.zzz:{path}", () => other.Open(second));
    }

    private static byte[] Read(Stream stream)
    {
        using MemoryStream result = new();
        stream.CopyTo(result);
        return result.ToArray();
    }

    public string ResolveFile(string relativeDataPath)
    {
        lock (archiveGate)
        {
            return ResolveFileCore(relativeDataPath);
        }
    }

    public bool FileExists(string relativeDataPath)
    {
        lock (archiveGate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return FindDataFile(new ResourceKey(relativeDataPath).Path, out _) is not null;
        }
    }

    public ResourceContent? FindVorbisMusic(string relativeDataPath)
    {
        lock (archiveGate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            string relative = new ResourceKey(relativeDataPath).Path;
            if (!relative.StartsWith("music/", StringComparison.Ordinal) || FindDataFile(relative, out string path) is not { } file || Path.GetExtension(path) != ".ogg")
            {
                return null;
            }
            return new ResourceContent(new ResourceKey(path), "ogg", file.Revision, file.Origin, file.OpenRead);
        }
    }

    private string ResolveFileCore(string relativeDataPath)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        string relative = new ResourceKey(relativeDataPath).Path;
        if (files.TryGetValue(relative, out string? cached))
        {
            return cached;
        }
        ExternalFile file = FindDataFile(relative, out string path) ?? throw new FileNotFoundException($"Data resource '{relative}' is unavailable.");
        if (file.PhysicalPath is { } physicalPath && OperatingSystem.IsWindows())
        {
            using Stream check = file.OpenRead();
            return physicalPath;
        }
        Directory.CreateDirectory(cacheDirectory);
        string target = Path.Combine(cacheDirectory, Guid.NewGuid().ToString("N") + Path.GetExtension(path));
        using (Stream source = file.OpenRead())
        using (FileStream destination = new(target, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            source.CopyTo(destination);
        }
        files.Add(relative, target);
        return target;
    }

    private ExternalFile? FindDataFile(string relative, out string path)
    {
        string mountedRelative = relative;
        if (relative.StartsWith("music/dmusic/", StringComparison.Ordinal) && Path.GetExtension(relative) == ".sgt")
        {
            mountedRelative = "music/dmusic/ogg/" + Path.GetFileNameWithoutExtension(relative) + ".ogg";
        }
        else if (relative == "music/eyes_on_me.wav")
        {
            mountedRelative = "music/dmusic/ogg/eyes_on_me.ogg";
        }
        path = $"data/lang-{language}/{mountedRelative}";
        if (FindExternalFile(path) is { } localized)
        {
            return localized;
        }
        path = "data/" + mountedRelative;
        return FindExternalFile(path);
    }

    public void Dispose()
    {
        lock (archiveGate)
        {
            DisposeCore();
        }
    }

    private void DisposeCore()
    {
        if (disposed)
        {
            return;
        }
        disposed = true;
        ClearMountedCaches();
        DisposeLooseFiles(looseData);
        main.Dispose();
        other.Dispose();
    }

    private void ClearMountedCaches()
    {
        mountVersion++;
        archives.Clear();
        catalog.Clear();
        artworkImages.Clear();
        modelSheets.Clear();
        ClearStockGfAtlases();
        iconAtlases.Clear();
        files.Clear();
        if (Directory.Exists(cacheDirectory))
        {
            Directory.Delete(cacheDirectory, true);
        }
    }
}
