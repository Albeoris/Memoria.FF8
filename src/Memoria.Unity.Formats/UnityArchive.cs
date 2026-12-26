using System.Collections.ObjectModel;

namespace Memoria.Unity.Formats;

/// <summary>Random access to UnityRaw v3 bundles and standalone Unity 5.2 player assets.</summary>
public sealed partial class UnityArchive : IDisposable
{
    private readonly FileStream stream;
    private readonly Lock gate = new();

    public string SourcePath => stream.Name;
    public int FormatVersion => 15;
    public string UnityVersion { get; }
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
        ReadContainers(stream, file, 0, entries);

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

    private void ReadContainers(Stream source, UnitySerializedFile file, int targetFileId, List<KeyValuePair<string, UnityObject>> entries)
    {
        foreach (UnityObject container in file.Objects.Values)
        {
            if (container.ClassId is not (UnityObject.AssetBundle or UnityObject.ResourceManager))
            {
                continue;
            }

            bool isBundle = container.ClassId == UnityObject.AssetBundle;
            UnityReader reader = new(source, container.Offset, container.Size);
            int preloadCount = 0;
            if (isBundle)
            {
                reader.AlignedString();
                preloadCount = reader.Count(12);
                reader.Skip(12L * preloadCount);
            }
            int count = reader.Count(isBundle ? 24 : 16);
            for (int i = 0; i < count; i++)
            {
                string key = reader.AlignedString();
                if (isBundle)
                {
                    int first = reader.Int32();
                    int length = reader.Int32();
                    if (first < 0 || length < 0 || first > preloadCount - length)
                    {
                        throw new InvalidDataException($"Invalid preload range for Unity asset '{key}'.");
                    }
                }
                int fileId = reader.Int32();
                long pathId = reader.Int64();
                if (fileId < 0 || fileId > file.Externals.Count)
                {
                    throw new InvalidDataException($"Invalid external file ID {fileId} for Unity asset '{key}'.");
                }
                if (fileId != targetFileId)
                {
                    continue;
                }
                if (!Objects.TryGetValue(pathId, out UnityObject? asset))
                {
                    throw new InvalidDataException($"Unity asset '{key}' references missing object {pathId}.");
                }
                entries.Add(new KeyValuePair<string, UnityObject>(key, asset));
            }
        }
    }

    public byte[] ReadObject(UnityObject asset)
    {
        lock (gate)
        {
            return OpenObject(asset).Bytes(asset.Size);
        }
    }

    /// <summary>Reads the leading name of a Unity NamedObject.</summary>
    public string ReadName(UnityObject asset)
    {
        lock (gate)
        {
            return OpenObject(asset).AlignedString();
        }
    }

    public byte[] ReadTextAsset(UnityObject asset)
    {
        lock (gate)
        {
            UnityReader reader = OpenObject(asset, UnityObject.TextAsset);
            reader.AlignedString();
            byte[] data = reader.Bytes(reader.Int32());
            reader.Align();
            reader.AlignedString(); // Path name follows the binary script field.
            reader.Finish();
            return data;
        }
    }

    public UnityTexture2D ReadTexture2D(UnityObject asset)
    {
        lock (gate)
        {
            return UnityTexture2D.Read(OpenObject(asset, UnityObject.Texture2D));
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
