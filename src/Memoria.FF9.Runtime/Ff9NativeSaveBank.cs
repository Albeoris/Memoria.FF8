using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Memoria.FF9.Resources;
using static System.Buffers.Binary.BinaryPrimitives;

namespace Memoria.FF9.Runtime;

public sealed record Ff9NativeSavePreview(string Name, int Level, uint Gil, ulong ElapsedSeconds, string Location, double Timestamp);

/// <summary>Steam FFIX shared save file. The autosave occupies the first data block and has no preview.</summary>
public sealed class Ff9NativeSaveBank
{
    public const int SlotCount = 10;
    public const int SaveCount = 15;
    private const int EntryCount = SlotCount * SaveCount;
    private const int HeaderSize = 288;
    private const int HeaderStride = 320;
    private const int PreviewSize = 965;
    private const int PreviewStride = 1024;
    private const int SaveStride = 18432;
    private const int SaveStart = HeaderStride + EntryCount * PreviewStride;
    public const int FileSize = SaveStart + (EntryCount + 1) * SaveStride;

    private readonly byte[] image;
    private readonly byte[] header;
    private readonly BlockCodec codec;

    private Ff9NativeSaveBank(byte[] image, byte[] header, BlockCodec codec)
    {
        this.image = image;
        this.header = header;
        this.codec = codec;
    }

    public int LatestSlot => ReadInt32LittleEndian(header.AsSpan(12));
    public int LatestSave => ReadInt32LittleEndian(header.AsSpan(16));
    public byte[] Encode() => image.ToArray();

    public static string FindPath(string language)
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrEmpty(profile))
        {
            throw new DirectoryNotFoundException("Cannot locate the Steam FFIX save directory.");
        }
        string directory = Path.Combine(profile, "AppData", "LocalLow", "SquareEnix", "FINAL FANTASY IX", "Steam", "EncryptedSavedData");
        string preferred = Path.Combine(directory, language.Equals("JP", StringComparison.OrdinalIgnoreCase) ? "SavedData_jp.dat" : "SavedData_ww.dat");
        string other = Path.Combine(directory, language.Equals("JP", StringComparison.OrdinalIgnoreCase) ? "SavedData_ww.dat" : "SavedData_jp.dat");
        return File.Exists(other) && (!File.Exists(preferred) || File.GetLastWriteTimeUtc(other) > File.GetLastWriteTimeUtc(preferred)) ? other : preferred;
    }

    public static Ff9NativeSaveBank Create(string gameRoot)
    {
        BlockCodec codec = BlockCodec.Load(gameRoot);
        byte[] image = new byte[FileSize];
        byte[] header = new byte[HeaderSize];
        "SAVE"u8.CopyTo(header);
        WriteSingleLittleEndian(header.AsSpan(4), 1);
        WriteInt32LittleEndian(header.AsSpan(8), Ff9NativeSave.DataSize);
        WriteInt32LittleEndian(header.AsSpan(12), -1);
        WriteInt32LittleEndian(header.AsSpan(16), -1);
        WriteDoubleLittleEndian(header.AsSpan(20), -1);
        WriteInt32LittleEndian(header.AsSpan(32), -1);
        codec.Encode(header).CopyTo(image, 0);
        byte[] preview = EmptyBlock(PreviewSize);
        byte[] save = EmptyBlock(Ff9NativeSave.DataSize + 4);
        save.CopyTo(image, SaveStart);
        for (int index = 0; index < EntryCount; index++)
        {
            preview.CopyTo(image, PreviewOffset(index));
            save.CopyTo(image, SaveOffset(index));
        }
        return new(image, header, codec);

        byte[] EmptyBlock(int size)
        {
            byte[] data = new byte[size];
            "NONE"u8.CopyTo(data);
            return codec.Encode(data);
        }
    }

    public static Ff9NativeSaveBank Decode(string gameRoot, ReadOnlySpan<byte> source)
    {
        if (source.Length != FileSize)
        {
            throw new InvalidDataException($"Expected a {FileSize}-byte Steam FFIX save bank.");
        }
        BlockCodec codec = BlockCodec.Load(gameRoot);
        byte[] header = codec.Decode(source, HeaderSize);
        ValidateHeader(header);
        return new(source.ToArray(), header, codec);
    }

    internal static void ValidateHeader(ReadOnlySpan<byte> header)
    {
        if (header.Length != HeaderSize || !header.StartsWith("SAVE"u8) || ReadSingleLittleEndian(header[4..]) != 1)
        {
            throw new InvalidDataException("Invalid Steam FFIX save header or version.");
        }
        int size = ReadInt32LittleEndian(header[8..]);
        if (size != Ff9NativeSave.DataSize)
        {
            throw new NotSupportedException($"Unsupported Steam FFIX save record size {size}.");
        }
        int slot = ReadInt32LittleEndian(header[12..]);
        int save = ReadInt32LittleEndian(header[16..]);
        if ((slot != -1 || save != -1) && ((uint)slot >= SlotCount || (uint)save >= SaveCount))
        {
            throw new InvalidDataException("Invalid latest FFIX slot or file number.");
        }
    }

    public Ff9NativeSavePreview? GetPreview(int slot, int save)
    {
        int index = Index(slot, save);
        return ReadPreview(codec.Decode(image.AsSpan(PreviewOffset(index)), PreviewSize));
    }

    internal static Ff9NativeSavePreview? ReadPreview(ReadOnlySpan<byte> data)
    {
        if (data.Length != PreviewSize)
        {
            throw new InvalidDataException("Invalid FFIX preview length.");
        }
        if (data.StartsWith("NONE"u8))
        {
            return null;
        }
        if (!data.StartsWith("PREV"u8) || data[4] > 1)
        {
            throw new InvalidDataException("Invalid FFIX preview header.");
        }
        if (data[4] == 0)
        {
            return null;
        }
        long gil = ReadInt64LittleEndian(data[5..]);
        double timestamp = ReadDoubleLittleEndian(data[701..]);
        if (gil is < 0 or > 9999999 || !double.IsFinite(timestamp) || timestamp is < 0 or >= 253402300800)
        {
            throw new InvalidDataException("Invalid FFIX preview gil or timestamp.");
        }
        string name = string.Empty;
        int level = 0;
        for (int i = 0; i < 4; i++)
        {
            ReadOnlySpan<byte> member = data.Slice(157 + i * 136, 136);
            if (ReadInt32LittleEndian(member) == -1)
            {
                continue;
            }
            level = ReadInt32LittleEndian(member[4..]);
            name = ReadText(member[8..]);
            break;
        }
        return new(name, level, (uint)gil, ReadUInt64LittleEndian(data[13..]), ReadText(data[29..]), timestamp);
    }

    private static byte[] Preview(Ff9Session session, double timestamp, ulong windowType)
    {
        byte[] data = new byte[PreviewSize];
        "PREV"u8.CopyTo(data);
        data[4] = 1;
        WriteInt64LittleEndian(data.AsSpan(5), session.Progress.Gil);
        WriteUInt64LittleEndian(data.AsSpan(13), checked((ulong)(session.Progress.PlayTicks / Ff9Session.FieldTicksPerSecond)));
        WriteUInt64LittleEndian(data.AsSpan(21), windowType);
        WriteText(data.AsSpan(29), session.MapName);
        PartyState party = session.Progress.Party;
        for (int i = 0; i < 4; i++)
        {
            Span<byte> record = data.AsSpan(157 + i * 136, 136);
            int slot = party.Slots[i];
            if (slot == -1)
            {
                record[..8].Fill(255);
                continue;
            }
            PartyMember member = party.Members[slot];
            WriteInt32LittleEndian(record, member.SerialId);
            WriteInt32LittleEndian(record[4..], member.Level);
            WriteText(record[8..], session.CharacterName(member));
        }
        WriteDoubleLittleEndian(data.AsSpan(701), timestamp);
        return data;
    }

    internal static string ReadText(ReadOnlySpan<byte> source)
    {
        return Encoding.UTF8.GetString(source[..128].TrimEnd((byte)0));
    }

    internal static void WriteText(Span<byte> destination, string text)
    {
        destination[..128].Clear();
        if (text.Contains('\0') || Encoding.UTF8.GetByteCount(text) > 128)
        {
            throw new InvalidDataException("A name or location does not fit the FFIX save format.");
        }
        Encoding.UTF8.GetBytes(text, destination[..128]);
    }

    public Ff9Session Restore(Ff9Resources resources, int slot, int save, bool retainEffectGraphics = true)
    {
        int index = Index(slot, save);
        byte[] data = codec.Decode(image.AsSpan(SaveOffset(index)), Ff9NativeSave.DataSize + 4);
        if (data.AsSpan().StartsWith("NONE"u8))
        {
            throw new InvalidDataException("The selected FFIX save is empty.");
        }
        return Ff9NativeSave.Restore(resources, data, retainEffectGraphics);
    }

    public Ff9NativeSaveBank WithSave(int slot, int save, Ff9Session session)
    {
        int index = Index(slot, save);
        byte[] data = Ff9NativeSave.Capture(session);
        double timestamp = (DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds;
        byte[] preview = Preview(session, timestamp, Ff9NativeSave.WindowType(data));
        byte[] updated = header.ToArray();
        WriteInt32LittleEndian(updated.AsSpan(12), slot);
        WriteInt32LittleEndian(updated.AsSpan(16), save);
        WriteDoubleLittleEndian(updated.AsSpan(20), timestamp);
        byte[] result = image.ToArray();
        codec.Encode(updated).CopyTo(result, 0);
        codec.Encode(preview).CopyTo(result, PreviewOffset(index));
        codec.Encode(data).CopyTo(result, SaveOffset(index));
        return new(result, updated, codec);
    }

    private static int PreviewOffset(int index) => HeaderStride + index * PreviewStride;
    private static int SaveOffset(int index) => SaveStart + (index + 1) * SaveStride;

    private static int Index(int slot, int save)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(slot);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(slot, SlotCount);
        ArgumentOutOfRangeException.ThrowIfNegative(save);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(save, SaveCount);
        return slot * SaveCount + save;
    }

    // Bind the installed player's public save API only for known original assemblies.
    // Load the verified bytes themselves so that a replaced file cannot change the code being run.
    private sealed record BlockCodec(Func<byte[], byte[]> Encode, Func<byte[], byte[]> DecodeBlock)
    {
        private static readonly Dictionary<string, BlockCodec> Codecs = [];

        public static BlockCodec Load(string root)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(root);
            foreach (string architecture in new[] { "x64", "x86" })
            {
                string path = Path.Combine(root, architecture, "FF9_Data", "Managed", "Assembly-CSharp.dll");
                if (!File.Exists(path))
                {
                    continue;
                }
                byte[] bytes = File.ReadAllBytes(path);
                string hash = Convert.ToHexString(SHA256.HashData(bytes));
                if (hash is not ("2FD5A4B7300A2806B875A9913E9001ED970C2CE4E449938A00D142FD1339B8D2" or "55FBCAA4E74AC3456D517B816050C3E63A7CDDCAC033DADEAE17B9AF0DAEC557"))
                {
                    continue;
                }
                lock (Codecs)
                {
                    if (!Codecs.TryGetValue(hash, out BlockCodec? codec))
                    {
                        Type api = Assembly.Load(bytes).GetType("AESCryptography", throwOnError: true)!;
                        codec = new(api.GetMethod("Encrypt", [typeof(byte[])])!.CreateDelegate<Func<byte[], byte[]>>(),
                            api.GetMethod("Decrypt", [typeof(byte[])])!.CreateDelegate<Func<byte[], byte[]>>());
                        Codecs.Add(hash, codec);
                    }
                    return codec;
                }
            }
            throw new NotSupportedException("Native saves require a recognized original Steam FFIX player assembly.");
        }

        public byte[] Decode(ReadOnlySpan<byte> source, int length)
        {
            byte[] data;
            try
            {
                data = DecodeBlock(source[..(length + 16 - length % 16)].ToArray());
            }
            catch (CryptographicException error)
            {
                throw new InvalidDataException("Damaged FFIX save block.", error);
            }
            if (data.Length != length)
            {
                throw new InvalidDataException("Invalid FFIX save block length.");
            }
            return data;
        }
    }
}
