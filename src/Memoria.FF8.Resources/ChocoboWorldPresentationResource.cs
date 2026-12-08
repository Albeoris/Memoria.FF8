using System.Buffers.Binary;
using System.Globalization;

namespace Memoria.FF8.Resources;

/// <summary>Package interchange for optional monochrome frames, PCM effects and Vorbis music.</summary>
public static class ChocoboWorldPresentationResource
{
    public const int FirstHexGlyphId = 1024;
    public const int HexGlyphCount = 16;
    public const int FrameSize = 32;
    public const int FrameBytes = FrameSize * sizeof(uint);
    public const int MaximumWaveBytes = 1024 * 1024;
    public const int MaximumMusicBytes = 16 * 1024 * 1024;

    public static ResourceKey FrameKey(int id) => new(FormattableString.Invariant($"chocobo-world/frames/{id}.mono32"));
    public static ResourceKey WaveKey(int id) => new(FormattableString.Invariant($"chocobo-world/sounds/{id}.wav"));
    public static ResourceKey TravelMusicKey { get; } = new("chocobo-world/music/travel.ogg");
    public static ResourceKey BattleMusicKey { get; } = new("chocobo-world/music/battle.ogg");

    public static ResourceKey? Address(string path)
    {
        string normalized = path.Replace('\\', '/').ToLowerInvariant();
        if (normalized.StartsWith("direct/", StringComparison.Ordinal))
        {
            normalized = normalized[7..];
        }
        if (TryFindId(normalized, "chocobo-world/frames/", ".mono32", out int frame))
        {
            return FrameKey(frame);
        }
        if (TryFindId(normalized, "chocobo-world/sounds/", ".wav", out int sound))
        {
            return WaveKey(sound);
        }
        if (normalized == TravelMusicKey.Path || normalized == BattleMusicKey.Path)
        {
            return new ResourceKey(normalized);
        }
        return null;
    }

    public static bool TryFrameId(ResourceKey key, out int id) => TryFindId(key.Path ?? string.Empty, "chocobo-world/frames/", ".mono32", out id);
    public static bool TryWaveId(ResourceKey key, out int id) => TryFindId(key.Path ?? string.Empty, "chocobo-world/sounds/", ".wav", out id);
    public static bool IsMusic(ResourceKey key) => key == TravelMusicKey || key == BattleMusicKey;

    public static int MaximumBytes(ResourceKey key)
    {
        if (TryFrameId(key, out _))
        {
            return FrameBytes;
        }
        if (TryWaveId(key, out _))
        {
            return MaximumWaveBytes;
        }
        return IsMusic(key) ? MaximumMusicBytes : 0;
    }

    public static void Validate(ResourceKey key, ReadOnlySpan<byte> bytes)
    {
        if (TryFrameId(key, out _))
        {
            if (bytes.Length != FrameBytes)
            {
                throw new InvalidDataException($"Resource {key} must contain exactly 32 little-endian 32-bit rows.");
            }
        }
        else if (TryWaveId(key, out _))
        {
            ValidateWave(bytes);
        }
        else if (IsMusic(key))
        {
            const int pageHeaderBytes = 27;
            if (bytes.Length is < pageHeaderBytes or > MaximumMusicBytes || !bytes[..4].SequenceEqual("OggS"u8) || bytes[4] != 0 ||
                bytes[26] == 0 || bytes.Length < pageHeaderBytes + bytes[26] + 30 || bytes[27] < 30 ||
                !bytes.Slice(pageHeaderBytes + bytes[26], 7).SequenceEqual("\u0001vorbis"u8))
            {
                throw new InvalidDataException($"Resource {key} must start with an Ogg Vorbis identification packet and fit within {MaximumMusicBytes} bytes.");
            }
        }
    }

    internal static void ValidateWave(ReadOnlySpan<byte> wave)
    {
        if (wave.Length is < 44 or > MaximumWaveBytes || !wave[..4].SequenceEqual("RIFF"u8) || !wave.Slice(8, 4).SequenceEqual("WAVE"u8) || BinaryPrimitives.ReadUInt32LittleEndian(wave[4..]) != wave.Length - 8)
        {
            throw new InvalidDataException("Invalid or oversized Chocobo World WAVE container.");
        }
        int alignment = 0;
        int dataLength = 0;
        int offset = 12;
        while (offset < wave.Length)
        {
            if (wave.Length - offset < 8)
            {
                throw new InvalidDataException("Truncated Chocobo World WAVE chunk header.");
            }
            ReadOnlySpan<byte> name = wave.Slice(offset, 4);
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(wave[(offset + 4)..]);
            offset += 8;
            if ((long)size + (size & 1) > wave.Length - offset)
            {
                throw new InvalidDataException("Truncated Chocobo World WAVE chunk.");
            }
            ReadOnlySpan<byte> chunk = wave.Slice(offset, (int)size);
            if (name.SequenceEqual("fmt "u8))
            {
                if (alignment != 0 || chunk.Length < 16 || BinaryPrimitives.ReadUInt16LittleEndian(chunk) != 1)
                {
                    throw new InvalidDataException("Chocobo World WAVE requires a single PCM format chunk.");
                }
                int channels = BinaryPrimitives.ReadUInt16LittleEndian(chunk[2..]);
                uint rate = BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]);
                uint byteRate = BinaryPrimitives.ReadUInt32LittleEndian(chunk[8..]);
                alignment = BinaryPrimitives.ReadUInt16LittleEndian(chunk[12..]);
                int bits = BinaryPrimitives.ReadUInt16LittleEndian(chunk[14..]);
                if (channels is < 1 or > 2 || rate is < 8000 or > 48000 || bits is not (8 or 16) || alignment != channels * bits / 8 || byteRate != rate * alignment)
                {
                    throw new InvalidDataException("Unsupported Chocobo World WAVE PCM layout.");
                }
            }
            else if (name.SequenceEqual("data"u8))
            {
                if (dataLength != 0 || chunk.IsEmpty)
                {
                    throw new InvalidDataException("Chocobo World WAVE requires a single nonempty data chunk.");
                }
                dataLength = chunk.Length;
            }
            offset += (int)(size + (size & 1));
        }
        if (alignment == 0 || dataLength == 0 || dataLength % alignment != 0)
        {
            throw new InvalidDataException("Chocobo World WAVE samples do not match its format.");
        }
    }

    private static bool TryFindId(string path, string prefix, string suffix, out int id)
    {
        id = 0;
        if (!path.StartsWith(prefix, StringComparison.Ordinal) || !path.EndsWith(suffix, StringComparison.Ordinal) || path.Length <= prefix.Length + suffix.Length)
        {
            return false;
        }
        ReadOnlySpan<char> digits = path.AsSpan(prefix.Length, path.Length - prefix.Length - suffix.Length);
        return digits.Length <= 4 && (digits.Length == 1 || digits[0] != '0') && int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out id);
    }
}
