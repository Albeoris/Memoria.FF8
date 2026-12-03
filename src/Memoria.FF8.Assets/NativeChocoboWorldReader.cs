using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static class NativeChocoboWorldReader
{
    public const int PcCompanionMaximumEncodedSize = 516;

    public static NativeChocoboWorldImport Read(ReadOnlySpan<byte> file) => Read(file, pcCompanion: false);

    public static NativeChocoboWorldImport ReadPcCompanion(ReadOnlySpan<byte> file) => Read(file, pcCompanion: true);

    public static bool HasPcCompanionEnvelope(ReadOnlySpan<byte> file) =>
        file.Length <= PcCompanionMaximumEncodedSize && PcCompressedLength(file) != 0;

    public static byte[] EncodePc(ReadOnlySpan<byte> nativeWorld)
    {
        if (nativeWorld.Length != 512 || !ValidState(nativeWorld[..64]))
        {
            throw ChocoboText.Create("chocobo.error.state-incomplete").InvalidData();
        }
        byte[] image = new byte[514];
        BinaryPrimitives.WriteUInt16LittleEndian(image, 0x08FF);
        nativeWorld.CopyTo(image.AsSpan(2));
        byte[] file = NativePcSaveCodec.EncodeLzss(image);
        if (file.Length > PcCompanionMaximumEncodedSize)
        {
            throw ChocoboText.Create("chocobo.error.companion-size").NotSupported();
        }
        return file;
    }

    private static NativeChocoboWorldImport Read(ReadOnlySpan<byte> file, bool pcCompanion)
    {
        string hash = Convert.ToHexString(SHA256.HashData(file));
        byte[] world;
        string format;
        string formatId;
        int first;
        bool dual;
        int pcLength = PcCompressedLength(file);
        if (file.Length == 514 && BinaryPrimitives.ReadUInt16LittleEndian(file) == 0x08FF)
        {
            world = file[2..].ToArray();
            format = "PC uncompressed";
            formatId = "chocobo.format.pc-uncompressed";
            first = 0;
            dual = false;
        }
        else if (pcLength != 0)
        {
            byte[] decoded = Expand(file[..(pcLength + 4)]);
            if (BinaryPrimitives.ReadUInt16LittleEndian(decoded) != 0x08FF)
            {
                throw ChocoboText.Create("chocobo.error.save-header").InvalidData();
            }
            world = decoded.AsSpan(2).ToArray();
            format = "PC LZSS";
            formatId = "chocobo.format.pc-lzss";
            first = 0;
            dual = false;
        }
        else if (!pcCompanion && file.Length == 0xE080 && IsDirectoryName(file.Slice(10, 20)))
        {
            world = file[128..].ToArray();
            format = "PlayStation MCS";
            formatId = "chocobo.format.mcs";
            first = 0x200;
            dual = true;
        }
        else if (!pcCompanion && file.Length == 0xE000 && IsWorldTitle(file))
        {
            world = file.ToArray();
            format = "PocketStation raw application";
            formatId = "chocobo.format.raw";
            first = 0x200;
            dual = true;
        }
        else
        {
            throw ChocoboText.Create("chocobo.error.container").NotSupported();
        }
        if (dual && (world[0] != (byte)'S' || world[1] != (byte)'C' || world[3] != 7))
        {
            throw ChocoboText.Create("chocobo.error.application-header").InvalidData();
        }
        bool primaryValid = ValidState(world.AsSpan(first, 64));
        bool backupValid = (dual || pcCompanion) && ValidState(world.AsSpan(first + 256, 64));
        int bank;
        if (pcCompanion)
        {
            uint firstRevision = BinaryPrimitives.ReadUInt32LittleEndian(world.AsSpan(8));
            uint secondRevision = BinaryPrimitives.ReadUInt32LittleEndian(world.AsSpan(264));
            if (firstRevision == 0 && secondRevision == 0)
            {
                firstRevision = 1;
            }
            firstRevision = firstRevision == uint.MaxValue ? 0 : firstRevision;
            secondRevision = secondRevision == uint.MaxValue ? 0 : secondRevision;
            bank = firstRevision > secondRevision ? 0 : 1;
            if (firstRevision == 0 && secondRevision == 0 || !(bank == 0 ? primaryValid : backupValid))
            {
                throw ChocoboText.Create("chocobo.error.no-valid-bank").InvalidData();
            }
        }
        else
        {
            if (!primaryValid && !backupValid)
            {
                throw ChocoboText.Create("chocobo.error.no-valid-bank").InvalidData();
            }
            bank = !primaryValid || (backupValid && BinaryPrimitives.ReadUInt32LittleEndian(world.AsSpan(first + 264)) > BinaryPrimitives.ReadUInt32LittleEndian(world.AsSpan(first + 8))) ? 1 : 0;
        }
        ReadOnlySpan<byte> state = world.AsSpan(first + bank * 256, 64);
        int level = Bcd(state[1]);
        return new(format, hash, bank, BinaryPrimitives.ReadUInt32LittleEndian(state[8..]), BinaryPrimitives.ReadUInt32LittleEndian(state[0x28..]), Bcd(state[0x0D]) * 100 + Bcd(state[0x0C]), level == 0 ? 100 : level, Bcd(state[2]), Bcd(state[3]), state[0x2D], state[0], ImmutableArray.Create(Bcd(state[0x14]), Bcd(state[0x15]), Bcd(state[0x16]), Bcd(state[0x17])), ImmutableArray.CreateRange(state.ToArray()), ImmutableArray.CreateRange(world))
        {
            FormatText = ChocoboText.Create(formatId),
            BackupRevision = dual || pcCompanion ? BinaryPrimitives.ReadUInt32LittleEndian(world.AsSpan(first + (1 - bank) * 256 + 8)) : null,
            BackupStructurallyValid = (dual || pcCompanion) && (bank == 0 ? backupValid : primaryValid)
        };
    }

    private static int PcCompressedLength(ReadOnlySpan<byte> file)
    {
        if (file.Length is < 5 or > 1024)
        {
            return 0;
        }
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(file);
        int available = file.Length - 4;
        // The Classic exchange overwrites the prefix and payload of an existing companion file.
        // Its previous suffix can remain when the next valid payload is shorter.
        return length <= available && (length == available || file.Length <= PcCompanionMaximumEncodedSize) ? (int)length : 0;
    }

    private static bool IsDirectoryName(ReadOnlySpan<byte> value)
    {
        string name = Encoding.ASCII.GetString(value).TrimEnd('\0');
        return name.Length == 17 && name.StartsWith("B", StringComparison.Ordinal) && name.EndsWith("C0426", StringComparison.Ordinal) && name[1..12].All(char.IsAsciiLetterOrDigit);
    }

    private static bool IsWorldTitle(ReadOnlySpan<byte> application)
    {
        ReadOnlySpan<byte> title = [0x82, 0x65, 0x82, 0x65, 0x82, 0x57, 0x81, 0x5E, 0x82, 0x62, 0x82, 0x88, 0x82, 0x8F, 0x82, 0x83, 0x82, 0x8F, 0x82, 0x82, 0x82, 0x8F, 0x81, 0x40, 0x82, 0x76, 0x82, 0x8F, 0x82, 0x92, 0x82, 0x8C, 0x82, 0x84];
        return application.Slice(4, title.Length).SequenceEqual(title);
    }

    private static bool ValidState(ReadOnlySpan<byte> state)
    {
        int[] bcdOffsets = [1, 2, 3, 4, 5, 0x0C, 0x14, 0x15, 0x16, 0x17];
        foreach (int offset in bcdOffsets)
        {
            if ((state[offset] & 15) > 9 || (state[offset] >> 4) > 9)
            {
                return false;
            }
        }
        return state[3] != 0 && Bcd(state[2]) <= Bcd(state[3]) && state[6] <= 6 && state[7] <= 5 && state[0x0D] <= 9 && state[0x2D] <= 3;
    }

    private static int Bcd(byte value) => (value >> 4) * 10 + (value & 15);

    private static byte[] Expand(ReadOnlySpan<byte> file)
    {
        byte[] output = new byte[514];
        byte[] window = new byte[4096];
        int input = 4;
        int position = 0;
        int cursor = 4078;
        while (input < file.Length && position < output.Length)
        {
            byte flags = file[input++];
            for (int bit = 0; bit < 8 && position < output.Length; bit++)
            {
                if ((flags & (1 << bit)) != 0)
                {
                    if (input == file.Length)
                    {
                        throw ChocoboText.Create("chocobo.error.literal-truncated").InvalidData();
                    }
                    byte value = file[input++];
                    output[position++] = value;
                    window[cursor] = value;
                    cursor = (cursor + 1) & 4095;
                }
                else
                {
                    if (input + 2 > file.Length)
                    {
                        throw ChocoboText.Create("chocobo.error.reference-truncated").InvalidData();
                    }
                    int offset = file[input] | ((file[input + 1] & 0xF0) << 4);
                    int length = (file[input + 1] & 15) + 3;
                    input += 2;
                    if (position + length > output.Length)
                    {
                        throw ChocoboText.Create("chocobo.error.reference-exceeds").InvalidData();
                    }
                    for (int index = 0; index < length; index++)
                    {
                        byte value = window[(offset + index) & 4095];
                        output[position++] = value;
                        window[cursor] = value;
                        cursor = (cursor + 1) & 4095;
                    }
                }
            }
        }
        if (input != file.Length || position != output.Length)
        {
            throw ChocoboText.Create("chocobo.error.decoded-size").InvalidData();
        }
        return output;
    }
}
