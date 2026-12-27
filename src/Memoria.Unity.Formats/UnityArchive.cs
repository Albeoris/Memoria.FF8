using System.Collections.ObjectModel;

namespace Memoria.Unity.Formats;

/// <summary>TextAsset envelope including its binary payload length, without reading the payload.</summary>
public readonly record struct UnityTextAssetInfo(string Name, int Length, string PathName);

/// <summary>Random access to UnityRaw v3 bundles and standalone Unity 5.2 player assets.</summary>
public sealed partial class UnityArchive : IDisposable
{
    private readonly FileStream stream;
    private readonly Lock gate = new();
    private readonly Dictionary<long, Func<UnityTexture2D>> textures = [];
    private readonly Dictionary<long, Func<byte[]>> payloads = [];

    public void ReplaceTexture(UnityObject asset, Func<UnityTexture2D> read)
    {
        Register(asset, UnityObject.Texture2D, textures, read);
    }

    public void ReplaceTextAsset(UnityObject asset, Func<byte[]> read)
    {
        Register(asset, UnityObject.TextAsset, payloads, read);
    }

    private void Register<T>(UnityObject asset, int type, Dictionary<long, Func<T>> bindings, Func<T> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        lock (gate)
        {
            if (asset.ClassId != type || !ReferenceEquals(Objects.GetValueOrDefault(asset.PathId), asset))
            {
                throw new InvalidDataException("The selected object does not belong to this archive or resource type.");
            }
            bindings[asset.PathId] = read;
        }
    }

    public string SourcePath => stream.Name;
    public int FormatVersion => 15;
    public string UnityVersion { get; }
    public string UserInformation { get; }
    public IReadOnlyList<UnityContainer> Containers { get; }
    public int TargetPlatform { get; }
    public UnityBundleInfo? Bundle { get; }
    public bool HasTypeTrees { get; }
    public IReadOnlyDictionary<int, UnitySerializedType> Types { get; }
    public IReadOnlyList<UnityReference> Scripts { get; }
    public IReadOnlyList<UnityExternalFile> Externals { get; }
    public IReadOnlyDictionary<long, UnityObject> Objects { get; }

    /// <summary>All local path references, including subassets sharing the same container path.</summary>
    public IReadOnlyList<KeyValuePair<string, UnityObject>> Entries { get; }

    /// <summary>The first object for each path in container order, with case-insensitive lookup.</summary>
    public IReadOnlyDictionary<string, UnityObject> Assets { get; }

    public static UnityArchive Open(string path)
    {
        FileStream stream = File.OpenRead(path);
        try
        {
            return new UnityArchive(stream);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    private UnityArchive(FileStream stream)
    {
        this.stream = stream;
        UnitySerializedFile file = UnitySerializedFile.Read(stream);
        UnityVersion = file.UnityVersion;
        TargetPlatform = file.TargetPlatform;
        Bundle = file.Bundle;
        HasTypeTrees = file.HasTypeTrees;
        Types = new ReadOnlyDictionary<int, UnitySerializedType>(file.Types);
        Scripts = file.Scripts.AsReadOnly();
        Externals = file.Externals.AsReadOnly();
        Objects = new ReadOnlyDictionary<long, UnityObject>(file.Objects);
        List<KeyValuePair<string, UnityObject>> entries = [];
        UserInformation = file.UserInformation;
        Containers = ReadContainers(stream, file, 0, entries);

        // A player build keeps the ResourceManager in mainData. External file indices are one-based.
        if (Path.GetExtension(stream.Name).Equals(".assets", StringComparison.OrdinalIgnoreCase))
        {
            string mainPath = Path.Combine(Path.GetDirectoryName(stream.Name)!, "mainData");
            if (File.Exists(mainPath))
            {
                using FileStream main = File.OpenRead(mainPath);
                UnitySerializedFile manager = UnitySerializedFile.Read(main);
                int index = manager.Externals.FindIndex(item => item.Path.Equals(Path.GetFileName(stream.Name), StringComparison.OrdinalIgnoreCase));
                if (index >= 0)
                {
                    ReadContainers(main, manager, index + 1, entries);
                }
            }
        }

        Entries = entries.AsReadOnly();
        Dictionary<string, UnityObject> assets = new(StringComparer.OrdinalIgnoreCase);
        foreach ((string name, UnityObject asset) in entries)
        {
            assets.TryAdd(name, asset);
        }
        Assets = new ReadOnlyDictionary<string, UnityObject>(assets);
    }

    private IReadOnlyList<UnityContainer> ReadContainers(Stream source, UnitySerializedFile file, int targetFileId, List<KeyValuePair<string, UnityObject>> entries)
    {
        List<UnityContainer> containers = [];
        foreach (UnityObject container in file.Objects.Values)
        {
            if (container.ClassId is not (UnityObject.AssetBundle or UnityObject.ResourceManager))
            {
                continue;
            }

            UnityReader reader = new(source, container.Offset, container.Size);
            UnityContainer catalog = UnityContainer.Read(reader, container.ClassId, file.Externals.Count);
            containers.Add(catalog);
            foreach (UnityContainerEntry entry in catalog.Entries)
            {
                if (entry.Asset.FileId != targetFileId)
                {
                    continue;
                }
                if (!Objects.TryGetValue(entry.Asset.PathId, out UnityObject? asset))
                {
                    throw new InvalidDataException($"Unity asset '{entry.Path}' references missing object {entry.Asset.PathId}.");
                }
                entries.Add(new KeyValuePair<string, UnityObject>(entry.Path, asset));
            }
        }
        return containers;
    }

    public byte[] ReadObject(UnityObject asset)
    {
        lock (gate)
        {
            return OpenObject(asset).Bytes(asset.Size);
        }
    }

    /// <summary>Read a local type tree or a known player layout. Use UnityAssetSet for linked schemas.</summary>
    public UnityField ReadTree(UnityObject asset)
    {
        byte[] bytes = ReadObject(asset);
        UnityTypeNode? root = Types[asset.TypeId].Root;
        if (root == null && UnityVersion.StartsWith("5.2.", StringComparison.Ordinal))
        {
            root = UnityPlayerTypes.Schema(asset.ClassId);
        }
        return UnityField.Parse(bytes, root ?? throw new NotSupportedException($"No local layout for Unity class {asset.ClassId}."));
    }

    /// <summary>Reads the leading name of a Unity NamedObject.</summary>
    public string ReadName(UnityObject asset)
    {
        lock (gate)
        {
            return OpenObject(asset).AlignedString();
        }
    }

    public UnityTextAssetInfo ReadTextAssetInfo(UnityObject asset)
    {
        return ReadTextAsset(asset, false, out _);
    }

    public byte[] ReadTextAsset(UnityObject asset)
    {
        ReadTextAsset(asset, true, out byte[] data);
        return data;
    }

    private UnityTextAssetInfo ReadTextAsset(UnityObject asset, bool includePayload, out byte[] data)
    {
        lock (gate)
        {
            UnityReader reader = OpenObject(asset, UnityObject.TextAsset);
            string name = reader.AlignedString();
            int length = reader.Int32();
            if (payloads.TryGetValue(asset.PathId, out var read))
            {
                reader.Skip(length);
                byte[] replacement = read();
                length = replacement.Length;
                data = includePayload ? replacement : [];
            }
            else if (includePayload)
            {
                data = reader.Bytes(length);
            }
            else
            {
                reader.Skip(length);
                data = [];
            }
            reader.Align();
            string pathName = reader.AlignedString();
            reader.Finish();
            return new UnityTextAssetInfo(name, length, pathName);
        }
    }

    public UnityTexture2D ReadTexture2D(UnityObject asset)
    {
        lock (gate)
        {
            UnityReader reader = OpenObject(asset, UnityObject.Texture2D);
            return textures.TryGetValue(asset.PathId, out var read) ? read() : UnityTexture2D.Read(reader);
        }
    }

    private UnityReader OpenObject(UnityObject asset, int? requiredClass = null)
    {
        ArgumentNullException.ThrowIfNull(asset);
        if (!Objects.TryGetValue(asset.PathId, out UnityObject? entry) || !ReferenceEquals(entry, asset))
        {
            throw new ArgumentException("The selected object belongs to a different Unity archive.", nameof(asset));
        }
        if (requiredClass.HasValue && asset.ClassId != requiredClass.Value)
        {
            throw new InvalidDataException($"Unity object {asset.PathId} has class {asset.ClassId}, expected {requiredClass.Value}.");
        }
        return new UnityReader(stream, asset.Offset, asset.Size);
    }

    public void Dispose()
    {
        lock (gate)
        {
            stream.Dispose();
        }
    }
}
