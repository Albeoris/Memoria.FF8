using System.Buffers.Binary;

namespace Memoria.FF9.Formats;

/// <summary>One embedded Ogg Vorbis stream. Loop offsets are source sample frames.</summary>
public readonly record struct AkbAudio(int Channels, int SampleRate, int EncodedLength, int LoopStart, int LoopEnd)
{
    public const int PayloadOffset = 0x130;

    public static AkbAudio Parse(ReadOnlySpan<byte> bytes) => Read(bytes, false);

    // Voice containers may retain a stereo layout after replacing the embedded stream with mono speech.
    // The mixer consumes the actual Vorbis channel count and plays the line once.
    public static AkbAudio ParseVoice(ReadOnlySpan<byte> bytes) => Read(bytes, true);

    private static AkbAudio Read(ReadOnlySpan<byte> bytes, bool speech)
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
        AkbAudio stream = FromVorbis(ogg, size);
        if (rate != stream.SampleRate || channels != stream.Channels && !(speech && channels == 2 && stream.Channels == 1))
        {
            throw new InvalidDataException("AKB2 sampling parameters disagree with the Vorbis stream.");
        }
        return speech ? stream : stream with { LoopStart = start, LoopEnd = end };
    }

    public static AkbAudio FromVorbis(ReadOnlySpan<byte> ogg, int encodedLength)
    {
        if (encodedLength < 58 || ogg.Length < 58 || !ogg.StartsWith("OggS"u8) || ogg[4] != 0 || ogg[26] != 1 || !ogg[28..].StartsWith("\x01vorbis"u8))
        {
            throw new NotSupportedException("Expected an Ogg Vorbis identification packet.");
        }
        int channels = ogg[39];
        int rate = BinaryPrimitives.ReadInt32LittleEndian(ogg[40..]);
        if (channels is not (1 or 2) || rate is <= 0 or > 384000)
        {
            throw new InvalidDataException("Invalid Vorbis sampling parameters.");
        }
        return new AkbAudio(channels, rate, encodedLength, 0, 0);
    }
}
