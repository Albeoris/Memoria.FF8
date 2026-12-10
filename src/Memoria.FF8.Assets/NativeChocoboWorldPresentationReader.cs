using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using Memoria.FF8.Audio;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets;

/// <summary>Reads portable presentation resources from the recognized English Classic installation image.</summary>
public static class NativeChocoboWorldPresentationReader
{
    private const int ClassicSize = 1_722_056;
    private const string ClassicHash = "23EAD24D1F57530F72369B68845F7A5E53B926EF2D17D414C8B0FAB8E3705966";
    private const int GlyphRva = 0xF4B0;
    private const int LayoutRva = 0x11438;
    private const int TileRva = 0x14B74;
    private const int TileEndRva = 0x165FC;
    private const uint DirectoryFlag = 0x80000000;
    private const ushort AliasFlag = 0x8000;

    public static ChocoboWorldPresentationAssets? TryRead(string executablePath)
    {
        return TryRead(executablePath, instrumentBankPath: null);
    }

    internal static ChocoboWorldPresentationAssets? TryRead(string executablePath, string? instrumentBankPath)
    {
        byte[]? executable = TryReadRecognizedExecutable(executablePath);
        if (executable is null)
        {
            return null;
        }
        using PEReader pe = new(new MemoryStream(executable, writable: false));
        PEHeader? header = pe.PEHeaders.PEHeader;
        if (pe.PEHeaders.CoffHeader.Machine != Machine.I386 || header?.Magic != PEMagic.PE32 || header.ImageBase != 0x400000)
        {
            throw new InvalidDataException("Invalid Chocobo World resource image layout.");
        }
        ReadOnlySpan<byte> layouts = ReadSectionData(pe, LayoutRva, TileRva - LayoutRva).AsSpan();
        ReadOnlySpan<byte> tiles = ReadSectionData(pe, TileRva, TileEndRva - TileRva).AsSpan();
        ImmutableArray<byte> glyphs = ReadSectionData(pe, GlyphRva, ChocoboWorldPresentationResource.HexGlyphCount * 8);
        var musicStreams = ImmutableDictionary<ChocoboWorldMusic, ImmutableArray<byte>>.Empty
            .Add(ChocoboWorldMusic.Travel, ReadMusicStream(pe, 0x29D54, 0x29D5C))
            .Add(ChocoboWorldMusic.Battle, ReadMusicStream(pe, 0x1A15C, 0x1A160));
        SegmentMusicBank? bank = null;
        if (instrumentBankPath is not null)
        {
            try
            {
                bank = new SegmentMusicBank(File.ReadAllBytes(instrumentBankPath));
                foreach (ImmutableArray<byte> stream in musicStreams.Values)
                {
                    bank.PrepareMidiStream(stream.AsSpan(), ChocoboWorldPresentationAssets.MusicTicksPerQuarter, 44100, 0);
                }
            }
            catch (Exception exception) when (exception is InvalidDataException or NotSupportedException or InvalidOperationException or ArgumentException or OverflowException)
            {
                return null;
            }
        }
        return new(ReadFrames(layouts, tiles).SetItems(ReadGlyphs(glyphs)), ReadWaves(pe, header.ResourceTableDirectory))
        {
            DisplayData = new(pe),
            CompanionDirectory = Path.GetDirectoryName(Path.GetFullPath(executablePath)),
            InstrumentBankPath = instrumentBankPath,
            InstrumentBank = bank,
            MusicStreams = musicStreams
        };
    }

    private static ImmutableArray<byte> ReadMusicStream(PEReader pe, int lengthRva, int dataRva)
    {
        int length = BinaryPrimitives.ReadInt32LittleEndian(ReadSectionData(pe, lengthRva, sizeof(int)).AsSpan());
        return ReadSectionData(pe, dataRva, length);
    }

    internal static byte[]? TryReadRecognizedExecutable(string executablePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        try
        {
            using FileStream input = new(executablePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (input.Length != ClassicSize)
            {
                return null;
            }
            byte[] executable = new byte[ClassicSize];
            input.ReadExactly(executable);
            return Convert.ToHexString(SHA256.HashData(executable)) == ClassicHash ? executable : null;
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    internal static ImmutableDictionary<int, ChocoboWorldBitmap> ReadFrames(ReadOnlySpan<byte> layouts, ReadOnlySpan<byte> tiles)
    {
        int count = Word(layouts, 0);
        int tableSize = sizeof(ushort) * (count + 1);
        if (count is <= 0 or > 4096 || tableSize > layouts.Length || tiles.IsEmpty || tiles.Length % 8 != 0)
        {
            throw new InvalidDataException("Invalid Chocobo World sprite tables.");
        }
        var result = ImmutableDictionary.CreateBuilder<int, ChocoboWorldBitmap>();
        for (int id = 0; id < count; id++)
        {
            int offset = FrameOffset(layouts, id, count, tableSize);
            if (offset == 0)
            {
                continue;
            }
            int parts = Word(layouts, offset);
            if ((parts & AliasFlag) != 0)
            {
                offset = FrameOffset(layouts, parts & ~AliasFlag, count, tableSize);
                if (offset == 0)
                {
                    continue;
                }
                parts = Word(layouts, offset);
                if ((parts & AliasFlag) != 0)
                {
                    throw new InvalidDataException("Chocobo World sprite aliases cannot be chained.");
                }
            }
            if (parts != 0)
            {
                result.Add(id, ReadFrame(Slice(layouts, offset + 2, checked(parts * 4)), tiles));
            }
        }
        return result.ToImmutable();
    }

    private static IEnumerable<KeyValuePair<int, ChocoboWorldBitmap>> ReadGlyphs(ImmutableArray<byte> glyphs)
    {
        const int size = ChocoboWorldPresentationResource.FrameSize;
        for (int glyph = 0; glyph < ChocoboWorldPresentationResource.HexGlyphCount; glyph++)
        {
            var rows = new uint[size];
            for (int row = 0; row < 6; row++)
            {
                byte bits = glyphs[glyph * 8 + row];
                if ((bits & 0xF0) != 0)
                {
                    throw new InvalidDataException("Invalid Chocobo World glyph pixels.");
                }
                rows[row] = bits;
            }
            yield return new(ChocoboWorldPresentationResource.FirstHexGlyphId + glyph, new(size, size, ImmutableArray.CreateRange(rows)));
        }
    }

    private static ChocoboWorldBitmap ReadFrame(ReadOnlySpan<byte> parts, ReadOnlySpan<byte> tiles)
    {
        const int size = ChocoboWorldPresentationResource.FrameSize;
        int originX = int.MaxValue;
        int originY = int.MaxValue;
        for (int offset = 0; offset < parts.Length; offset += 4)
        {
            originX = Math.Min(originX, (sbyte)parts[offset]);
            originY = Math.Min(originY, (sbyte)parts[offset + 1]);
        }
        var rows = new uint[size];
        var components = ImmutableArray.CreateBuilder<ChocoboWorldTile>(parts.Length / 4);
        for (int offset = 0; offset < parts.Length; offset += 4)
        {
            int x = (sbyte)parts[offset] - originX;
            int y = (sbyte)parts[offset + 1] - originY;
            ushort tile = Word(parts, offset + 2);
            if ((tile & 0xC000) != 0)
            {
                throw new InvalidDataException("Unsupported Chocobo World sprite tile flags.");
            }
            bool mirrored = (tile & 0x2000) != 0;
            bool inkOnly = (tile & 0x1000) != 0;
            ReadOnlySpan<byte> pixels = Slice(tiles, (tile & 0xFFF) * 8, inkOnly ? 8 : 16);
            ulong inkRows = 0;
            ulong clearRows = 0;
            for (int row = 0; row < 8; row++)
            {
                byte ink = Mirror(pixels[inkOnly ? row : row * 2], mirrored);
                byte clear = inkOnly ? (byte)0 : Mirror(pixels[row * 2 + 1], mirrored);
                inkRows |= (ulong)ink << (row * 8);
                clearRows |= (ulong)clear << (row * 8);
                if (x < size && y + row < size)
                {
                    rows[y + row] = (rows[y + row] & ~((uint)clear << x)) | ((uint)ink << x);
                }
            }
            components.Add(new((sbyte)parts[offset], (sbyte)parts[offset + 1], inkRows, clearRows));
        }
        return new(size, size, ImmutableArray.CreateRange(rows)) { Tiles = components.MoveToImmutable() };
    }

    private static byte Mirror(byte value, bool mirror)
    {
        if (!mirror)
        {
            return value;
        }
        int reversed = ((value & 0x55) << 1) | ((value >> 1) & 0x55);
        reversed = ((reversed & 0x33) << 2) | ((reversed >> 2) & 0x33);
        return (byte)((reversed << 4) | (reversed >> 4));
    }

    private static int FrameOffset(ReadOnlySpan<byte> layouts, int id, int count, int tableSize)
    {
        if ((uint)id >= count)
        {
            throw new InvalidDataException("Chocobo World sprite alias is out of range.");
        }
        int offset = Word(layouts, sizeof(ushort) * (id + 1)) * 2;
        if (offset != 0 && (offset < tableSize || offset > layouts.Length - 2))
        {
            throw new InvalidDataException("Chocobo World sprite layout offset is out of range.");
        }
        return offset;
    }

    private static ImmutableDictionary<int, ImmutableArray<byte>> ReadWaves(PEReader pe, DirectoryEntry resourceDirectory)
    {
        ReadOnlySpan<byte> resources = ReadSectionData(pe, resourceDirectory.RelativeVirtualAddress, resourceDirectory.Size).AsSpan();
        ReadOnlySpan<byte> types = Entries(resources, 0);
        var waves = ImmutableDictionary.CreateBuilder<int, ImmutableArray<byte>>();
        for (int offset = 0; offset < types.Length; offset += 8)
        {
            uint name = Dword(types, offset);
            if ((name & DirectoryFlag) == 0)
            {
                continue;
            }
            uint nameOffset = name & ~DirectoryFlag;
            if (Word(resources, (int)nameOffset) != 4 || !Slice(resources, (int)nameOffset + 2, 8).SequenceEqual("W\0A\0V\0E\0"u8))
            {
                continue;
            }
            ReadOnlySpan<byte> entries = Entries(resources, ChildDirectory(types, offset + 4));
            for (int child = 0; child < entries.Length; child += 8)
            {
                uint id = Dword(entries, child);
                if (id > ushort.MaxValue)
                {
                    throw new InvalidDataException("Invalid Chocobo World WAVE identifier.");
                }
                ReadOnlySpan<byte> languages = Entries(resources, ChildDirectory(entries, child + 4));
                for (int language = 0; language < languages.Length; language += 8)
                {
                    if (Dword(languages, language) != 0x0409)
                    {
                        continue;
                    }
                    uint leaf = Dword(languages, language + 4);
                    ReadOnlySpan<byte> descriptor = Slice(resources, checked((int)leaf), 16);
                    uint dataRva = Dword(descriptor, 0);
                    uint size = Dword(descriptor, 4);
                    long relative = (long)dataRva - resourceDirectory.RelativeVirtualAddress;
                    if (relative < 0 || relative > resources.Length || size > ChocoboWorldPresentationResource.MaximumWaveBytes)
                    {
                        throw new InvalidDataException("Invalid Chocobo World WAVE resource extent.");
                    }
                    ReadOnlySpan<byte> wave = Slice(resources, (int)relative, (int)size);
                    ChocoboWorldPresentationResource.ValidateWave(wave);
                    waves.Add((int)id, ImmutableArray.Create(wave));
                }
            }
            break;
        }
        if (waves.Count == 0)
        {
            throw new InvalidDataException("Chocobo World WAVE resource directory is missing.");
        }
        return waves.ToImmutable();
    }

    private static ReadOnlySpan<byte> Entries(ReadOnlySpan<byte> resources, int offset)
    {
        ReadOnlySpan<byte> header = Slice(resources, offset, 16);
        int count = Word(header, 12) + Word(header, 14);
        return Slice(resources, offset + 16, count * 8);
    }

    private static int ChildDirectory(ReadOnlySpan<byte> entries, int offset)
    {
        uint value = Dword(entries, offset);
        if ((value & DirectoryFlag) == 0)
        {
            throw new InvalidDataException("Expected a Chocobo World resource directory.");
        }
        return (int)(value & ~DirectoryFlag);
    }

    internal static ImmutableArray<byte> ReadSectionData(PEReader pe, int rva, int length)
    {
        PEMemoryBlock block = pe.GetSectionData(rva);
        if (length <= 0 || length > block.Length)
        {
            throw new InvalidDataException("Chocobo World resource range exceeds its PE section.");
        }
        return block.GetContent(0, length);
    }

    private static ushort Word(ReadOnlySpan<byte> bytes, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(Slice(bytes, offset, 2));
    private static uint Dword(ReadOnlySpan<byte> bytes, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(Slice(bytes, offset, 4));

    private static ReadOnlySpan<byte> Slice(ReadOnlySpan<byte> bytes, int offset, int length)
    {
        if ((uint)offset > bytes.Length || (uint)length > bytes.Length - offset)
        {
            throw new InvalidDataException("Chocobo World resource range exceeds its table.");
        }
        return bytes.Slice(offset, length);
    }
}
