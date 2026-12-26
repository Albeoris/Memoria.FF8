using System.Buffers.Binary;
using System.Numerics;

namespace Memoria.FF9.Formats;

/// <summary>PSH skeletal motion with model-relative parenting and 12-bit angles.</summary>
public sealed class PshMotion
{
    private readonly ReadOnlyMemory<byte> data;
    private readonly int coarse;
    private readonly int fine;

    public int Frames { get; }
    public int Bones { get; }

    public PshMotion(ReadOnlyMemory<byte> bytes, int bones)
    {
        if (bytes.Length < 20 || bones is < 1 or > byte.MaxValue)
        {
            throw new InvalidDataException("Invalid PSH header or bone count.");
        }
        data = bytes;
        Frames = Word(2);
        Bones = bones;
        coarse = BinaryPrimitives.ReadInt32LittleEndian(bytes.Span[12..]);
        fine = BinaryPrimitives.ReadInt32LittleEndian(bytes.Span[16..]);
        if (Frames == 0 || !Table(coarse) || fine != 0 && !Table(fine))
        {
            throw new InvalidDataException("Invalid PSH motion tables.");
        }
        for (int axis = 0; axis < 3; axis++)
        {
            ValidateTrack(4, axis, Frames * 2);
            for (int i = 0; i < Bones; i++)
            {
                ValidateTrack(coarse + i * 8, axis, Frames);
                if (fine != 0)
                {
                    ValidateTrack(fine + i * 8, axis, (Frames + 1) / 2);
                }
            }
        }

        bool Table(int offset) => offset >= 20 && offset <= bytes.Length - bones * 8;
    }

    private int Word(int offset) => BinaryPrimitives.ReadUInt16LittleEndian(data.Span[offset..]);

    private bool Constant(int key, int axis) => (data.Span[key + 6] & (1 << axis)) != 0;

    private void ValidateTrack(int key, int axis, int length)
    {
        if (!Constant(key, axis) && Word(key + axis * 2) > data.Length - length)
        {
            throw new InvalidDataException("Truncated PSH motion track.");
        }
    }

    public Vector3 Translation(int frame)
    {
        CheckFrame(frame);
        return new Vector3(Axis(0), Axis(1), Axis(2));

        int Axis(int axis)
        {
            int value = Word(4 + axis * 2);
            return Constant(4, axis) ? (short)value : (short)Word(value + frame * 2);
        }
    }

    public Vector3 Rotation(int frame, int bone)
    {
        CheckFrame(frame);
        if ((uint)bone >= Bones)
        {
            throw new ArgumentOutOfRangeException(nameof(bone));
        }
        return new Vector3(Axis(0), Axis(1), Axis(2)) * (MathF.Tau / 4096);

        int Axis(int axis)
        {
            int high = Sample(coarse + bone * 8, axis, false);
            int low = fine == 0 ? 0 : Sample(fine + bone * 8, axis, true);
            return ((high & 255) << 4) | (low & 15);
        }

        int Sample(int key, int axis, bool nibble)
        {
            int value = Word(key + axis * 2);
            if (Constant(key, axis))
            {
                return value;
            }
            return nibble ? data.Span[value + frame / 2] >> ((frame & 1) * 4) : data.Span[value + frame];
        }
    }

    private void CheckFrame(int frame)
    {
        if ((uint)frame >= Frames)
        {
            throw new ArgumentOutOfRangeException(nameof(frame));
        }
    }
}
