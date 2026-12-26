using System.Buffers.Binary;
using System.Numerics;

namespace Memoria.FF9.Formats;

/// <summary>A billboard within a single frame of an SPS effect.</summary>
public readonly record struct SpsSprite(Vector2 Center, Vector2 Uv, Vector3 Color);

public sealed record FieldSps(int TexturePage, int Palette, Vector2 Size, SpsSprite[][] Frames)
{
    public static FieldSps Parse(ReadOnlySpan<byte> data)
    {
        int count = Number(data, 0) & 0x7fff;
        int table = 8 + count * 2;
        int coordinates = table + 2;
        int colors = coordinates + Number(data, table) * 2 + 2;
        Require(data, colors, 0);
        if (count == 0)
        {
            throw new InvalidDataException("A field sprite effect needs at least one frame.");
        }

        SpsSprite[][] frames = new SpsSprite[count][];
        Dictionary<int, SpsSprite[]> shared = [];
        for (int i = 0; i < count; i++)
        {
            int offset = Number(data, 8 + i * 2);
            if (!shared.TryGetValue(offset, out SpsSprite[]? frame))
            {
                Require(data, offset, 1);
                frame = new SpsSprite[data[offset]];
                Require(data, offset + 1, frame.Length * 3);
                for (int j = 0; j < frame.Length; j++)
                {
                    int start = offset + 1 + j * 3;
                    int index = data[start + 2];
                    int uv = coordinates + (index & 15) * 2;
                    int rgb = colors + (index >> 4) * 4;
                    Require(data, uv, 2);
                    Require(data, rgb, 3);
                    Vector2 center = new((sbyte)data[start] * 4, (sbyte)data[start + 1] * 4);
                    frame[j] = new SpsSprite(center, new Vector2(data[uv], data[uv + 1]), new Vector3(data[rgb], data[rgb + 1], data[rgb + 2]));
                }
                shared.Add(offset, frame);
            }
            frames[i] = frame;
        }

        return new FieldSps(Number(data, 2), Number(data, 4), new Vector2(data[7] - 1, data[6] - 1), frames);
    }

    private static int Number(ReadOnlySpan<byte> data, int index)
    {
        Require(data, index, 2);
        return BinaryPrimitives.ReadUInt16LittleEndian(data[index..]);
    }

    private static void Require(ReadOnlySpan<byte> data, int index, int size)
    {
        if (index > data.Length - size)
        {
            throw new InvalidDataException("A field sprite record points outside its resource.");
        }
    }
}
