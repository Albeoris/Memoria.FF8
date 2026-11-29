using Albeoris.Games.FF8.FlArchives;
using Albeoris.Games.FF8.FlArchives.Abstractions;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets.Remastered;

/// <summary>Owns release-specific storage, localization and replacement selection.</summary>
public sealed partial class RemasteredGameDataSource : IResourceSource, IGameArchiveSource, IGameFileSource, IFieldModelSource, IBattleModelSource, ITextureReplacementResolver, INativeWorldStaticTextureSource
{
    private readonly string gameDirectory;
    private readonly string language;
    private readonly object archiveGate = new();
    private readonly ZzzArchive main;
    private readonly ZzzArchive other;
    private readonly Dictionary<string, IFlArchive> archives = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<ResourceKey, ResourceContent?> catalog = [];
    private readonly Dictionary<string, string> files = new(StringComparer.OrdinalIgnoreCase);
    private readonly string cacheDirectory = Path.Combine(Path.GetTempPath(), "Memoria.FF8.Resources", Guid.NewGuid().ToString("N"));
    private bool disposed;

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

    private IFlArchive OpenTriplet(string stem)
    {
        Stream? listing = null;
        Stream? metrics = null;
        Stream? content = null;
        try
        {
            listing = Open(stem + ".fl");
            metrics = Open(stem + ".fi");
            content = Open(stem + ".fs");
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

    private ResourceContent? FindCore(ResourceKey key, bool authoringSnapshot = false)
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
        string family = parts[0];
        if (!archives.TryGetValue(family, out IFlArchive? archive))
        {
            if (!Contains($"data/lang-{language}/{family}.fl") && !Contains($"data/{family}.fl"))
            {
                return null;
            }
            archive = OpenArchive(family);
            archives.Add(family, archive);
        }
        for (int level = 1; level < parts.Length - 1; level++)
        {
            string nestedKey = string.Join('/', parts.Take(level + 1));
            if (!archives.TryGetValue(nestedKey, out IFlArchive? nested))
            {
                IFlArchiveEntry? fl = Entry(archive, parts[level] + ".fl");
                IFlArchiveEntry? fi = Entry(archive, parts[level] + ".fi");
                IFlArchiveEntry? fs = Entry(archive, parts[level] + ".fs");
                if (fl is null || fi is null || fs is null)
                {
                    return null;
                }
                if (IsTextureAuthoringSource && fs.Size > 256L * 1024 * 1024)
                {
                    throw new InvalidDataException("The nested authoring archive exceeds the 256 MiB source-unit limit.");
                }
                byte[] nestedListing = Read(fl);
                byte[] nestedMetrics = Read(fi);
                byte[] nestedContent = Read(fs);
                nested = FlArchive.Open(new MemoryStream(nestedListing, false), new MemoryStream(nestedMetrics, false), new MemoryStream(nestedContent, false), false, FlArchiveRepresentation.Files);
                archives.Add(nestedKey, nested);
                RememberTextureAuthoringArchive(nestedKey, nestedListing.LongLength + nestedMetrics.LongLength + nestedContent.LongLength);
            }
            archive = nested;
        }
        string basename = parts[^1];
        string extension = Path.GetExtension(basename);
        if (family == "field" && (extension is ".jsm" or ".msd" or ".map" or ".mim" || language == "jp" && extension == ".inf"))
        {
            string localized = Path.GetFileNameWithoutExtension(basename) + "_" + language + extension;
            if (Entry(archive, localized) is { } translated)
            {
                return IsTextureAuthoringSource && !authoringSnapshot ? TextureAuthoringContent(key, extension.TrimStart('.')) : new ResourceContent(key, extension.TrimStart('.'), 1, ArchiveOrigin(family, key), () => OpenEntrySnapshot(translated));
            }
            if (extension is ".jsm" or ".msd")
            {
                return null;
            }
        }
        IFlArchiveEntry? entry = Entry(archive, basename);
        return entry is null ? null : IsTextureAuthoringSource && !authoringSnapshot ? TextureAuthoringContent(key, Path.GetExtension(parts[^1]).TrimStart('.')) : new ResourceContent(key, Path.GetExtension(parts[^1]).TrimStart('.'), 1, ArchiveOrigin(family, key), () => OpenEntrySnapshot(entry));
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

    private static IFlArchiveEntry? Entry(IFlArchive archive, string basename)
    {
        IFlArchiveEntry[] matches = archive.Entries.Where(entry => entry.RelativePath.Replace('\\', '/').Split('/')[^1].Equals(basename, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matches.Length > 1)
        {
            throw new InvalidDataException($"Ambiguous archive resource '{basename}'.");
        }
        return matches.SingleOrDefault();
    }

    private static byte[] Read(IFlArchiveEntry entry)
    {
        using Stream stream = entry.OpenForRead();
        return Read(stream);
    }

    private Stream OpenEntrySnapshot(IFlArchiveEntry entry)
    {
        lock (archiveGate)
        {
            if (IsTextureAuthoringSource)
            {
                return TextureAuthoringSnapshots.Read(entry);
            }
            ObjectDisposedException.ThrowIf(disposed, this);
            return new MemoryStream(Read(entry), false);
        }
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

    private string ResolveFileCore(string relativeDataPath)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        string relative = new ResourceKey(relativeDataPath).Path;
        if (files.TryGetValue(relative, out string? cached))
        {
            return cached;
        }
        string mountedRelative = relative;
        if (relative.StartsWith("music/dmusic/", StringComparison.OrdinalIgnoreCase) && Path.GetExtension(relative).Equals(".sgt", StringComparison.OrdinalIgnoreCase))
        {
            mountedRelative = "music/dmusic/ogg/" + Path.GetFileNameWithoutExtension(relative) + ".ogg";
        }
        else if (relative.Equals("music/eyes_on_me.wav", StringComparison.OrdinalIgnoreCase))
        {
            mountedRelative = "music/dmusic/ogg/eyes_on_me.ogg";
        }
        string localized = $"data/lang-{language}/{mountedRelative}";
        string path = Contains(localized) ? localized : "data/" + mountedRelative;
        ExternalFile file = FindExternalFile(path) ?? throw new FileNotFoundException($"Data resource '{relative}' is unavailable.");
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
        foreach (IFlArchive archive in archives.Values.Reverse())
        {
            archive.Dispose();
        }
        archives.Clear();
        catalog.Clear();
        artworkImages.Clear();
        fieldModelSheets.Clear();
        iconAtlases.Clear();
        files.Clear();
        if (Directory.Exists(cacheDirectory))
        {
            Directory.Delete(cacheDirectory, true);
        }
    }
}
