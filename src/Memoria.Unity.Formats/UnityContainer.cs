namespace Memoria.Unity.Formats;

/// <summary>Preload references are a slice of the bundle's shared table, including for subassets with duplicate paths.</summary>
public readonly record struct UnityContainerEntry(string Path, UnityReference Asset, ReadOnlyMemory<UnityReference> Preloads);
public readonly record struct UnityBundleAsset(UnityReference Asset, ReadOnlyMemory<UnityReference> Preloads);
public sealed record UnityBundleCatalog(string Name, string BundleName, IReadOnlyList<UnityReference> Preloads, IReadOnlyList<UnityContainerEntry> Entries, UnityBundleAsset MainAsset, uint RuntimeCompatibility, IReadOnlyList<string> Dependencies, bool IsStreamedScene) : UnityContainer(Entries);
public sealed record UnityResourceCatalog(IReadOnlyList<UnityContainerEntry> Entries, IReadOnlyDictionary<UnityReference, IReadOnlyList<UnityReference>> Dependencies) : UnityContainer(Entries);
public sealed record UnityPreloadData(string Name, IReadOnlyList<UnityReference> Assets, IReadOnlyList<UnityReference> Dependencies);

/// <summary>Complete serialized container. All pointers refer to the file containing this record.</summary>
public abstract record UnityContainer(IReadOnlyList<UnityContainerEntry> Entries)
{
    internal static UnityContainer Read(UnityReader reader, int classId, int externalFiles)
    {
        bool bundle = classId == UnityObject.AssetBundle;
        string name = bundle ? reader.AlignedString() : "";
        UnityReference[] preloads = bundle ? reader.Pointers() : [];
        foreach (UnityReference preload in preloads)
        {
            Validate(preload);
        }
        UnityContainerEntry[] entries = new UnityContainerEntry[reader.Count(bundle ? 24 : 16)];
        for (int i = 0; i < entries.Length; i++)
        {
            string key = reader.AlignedString();
            UnityBundleAsset entry = ReadEntry();
            entries[i] = new(key, entry.Asset, entry.Preloads);
        }

        if (bundle)
        {
            UnityBundleAsset main = ReadEntry();
            uint compatibility = (uint)reader.Int32();
            string bundleName = reader.AlignedString();
            string[] dependencies = new string[reader.Count(4)];
            for (int i = 0; i < dependencies.Length; i++)
            {
                dependencies[i] = reader.AlignedString();
            }
            bool streamed = reader.Byte() != 0;
            reader.Align();
            reader.Finish();
            return new UnityBundleCatalog(name, bundleName, preloads, entries, main, compatibility, dependencies, streamed);
        }

        Dictionary<UnityReference, IReadOnlyList<UnityReference>> links = [];
        int count = reader.Count(16);
        for (int i = 0; i < count; i++)
        {
            UnityReference root = reader.Pointer();
            Validate(root);
            UnityReference[] dependencies = reader.Pointers();
            foreach (UnityReference reference in dependencies)
            {
                Validate(reference);
            }
            if (!links.TryAdd(root, dependencies))
            {
                throw new InvalidDataException("Duplicate Unity resource dependency list.");
            }
        }
        reader.Finish();
        return new UnityResourceCatalog(entries, links);

        UnityBundleAsset ReadEntry()
        {
            int first = bundle ? reader.Int32() : 0;
            int length = bundle ? reader.Int32() : 0;
            if (first < 0 || length < 0 || first > preloads.Length - length)
            {
                throw new InvalidDataException("Invalid Unity bundle preload range.");
            }
            UnityReference pointer = reader.Pointer();
            Validate(pointer);
            return new(pointer, preloads.AsMemory(first, length));
        }

        void Validate(UnityReference reference)
        {
            if ((uint)reference.FileId > externalFiles)
            {
                throw new InvalidDataException($"Invalid Unity container file ID {reference.FileId}.");
            }
        }
    }
}

public sealed partial class UnityArchive
{
    public UnityPreloadData ReadPreloadData(UnityObject asset)
    {
        lock (gate)
        {
            UnityReader reader = OpenObject(asset, 150);
            UnityPreloadData data = new(reader.AlignedString(), reader.Pointers(), reader.Pointers());
            reader.Finish();
            return data;
        }
    }
}
