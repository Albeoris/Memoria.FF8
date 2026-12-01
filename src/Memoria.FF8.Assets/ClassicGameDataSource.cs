using Albeoris.Games.FF8.FlArchives;
using Albeoris.Games.FF8.FlArchives.Abstractions;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets;

/// <summary>Owns Classic storage. Logical keys are archive family / nested archive / resource.</summary>
public sealed partial class ClassicGameDataSource : IResourceSource, IGameArchiveSource, IGameFileSource, IGameArchiveMetadata
{
    private readonly string gameDirectory;
    private readonly ClassicExecutableGeneration executable;
    private readonly object archiveGate = new();
    private readonly GameArchiveCache archives = new();
    private readonly Dictionary<string, ResourceContent?> catalog = new(StringComparer.OrdinalIgnoreCase);
    private bool disposed;

    public ClassicGameDataSource(string gameDirectory) : this(Path.GetFullPath(gameDirectory), null)
    {
    }

    private ClassicGameDataSource(string gameDirectory, ClassicExecutableGeneration? executable)
    {
        this.gameDirectory = gameDirectory;
        this.executable = executable ?? new(Path.Combine(gameDirectory, "FF8_EN.exe"));
    }

    /// <summary>Creates independent archive readers for this selection with the same authenticated native image.</summary>
    public Func<IResourceSource> CaptureIndependentReaderFactory()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        string directory = gameDirectory;
        ClassicExecutableGeneration generation = executable;
        return () => new ClassicGameDataSource(directory, generation);
    }

    public ResourceSourceDescriptor Descriptor { get; } = new("classic", GameDataEdition.Classic, ["classic-world-texl", "classic-world-road-region", "classic-world-water-region", "classic-field-tile", "classic-model", "classic-battle", "demaster-card-artwork", "native-battle-stage-page", "native-battle-model-sheet", "native-field-background-page", "classic-ffnx", "demaster-content-upload"]);

    public IFlArchive OpenArchive(string family)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        string name = new ResourceKey(family).Path;
        if (name.Contains('/'))
        {
            throw new ArgumentException("An archive family must be a single logical name.", nameof(family));
        }
        return FlArchive.OpenForRead(Path.Combine(gameDirectory, "Data", "lang-en", name + ".fs"), FlArchiveRepresentation.Files);
    }

    public string ResolveFile(string relativeDataPath)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        string relative = new ResourceKey(relativeDataPath).Path;
        if (relative.StartsWith("movies/", StringComparison.Ordinal))
        {
            string localized = ResolveLoosePath("Data/lang-en/" + relative);
            if (File.Exists(localized))
            {
                return localized;
            }
        }
        return ResolveLoosePath("Data/" + relative);
    }

    private string ResolveLoosePath(string relative)
    {
        string current = gameDirectory;
        foreach (string component in relative.Split('/'))
        {
            string? match = null;
            if (Directory.Exists(current))
            {
                foreach (string entry in Directory.EnumerateFileSystemEntries(current))
                {
                    if (!Path.GetFileName(entry).Equals(component, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    if (match is not null)
                    {
                        throw new InvalidDataException($"Ambiguous Classic file path component '{component}' in '{current}'.");
                    }
                    match = entry;
                }
            }
            current = match ?? Path.Combine(current, component);
        }
        return current;
    }

    public ResourceContent? Find(ResourceKey key)
    {
        lock (archiveGate)
        {
            return FindCore(key);
        }
    }

    private ResourceContent? FindCore(ResourceKey key)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (catalog.TryGetValue(key.Path, out ResourceContent? cached))
        {
            return cached;
        }
        if (key.Path.StartsWith("files/", StringComparison.Ordinal))
        {
            string path = ResolveFile(key.Path[6..]);
            ResourceContent? file = File.Exists(path) ? new ResourceContent(key, Path.GetExtension(path).TrimStart('.'), 1, $"{Descriptor.Id}:{key}", () => File.OpenRead(path)) : null;
            catalog.Add(key.Path, file);
            return file;
        }
        if (FindRuntimeResource(key) is { } runtime)
        {
            catalog.Add(key.Path, runtime);
            return runtime;
        }
        if (FindNamedTable(key) is { } table)
        {
            catalog.Add(key.Path, table);
            return table;
        }
        int separator = key.Path.LastIndexOf('/');
        if (separator < 0)
        {
            return null;
        }
        string archivePath = key.Path[..separator];
        string basename = key.Path[(separator + 1)..];
        ResourceContent? result = FindArchiveEntry(archivePath, basename) is null ? null : new ResourceContent(key, Path.GetExtension(basename).TrimStart('.'), 1, $"classic:{key}", () => OpenEntrySnapshot(archivePath, basename));
        catalog.Add(key.Path, result);
        return result;
    }

    private IFlArchive? OpenMountedArchive(string family)
    {
        string stem = Path.Combine(gameDirectory, "Data", "lang-en", family);
        return File.Exists(stem + ".fl") ? OpenArchive(family) : null;
    }

    private IFlArchiveEntry? FindArchiveEntry(string archivePath, string basename)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return archives.Get(archivePath, OpenMountedArchive, IsTextureAuthoringSource) is { } archive ? GameArchiveCache.FindEntry(archive, basename) : null;
    }

    string? IGameArchiveMetadata.FindMemberPath(string archivePath, string basename)
    {
        lock (archiveGate)
        {
            return FindArchiveEntry(archivePath, basename)?.RelativePath;
        }
    }

    IReadOnlyList<string> IGameArchiveMetadata.ListMemberPaths(string archivePath)
    {
        lock (archiveGate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            IFlArchive archive = archives.Get(archivePath, OpenMountedArchive, IsTextureAuthoringSource) ?? throw new FileNotFoundException($"Archive '{archivePath}' is unavailable.");
            return archive.Entries.Select(entry => entry.RelativePath).ToArray();
        }
    }

    private Stream OpenEntrySnapshot(string archivePath, string basename)
    {
        lock (archiveGate)
        {
            IFlArchiveEntry entry = FindArchiveEntry(archivePath, basename) ?? throw new FileNotFoundException($"Archive resource '{archivePath}/{basename}' is unavailable.");
            return GameArchiveCache.OpenSnapshot(entry, IsTextureAuthoringSource);
        }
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
        archives.Clear();
        catalog.Clear();
    }
}
