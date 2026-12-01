using System.Buffers.Binary;

namespace Memoria.FF7.Resources;

public readonly record struct Ff7SoundDescription(int SampleIndex, bool Loop, uint LoopStartPcmByte, uint LoopEndPcmByte, uint CompressedByteLength, int NativeSampleRate);

public sealed record Ff7SoundSample(int SampleIndex, bool Loop, uint LoopStartPcmByte, uint LoopEndPcmByte, byte[] WaveBytes)
{
    public uint CompressedByteLength { get; init; }
    public int NativeSampleRate { get; init; }
}

public static class Ff7SoundResources
{
    private const int DescriptorSize = 42;
    private const int MaximumExtraSize = 4096;

    public static Ff7SoundDescription Describe(Ff7Installation installation, int sampleIndex)
    {
        ArgumentNullException.ThrowIfNull(installation);
        using FileStream format = File.OpenRead(installation.GetRequired(Ff7ResourceRole.SoundIndex).Path);
        using FileStream data = File.OpenRead(installation.GetRequired(Ff7ResourceRole.SoundData).Path);
        return Describe(format, data, sampleIndex);
    }

    public static Ff7SoundDescription Describe(Stream format, Stream data, int sampleIndex)
    {
        Span<byte> descriptor = stackalloc byte[DescriptorSize];
        Span<byte> extra = stackalloc byte[MaximumExtraSize];
        return ReadDescriptor(format, data, sampleIndex, descriptor, extra).Description;
    }

    public static Ff7SoundSample Read(Ff7Installation installation, int sampleIndex)
    {
        ArgumentNullException.ThrowIfNull(installation);
        using FileStream format = File.OpenRead(installation.GetRequired(Ff7ResourceRole.SoundIndex).Path);
        using FileStream data = File.OpenRead(installation.GetRequired(Ff7ResourceRole.SoundData).Path);
        return Read(format, data, sampleIndex);
    }

    public static Ff7SoundSample Read(Stream format, Stream data, int sampleIndex)
    {
        Span<byte> descriptor = stackalloc byte[DescriptorSize];
        Span<byte> extra = stackalloc byte[MaximumExtraSize];
        (Ff7SoundDescription description, uint offset, int extraSize) = ReadDescriptor(format, data, sampleIndex, descriptor, extra);
        int sampleLength = (int)description.CompressedByteLength;
        int formatLength = 18 + extraSize;
        int dataHeader = 20 + formatLength;
        int dataOffset = dataHeader + 8;
        byte[] wave = new byte[dataOffset + sampleLength + (sampleLength & 1)];
        Span<byte> header = wave.AsSpan(0, dataOffset);
        "RIFF"u8.CopyTo(header);
        BinaryPrimitives.WriteInt32LittleEndian(header[4..], wave.Length - 8);
        "WAVEfmt "u8.CopyTo(header[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(header[16..], formatLength);
        descriptor[24..].CopyTo(header[20..]);
        BinaryPrimitives.WriteUInt16LittleEndian(header[36..], (ushort)extraSize);
        extra[..extraSize].CopyTo(header[38..]);
        "data"u8.CopyTo(header[dataHeader..]);
        BinaryPrimitives.WriteInt32LittleEndian(header[(dataHeader + 4)..], sampleLength);
        try
        {
            data.Position = offset;
            data.ReadExactly(wave.AsSpan(dataOffset, sampleLength));
        }
        catch (EndOfStreamException exception)
        {
            throw Truncated(exception);
        }
        return new(sampleIndex, description.Loop, description.LoopStartPcmByte, description.LoopEndPcmByte, wave)
        {
            CompressedByteLength = description.CompressedByteLength,
            NativeSampleRate = description.NativeSampleRate
        };
    }

    private static (Ff7SoundDescription Description, uint Offset, int ExtraSize) ReadDescriptor(Stream format, Stream data, int sampleIndex, Span<byte> descriptor, Span<byte> extra)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sampleIndex);
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(data);
        if (!format.CanRead || !data.CanRead || !data.CanSeek)
        {
            throw new ArgumentException("FFVII sound input requires readable metadata and seekable sample data.");
        }
        try
        {
            for (int index = 0; index <= sampleIndex; index++)
            {
                format.ReadExactly(descriptor);
                ushort tag = BinaryPrimitives.ReadUInt16LittleEndian(descriptor[24..]);
                // The native loader consumes cbSize only for Microsoft ADPCM, including while traversing unused entries.
                int extraSize = tag == 2 ? BinaryPrimitives.ReadUInt16LittleEndian(descriptor[40..]) : 0;
                if (extraSize > MaximumExtraSize)
                {
                    throw new InvalidDataException("FFVII sound WAVEFORMATEX extra data exceeds its bounded descriptor.");
                }
                format.ReadExactly(extra[..extraSize]);
                if (index != sampleIndex)
                {
                    continue;
                }
                uint length = BinaryPrimitives.ReadUInt32LittleEndian(descriptor);
                uint offset = BinaryPrimitives.ReadUInt32LittleEndian(descriptor[4..]);
                uint looping = BinaryPrimitives.ReadUInt32LittleEndian(descriptor[8..]);
                uint loopStart = BinaryPrimitives.ReadUInt32LittleEndian(descriptor[16..]);
                uint loopEnd = BinaryPrimitives.ReadUInt32LittleEndian(descriptor[20..]);
                ushort channels = BinaryPrimitives.ReadUInt16LittleEndian(descriptor[26..]);
                uint rate = BinaryPrimitives.ReadUInt32LittleEndian(descriptor[28..]);
                if (length == 0 || length > 64 * 1024 * 1024 || (long)offset + length > data.Length || tag is not (1 or 2) || channels is not (1 or 2) || rate == 0 || rate > int.MaxValue || looping > 1 || looping != 0 && loopEnd <= loopStart)
                {
                    throw new InvalidDataException("FFVII sound descriptor has unsupported encoding or invalid sample/loop bounds.");
                }
                return (new(sampleIndex, looping != 0, loopStart, loopEnd, length, (int)rate), offset, extraSize);
            }
        }
        catch (EndOfStreamException exception)
        {
            throw Truncated(exception);
        }
        throw new InvalidDataException("FFVII selected sound sample was not read.");
    }

    private static InvalidDataException Truncated(EndOfStreamException exception) => new("FFVII sound metadata or data is truncated before the selected sample.", exception);
}
