using System.Buffers.Binary;

namespace Memoria.FF9.Formats;

/// <summary>One embedded Ogg Vorbis stream. Loop offsets are source sample frames.</summary>
public readonly record struct AkbAudio(int Channels, int SampleRate, int EncodedLength, int LoopStart, int LoopEnd)
{
    public const int PayloadOffset = 0x130;

    public static AkbAudio Parse(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < PayloadOffset || !bytes.StartsWith("AKB2"u8) || BinaryPrimitives.ReadInt32LittleEndian(bytes[8..]) != bytes.Length)
        {
            throw new InvalidDataException("Invalid AKB2 sound header.");
        }

        int channels = bytes[0xe2];
        int rate = BinaryPrimitives.ReadUInt16LittleEndian(bytes[0xe6..]);
        int size = BinaryPrimitives.ReadInt32LittleEndian(bytes[0xe8..]);
        int start = BinaryPrimitives.ReadInt32LittleEndian(bytes[0xf0..]);
        int end = BinaryPrimitives.ReadInt32LittleEndian(bytes[0xf4..]);
        if (size < 58 || size > bytes.Length - PayloadOffset || start < 0 || end < 0 || end != 0 && start >= end)
        {
            throw new InvalidDataException("Invalid AKB2 stream bounds.");
        }

        ReadOnlySpan<byte> ogg = bytes.Slice(PayloadOffset, size);
        if (!ogg.StartsWith("OggS"u8) || ogg[4] != 0 || ogg[26] != 1 || !ogg[28..].StartsWith("\x01vorbis"u8))
        {
            throw new NotSupportedException("Expected an Ogg Vorbis identification packet in AKB2.");
        }
        if (channels is not (1 or 2) || rate == 0 || channels != ogg[39] || rate != BinaryPrimitives.ReadInt32LittleEndian(ogg[40..]))
        {
            throw new InvalidDataException("AKB2 sampling parameters disagree with the Vorbis stream.");
        }

        return new AkbAudio(channels, rate, size, start, end);
    }
}
