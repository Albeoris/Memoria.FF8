using System.Buffers.Binary;

namespace Memoria.FF7.Formats;

public enum PcFieldSectionKind
{
    ScriptAndText,
    Camera,
    Models,
    Palettes,
    Walkmesh,
    TileMap,
    Encounters,
    TriggersAndGateways,
    Background
}

public sealed record PcFieldSection(PcFieldSectionKind Kind, int HeaderOffset, int DataOffset, int Length);

public sealed class PcFieldFile
{
    private const int HeaderLength = 42;
    private readonly byte[] data;

    private PcFieldFile(byte[] data, ushort reserved, PcFieldSection[] sections)
    {
        this.data = data;
        ReservedHeader = reserved;
        Sections = Array.AsReadOnly(sections);
    }

    public ushort ReservedHeader { get; }
    public int DecodedLength => data.Length;
    public IReadOnlyList<PcFieldSection> Sections { get; }

    public ReadOnlyMemory<byte> GetSection(PcFieldSectionKind kind)
    {
        int index = (int)kind;
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Sections.Count);
        PcFieldSection section = Sections[index];
        return data.AsMemory(section.DataOffset, section.Length);
    }

    public static PcFieldFile ReadCompressed(ReadOnlySpan<byte> source, int maximumOutputBytes = Lzss.DefaultMaximumOutputBytes)
    {
        byte[] decoded = Lzss.DecodeLengthFramed(source, maximumOutputBytes);
        PcFieldSection[] sections = ReadSections(decoded);
        return new PcFieldFile(decoded, BinaryPrimitives.ReadUInt16LittleEndian(decoded), sections);
    }

    /// <summary>Reads the selected compressed member, then applies raw one-based field section replacements.</summary>
    public static PcFieldFile Read(LgpArchive archive, LgpEntry entry, int maximumOutputBytes = Lzss.DefaultMaximumOutputBytes)
    {
        ArgumentNullException.ThrowIfNull(archive);
        PcFieldFile original = ReadCompressed(archive.ReadEntry(entry), maximumOutputBytes);
        if (archive.Sidecars is not { } sidecars)
        {
            return original;
        }

        FileInfo?[]? replacements = null;
        long length = HeaderLength + original.Sections.Count * sizeof(int);
        foreach (PcFieldSection section in original.Sections)
        {
            int index = (int)section.Kind;
            if (sidecars.TryGetValue($"{entry.FullPath}.chunk.{index + 1}", out string? path))
            {
                replacements ??= new FileInfo?[original.Sections.Count];
                FileInfo file = new(path);
                replacements[index] = file;
                length += file.Length;
            }
            else
            {
                length += section.Length;
            }
            if (length > maximumOutputBytes)
            {
                throw new InvalidDataException($"FFVII field '{entry.FullPath}' with replacement sections exceeds limit {maximumOutputBytes}.");
            }
        }
        if (replacements is null)
        {
            return original;
        }

        byte[] decoded = new byte[(int)length];
        original.data.AsSpan(0, 6).CopyTo(decoded);
        int offset = HeaderLength;
        foreach (PcFieldSection section in original.Sections)
        {
            int index = (int)section.Kind;
            BinaryPrimitives.WriteInt32LittleEndian(decoded.AsSpan(6 + index * 4), offset);
            FileInfo? file = replacements[index];
            int size = file is null ? section.Length : (int)file.Length;
            BinaryPrimitives.WriteInt32LittleEndian(decoded.AsSpan(offset), size);
            Span<byte> destination = decoded.AsSpan(offset + 4, size);
            if (file is null)
            {
                original.GetSection(section.Kind).Span.CopyTo(destination);
            }
            else
            {
                using FileStream stream = file.OpenRead();
                if (stream.Length != size)
                {
                    throw new InvalidDataException($"FFVII field '{entry.FullPath}' section {index + 1} changed during loading.");
                }
                stream.ReadExactly(destination);
            }
            offset += 4 + size;
        }
        return new PcFieldFile(decoded, original.ReservedHeader, ReadSections(decoded));
    }

    public static PcFieldFile ReadDecoded(ReadOnlySpan<byte> source)
    {
        PcFieldSection[] sections = ReadSections(source);
        return new PcFieldFile(source.ToArray(), BinaryPrimitives.ReadUInt16LittleEndian(source), sections);
    }

    private static PcFieldSection[] ReadSections(ReadOnlySpan<byte> source)
    {
        if (source.Length < HeaderLength || BinaryPrimitives.ReadUInt32LittleEndian(source[2..]) != 9)
        {
            throw new InvalidDataException("FF7 PC field requires a two-byte header and nine section offsets.");
        }
        PcFieldSection[] sections = new PcFieldSection[9];
        int[] offsets = new int[sections.Length];
        for (int i = 0; i < sections.Length; i++)
        {
            uint offset = BinaryPrimitives.ReadUInt32LittleEndian(source[(6 + i * 4)..]);
            if (offset < (i == 0 ? HeaderLength : (long)offsets[i - 1] + 4) || (long)offset + 4 > source.Length)
            {
                throw new InvalidDataException($"FF7 PC field section {i + 1} offset is invalid or overlaps a prior section header.");
            }
            offsets[i] = (int)offset;
        }
        for (int i = 0; i < sections.Length; i++)
        {
            int offset = offsets[i];
            uint declaredLength = BinaryPrimitives.ReadUInt32LittleEndian(source[offset..]);
            if ((long)offset + 4 + declaredLength > source.Length)
            {
                throw new InvalidDataException($"FF7 PC field section {i + 1} extends outside the decoded member.");
            }
            // The directory owns section boundaries; original members can retain a
            // stale length after script/text edits. Preserve shorter declared payloads
            // so existing script identities and padding remain unchanged.
            int physicalLength = (i + 1 < sections.Length ? offsets[i + 1] : source.Length) - offset - 4;
            int length = Math.Min((int)declaredLength, physicalLength);
            sections[i] = new PcFieldSection((PcFieldSectionKind)i, offset, offset + 4, length);
        }
        return sections;
    }
}
