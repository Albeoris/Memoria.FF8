namespace Memoria.Unity.Formats;

/// <summary>Owns opened archives and resolves their object pointers and shared type trees.</summary>
public sealed class UnityAssetSet : IDisposable
{
    private readonly Dictionary<string, UnityArchive> files = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private readonly Dictionary<(int ClassId, string Hash, string? ScriptHash), UnityTypeNode> schemas = [];
    private readonly Dictionary<(UnityArchive Archive, long Id), UnityTypeNode> managedSchemas = [];
    private readonly UnityManagedTypes? managedTypes;
    private readonly string? playerDataDirectory;
    private bool disposed;

    public Func<string, UnityTexture2D?>? SpriteTexture { get; init; }

    public UnityAssetSet(UnityManagedTypes? managedTypes = null, string? playerDataDirectory = null)
    {
        this.managedTypes = managedTypes;
        this.playerDataDirectory = playerDataDirectory == null ? null : Path.GetFullPath(playerDataDirectory);
    }

    public IReadOnlyCollection<UnityArchive> Archives => files.Values;

    public UnityArchive Open(string path)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        path = Path.GetFullPath(path);
        if (!files.TryGetValue(path, out UnityArchive? archive))
        {
            archive = UnityArchive.Open(path);
            files.Add(path, archive);
            foreach (UnitySerializedType type in archive.Types.Values)
            {
                if (type.Root is not null)
                {
                    schemas.TryAdd((type.TypeId < 0 ? 114 : type.TypeId, type.Hash, type.ScriptHash), type.Root);
                }
            }
        }
        return archive;
    }

    /// <summary>Reuse an embedded schema from a bundle when class, layout and script identity match.</summary>
    public UnityTypeNode? Schema(UnityArchive archive, UnityObject asset)
    {
        UnitySerializedType type = archive.Types[asset.TypeId];
        UnityTypeNode? root = type.Root ?? schemas.GetValueOrDefault((asset.ClassId, type.Hash, type.ScriptHash));
        if (root == null && archive.UnityVersion.StartsWith("5.2.", StringComparison.Ordinal))
        {
            root = UnityPlayerTypes.Schema(asset.ClassId);
        }
        if (root != null || asset.ClassId != 114 || managedTypes == null)
        {
            return root;
        }

        if ((uint)asset.ScriptIndex >= archive.Scripts.Count)
        {
            throw new InvalidDataException($"Invalid script index {asset.ScriptIndex} for Unity behaviour {asset.PathId}.");
        }
        (UnityArchive source, UnityObject script) = Resolve(archive, archive.Scripts[asset.ScriptIndex]);
        if (!managedSchemas.TryGetValue((source, script.PathId), out root))
        {
            bool emptyBody = archive.ReadMonoBehaviour(asset).Fields.Length == 0;
            root = managedTypes.Schema(source.ReadMonoScript(script), emptyBody);
            managedSchemas.Add((source, script.PathId), root);
        }
        return root;
    }

    public UnityField ReadTree(UnityArchive archive, UnityObject asset)
    {
        UnityTypeNode schema = RequiredSchema(archive, asset);
        return UnityField.Parse(archive.ReadObject(asset), schema);
    }

    /// <summary>Check the entire object layout without copying large arrays of pixels, audio or text.</summary>
    public void ValidateTree(UnityArchive archive, UnityObject asset)
    {
        archive.ValidateTree(asset, RequiredSchema(archive, asset));
    }

    private UnityTypeNode RequiredSchema(UnityArchive archive, UnityObject asset)
    {
        return Schema(archive, asset) ?? throw new NotSupportedException($"No type tree for Unity class {asset.ClassId} with layout hash {archive.Types[asset.TypeId].Hash}.");
    }

    public (UnityArchive Archive, UnityObject Asset) Resolve(UnityArchive origin, UnityReference pointer)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (pointer.IsNull)
        {
            throw new InvalidDataException("A null Unity reference has no target.");
        }
        if (pointer.FileId == 0)
        {
            return (origin, origin.Resolve(pointer.PathId));
        }
        if (pointer.FileId < 0 || pointer.FileId > origin.Externals.Count)
        {
            throw new InvalidDataException($"Invalid Unity reference to external file {pointer.FileId}.");
        }
        string name = origin.Externals[pointer.FileId - 1].Path;
        string directory = Path.GetDirectoryName(origin.SourcePath)!;
        string player = playerDataDirectory ?? directory;
        // The player uses two virtual names for its built-in resource files.
        string path = name.ToLowerInvariant() switch
        {
            "library/unity default resources" => Path.Combine(player, "Resources", "unity default resources"),
            "resources/unity_builtin_extra" => Path.Combine(player, "Resources", "unity_builtin_extra"),
            _ when name.Length != 0 && name is not ("." or "..") && name.IndexOfAny(['/', '\\', ':']) < 0 => Path.Combine(directory, name),
            _ => throw new InvalidDataException($"Invalid external Unity archive name '{name}'.")
        };
        UnityArchive archive = Open(path);
        return (archive, archive.Resolve(pointer.PathId));
    }

    public void Dispose()
    {
        foreach (UnityArchive archive in files.Values)
        {
            archive.Dispose();
        }
        files.Clear();
        schemas.Clear();
        managedSchemas.Clear();
        disposed = true;
    }
}

public sealed partial class UnityArchive
{
    internal void ValidateTree(UnityObject asset, UnityTypeNode schema)
    {
        lock (gate)
        {
            UnityField.Validate(OpenObject(asset), schema);
        }
    }
}
