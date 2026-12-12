using Albeoris.Games.FF8.FlArchives;
using Albeoris.Games.FF8.FlArchives.Abstractions;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets;

/// <summary>Owns mounted archive triplets. Access is serialized by the source that owns the cache.</summary>
internal sealed class GameArchiveCache(bool repairRelocatedFieldColors = false)
{
    private const int NestedLimit = 4;
    private const long NestedByteLimit = 64L * 1024 * 1024;
    private const long AuthoringUnitLimit = 256L * 1024 * 1024;
    private readonly Dictionary<string, IFlArchive> roots = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, LinkedListNode<Nested>> byPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<Nested> recent = [];

    public int Count => roots.Count + byPath.Count;
    public int NestedCount => byPath.Count;
    public long NestedBytes { get; private set; }
    public long NestedOpens { get; private set; }
    public long NestedContentBytesRead { get; private set; }

    public IFlArchive? Get(string path, Func<string, IFlArchive?> openRoot, bool authoring)
    {
        int separator = path.LastIndexOf('/');
        if (separator < 0)
        {
            if (!roots.TryGetValue(path, out IFlArchive? root) && openRoot(path) is { } opened)
            {
                roots.Add(path, root = opened);
            }
            return root;
        }
        if (GetRetainedNested(path) is { } cached)
        {
            return cached;
        }
        IFlArchive? parent = Get(path[..separator], openRoot, authoring);
        string stem = path[(separator + 1)..];
        if (parent is null || FindEntry(parent, stem + ".fl") is not { } listing || FindEntry(parent, stem + ".fi") is not { } metrics || FindEntry(parent, stem + ".fs") is not { } content)
        {
            return null;
        }
        byte[] fl = ReadEntry(listing, authoring);
        byte[] fi = ReadEntry(metrics, authoring);
        byte[] fs = ReadEntry(content, authoring);
        if (repairRelocatedFieldColors && path.AsSpan(0, separator).Equals("field", StringComparison.OrdinalIgnoreCase))
        {
            RemasteredFieldArchiveMetrics.RepairRelocatedColors(stem, fl, fi, fs);
        }
        IFlArchive nested = FlArchive.Open(new MemoryStream(fl, false), new MemoryStream(fi, false), new MemoryStream(fs, false), false, FlArchiveRepresentation.Files);
        long bytes = fl.LongLength + fi.LongLength + fs.LongLength;
        byPath.Add(path, recent.AddLast(new Nested(path, nested, bytes)));
        NestedOpens++;
        NestedContentBytesRead += fs.LongLength;
        NestedBytes += bytes;
        while (NestedCount > NestedLimit || NestedCount > 1 && NestedBytes > NestedByteLimit)
        {
            EvictFirst();
        }
        return nested;
    }

    public ResourcePrefix? ReadFieldPrefix(string[] parts, int maximumBytes, Func<string, IFlArchive?> openRoot, Func<IFlArchive, string, IFlArchiveEntry?> selectMember)
    {
        return ReadFieldMember(parts, false, openRoot, selectMember, entry => ReadPrefix(entry, maximumBytes));
    }

    public string? FindFieldMemberPath(string[] parts, bool authoring, Func<string, IFlArchive?> openRoot, Func<IFlArchive, string, IFlArchiveEntry?> selectMember)
    {
        return ReadFieldMember(parts, authoring, openRoot, selectMember, entry => entry?.RelativePath);
    }

    public Stream? OpenFieldSnapshot(string[] parts, bool authoring, Func<string, IFlArchive?> openRoot, Func<IFlArchive, string, IFlArchiveEntry?> selectMember)
    {
        return ReadFieldMember(parts, authoring, openRoot, selectMember, entry => entry is null ? null : OpenSnapshot(entry, authoring));
    }

    private T? ReadFieldMember<T>(string[] parts, bool authoring, Func<string, IFlArchive?> openRoot, Func<IFlArchive, string, IFlArchiveEntry?> selectMember, Func<IFlArchiveEntry?, T?> read) where T : class
    {
        if (parts.Length is not (2 or 3) || parts[0] != "field")
        {
            return null;
        }
        if (parts.Length == 3 && GetRetainedNested($"field/{parts[1]}") is { } cached)
        {
            return read(selectMember(cached, parts[2]));
        }
        if (Get("field", openRoot, authoring: false) is not { } outer)
        {
            return null;
        }
        if (parts.Length == 2)
        {
            return read(selectMember(outer, parts[1]));
        }
        FieldArchiveHeader? header = ReadFieldHeader(parts[1], basename => FindEntry(outer, basename), authoring);
        if (header is null)
        {
            return null;
        }
        if (repairRelocatedFieldColors && RemasteredFieldArchiveMetrics.MayRequireRelocatedColors(parts[1], header.Listing, header.Metrics, header.Content.Size))
        {
            IFlArchive? field = Get($"field/{parts[1]}", openRoot, authoring);
            return field is null ? null : read(selectMember(field, parts[2]));
        }
        using IFlArchive nested = header.Open();
        return read(selectMember(nested, parts[2]));
    }

    internal static IFlArchive? OpenFieldHeader(string name, Func<string, IFlArchiveEntry?> find, bool authoring = false)
    {
        return ReadFieldHeader(name, find, authoring)?.Open();
    }

    private static FieldArchiveHeader? ReadFieldHeader(string name, Func<string, IFlArchiveEntry?> find, bool authoring)
    {
        if (find(name + ".fl") is not { } fl || find(name + ".fi") is not { } fi || find(name + ".fs") is not { } fs)
        {
            return null;
        }
        byte[] listing = ReadEntry(fl, authoring);
        byte[] metrics = ReadEntry(fi, authoring);
        ValidateEntrySize(fs, authoring);
        return new(listing, metrics, fs);
    }

    private IFlArchive? GetRetainedNested(string path)
    {
        if (!byPath.TryGetValue(path, out LinkedListNode<Nested>? entry))
        {
            return null;
        }
        recent.Remove(entry);
        recent.AddLast(entry);
        return entry.Value.Archive;
    }

    private static ResourcePrefix? ReadPrefix(IFlArchiveEntry? entry, int maximumBytes)
    {
        if (entry is null)
        {
            return null;
        }
        byte[] prefix = new byte[(int)Math.Min(entry.Size, maximumBytes)];
        if (prefix.Length > 0)
        {
            using Stream stream = entry.OpenForRead();
            stream.ReadExactly(prefix);
        }
        return new ResourcePrefix(prefix, entry.Size);
    }

    public void ClearNested()
    {
        while (recent.Count != 0)
        {
            EvictFirst();
        }
    }

    public void Clear()
    {
        ClearNested();
        foreach (IFlArchive archive in roots.Values)
        {
            archive.Dispose();
        }
        roots.Clear();
    }

    private void EvictFirst()
    {
        Nested entry = recent.First!.Value;
        recent.RemoveFirst();
        byPath.Remove(entry.Path);
        NestedBytes -= entry.Bytes;
        entry.Archive.Dispose();
    }

    public static IFlArchiveEntry? FindEntry(IFlArchive archive, string basename)
    {
        IFlArchiveEntry? match = null;
        foreach (IFlArchiveEntry entry in archive.Entries)
        {
            string path = entry.RelativePath;
            int separator = Math.Max(path.LastIndexOf('/'), path.LastIndexOf('\\'));
            if (!path.AsSpan(separator + 1).Equals(basename, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (match is not null)
            {
                throw new InvalidDataException($"Ambiguous archive resource '{basename}'.");
            }
            match = entry;
        }
        return match;
    }

    public static byte[] ReadEntry(IFlArchiveEntry entry, bool authoring = false)
    {
        ValidateEntrySize(entry, authoring);
        byte[] bytes = new byte[checked((int)entry.Size)];
        using Stream stream = entry.OpenForRead();
        stream.ReadExactly(bytes, 0, bytes.Length);
        return bytes;
    }

    private static void ValidateEntrySize(IFlArchiveEntry entry, bool authoring)
    {
        if (entry.Size < 0 || authoring && entry.Size > AuthoringUnitLimit)
        {
            throw new InvalidDataException("The archive entry exceeds its source-unit size limit.");
        }
    }

    public static Stream OpenSnapshot(IFlArchiveEntry entry, bool authoring)
    {
        byte[] bytes = ReadEntry(entry, authoring);
        return new DetachedResourceStream(bytes, authoring);
    }

    private sealed record Nested(string Path, IFlArchive Archive, long Bytes);

    private sealed record FieldArchiveHeader(byte[] Listing, byte[] Metrics, IFlArchiveEntry Content)
    {
        public IFlArchive Open() => NativeActorInfoArenaReader.OpenHeaderArchive(Listing, Metrics, Content.OpenForRead(), Content.Size);
    }
}

internal interface IGameArchiveMetadata
{
    string? FindMemberPath(string archivePath, string basename);
    IReadOnlyList<string> ListMemberPaths(string archivePath);
}
