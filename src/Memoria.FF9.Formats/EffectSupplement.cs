using System.Buffers.Binary;
using System.Text;

namespace Memoria.FF9.Formats;

/// <summary>A bounded, little-endian view of one effect subfile.</summary>
internal readonly struct EffectData(ReadOnlyMemory<byte> data)
{
    public int Length => data.Length;

    public ReadOnlyMemory<byte> Slice(int offset, int size)
    {
        if ((uint)size > data.Length || (uint)offset > data.Length - size)
        {
            throw new InvalidDataException("Effect data points outside its subfile.");
        }
        return data.Slice(offset, size);
    }

    public byte Byte(int offset) => Slice(offset, 1).Span[0];
    public ushort Word(int offset) => BinaryPrimitives.ReadUInt16LittleEndian(Slice(offset, 2).Span);
    public int Int(int offset) => BinaryPrimitives.ReadInt32LittleEndian(Slice(offset, 4).Span);
    public uint Color(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(Slice(offset, 4).Span);

    public void End(int position)
    {
        if (position > Length || Length - position > 3)
        {
            throw new InvalidDataException("Effect record does not end at its aligned boundary.");
        }
    }
}

public abstract record EffectSupplement
{
    public sealed record Empty : EffectSupplement;
    public sealed record Geometry(PsgObject Object) : EffectSupplement;
    public sealed record Ring(EffectRing Mesh) : EffectSupplement;
    public sealed record Label(string Text) : EffectSupplement;
    public sealed record Samples(EffectSampleTrack[] Tracks) : EffectSupplement;

    public static EffectSupplement Read(ReadOnlyMemory<byte> data)
    {
        EffectData source = new(data);
        if (data.IsEmpty)
        {
            return new Empty();
        }
        if (PsgObject.Matches(data.Span))
        {
            return new Geometry(PsgObject.Read(data));
        }
        if (source.Length >= 180 && EffectEmitter.Matches(source))
        {
            return EffectEmitter.ReadEmitter(source);
        }
        int first = source.Int(0);
        bool counted = first > 0 && first <= (source.Length - 8) / 4 && source.Int(4) == first * 4 + 8;
        if (counted || first >= 8 && first < data.Length && first % 4 == 0 && source.Int(4) >= first && source.Int(4) < source.Length)
        {
            int header = counted ? 4 : 0;
            int count = counted ? first : first / 4;
            int start = source.Int(header);
            EffectSampleTrack[] tracks = new EffectSampleTrack[count];
            for (int i = 0; i < count; i++)
            {
                int end = !counted && i == count - 1 ? data.Length : source.Int(header + 4 + 4 * i);
                if (end <= start || end % 4 != 0)
                {
                    throw new InvalidDataException("Invalid nested effect sample offsets.");
                }
                tracks[i] = EffectSampleTrack.Read(new EffectData(source.Slice(start, end - start)));
                start = end;
            }
            source.End(start);
            return new Samples(tracks);
        }
        if (first == 1 && source.Byte(5) is 1 or 2 && source.Byte(6) > 0 && source.Byte(7) > 0)
        {
            return new Ring(EffectRing.Read(source));
        }
        if (first < 0 && source.Word(source.Length - 2) == ushort.MaxValue)
        {
            Encoding shiftJis = CodePagesEncodingProvider.Instance.GetEncoding(932, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback)
                ?? throw new NotSupportedException("Shift-JIS is unavailable for effect labels.");
            return new Label(shiftJis.GetString(data.Span[..^2]));
        }
        return new Samples([EffectSampleTrack.Read(source)]);
    }
}

/// <summary>One signed scalar, XYZ vector or pair of XYZ vectors per sample.</summary>
public sealed record EffectSampleTrack(int Channels, short[] Values)
{
    public int Count => Values.Length / Channels;

    public ReadOnlySpan<short> Sample(int index) => Values.AsSpan(checked(index * Channels), Channels);

    internal static EffectSampleTrack Read(EffectData source)
    {
        int count = source.Word(0);
        int start = 2;
        if (count == 0)
        {
            count = source.Word(2);
            start = 4;
        }
        if (count == 0)
        {
            throw new InvalidDataException("Empty effect sample track.");
        }
        foreach (int channels in (ReadOnlySpan<int>)[1, 3, 6])
        {
            int length = channels * count;
            int end = start + length * 2;
            if (source.Length == ((end + 3) & ~3))
            {
                short[] values = new short[length];
                for (int i = 0; i < length; i++)
                {
                    values[i] = (short)source.Word(start + 2 * i);
                }
                return new EffectSampleTrack(channels, values);
            }
        }
        throw new InvalidDataException("Unknown effect sample stride.");
    }
}
