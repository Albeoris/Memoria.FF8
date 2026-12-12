using System.Buffers.Binary;
using Albeoris.Games.FF8.FlArchives;

namespace Memoria.FF8.Assets;

internal static class RemasteredFieldArchiveMetrics
{
    private const int MetricSize = 12;

    public static void RepairRelocatedColors(string stem, byte[] listing, byte[] metrics, byte[] content)
    {
        if (FindRelocatedColors(stem, listing, metrics, content.LongLength) is not { } relocation ||
            !content.AsSpan((int)relocation.Offset, 5).SequenceEqual("def\0\0"u8))
        {
            return;
        }
        BinaryPrimitives.WriteUInt32LittleEndian(metrics.AsSpan(relocation.Row + 4), relocation.Offset);
    }

    public static bool MayRequireRelocatedColors(string stem, byte[] listing, byte[] metrics, long contentLength)
    {
        return FindRelocatedColors(stem, listing, metrics, contentLength) is not null;
    }

    private static (int Row, uint Offset)? FindRelocatedColors(string stem, byte[] listing, byte[] metrics, long contentLength)
    {
        if (!HasOverlappingUncompressedMember(metrics))
        {
            return null;
        }
        using StreamReader reader = new(new MemoryStream(listing, false), FlArchive.PathEncoding);
        List<Entry> entries = [];
        for (string? path = reader.ReadLine(); path is not null; path = reader.ReadLine())
        {
            int row = entries.Count * MetricSize;
            if (row > metrics.Length - MetricSize)
            {
                return null;
            }
            int slash = Math.Max(path.LastIndexOf('/'), path.LastIndexOf('\\'));
            entries.Add(new(path[(slash + 1)..], row, BinaryPrimitives.ReadUInt32LittleEndian(metrics.AsSpan(row)), BinaryPrimitives.ReadUInt32LittleEndian(metrics.AsSpan(row + 4)), BinaryPrimitives.ReadUInt32LittleEndian(metrics.AsSpan(row + 8))));
        }
        if (entries.Count * MetricSize != metrics.Length || !TryFindUnique(entries, stem + ".pcb", out Entry colors) || !TryFindUnique(entries, stem + ".mrt", out Entry mrt) || !TryFindUnique(entries, stem + ".pmd", out Entry pmd))
        {
            return null;
        }
        if (colors.Compression != 0 || colors.Size is 0 or > 512 || colors.Size % 8 != 0 || mrt.Compression != 0 || colors.Offset <= mrt.Offset || colors.Offset >= mrt.End || pmd.Size == 0 || pmd.Offset >= contentLength)
        {
            return null;
        }

        // A repacked message member can displace the PCB while its index still points into MRT with the empty locale aliases.
        Entry[] messages = entries.Where(entry => IsLocalizedMessage(entry.Name, stem)).ToArray();
        Entry[] inserted = messages.Where(entry => entry.Size != 0 && entry.Compression == 0 && entry.Offset == mrt.End && entry.End + colors.Size == pmd.Offset).ToArray();
        if (inserted.Length != 1 || !messages.Any(entry => entry.Size == 0 && entry.Offset == colors.Offset))
        {
            return null;
        }
        Entry message = inserted[0];
        if (entries.Any(entry => entry.Row != colors.Row && entry.Row != mrt.Row && entry.Row != message.Row && entry.Size != 0 && entry.Offset < pmd.Offset && (entry.Offset >= mrt.Offset || entry.Compression == 0 && entry.End > mrt.Offset)))
        {
            return null;
        }
        if (entries.Any(entry => entry.Offset > message.End && entry.Offset < pmd.Offset))
        {
            return null;
        }
        return (colors.Row, (uint)message.End);
    }

    private static bool HasOverlappingUncompressedMember(ReadOnlySpan<byte> metrics)
    {
        if (metrics.Length % MetricSize != 0)
        {
            return false;
        }
        long furthestEnd = 0;
        for (int row = 0; row < metrics.Length; row += MetricSize)
        {
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(metrics[row..]);
            if (size == 0 || BinaryPrimitives.ReadUInt32LittleEndian(metrics[(row + 8)..]) != 0)
            {
                continue;
            }
            uint start = BinaryPrimitives.ReadUInt32LittleEndian(metrics[(row + 4)..]);
            if (start < furthestEnd)
            {
                return true;
            }
            furthestEnd = (long)start + size;
        }
        return false;
    }

    private static bool IsLocalizedMessage(string name, string stem)
    {
        return name.Length == stem.Length + 7 && name.StartsWith(stem, StringComparison.OrdinalIgnoreCase) && name[stem.Length] == '_' && char.IsAsciiLetter(name[stem.Length + 1]) && char.IsAsciiLetter(name[stem.Length + 2]) && name.EndsWith(".msd", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryFindUnique(List<Entry> entries, string name, out Entry result)
    {
        result = default;
        foreach (Entry entry in entries)
        {
            if (!entry.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (result.Name is not null)
            {
                return false;
            }
            result = entry;
        }
        return result.Name is not null;
    }

    private readonly record struct Entry(string Name, int Row, uint Size, uint Offset, uint Compression)
    {
        public long End => (long)Offset + Size;
    }
}
