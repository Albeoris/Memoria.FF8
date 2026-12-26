using System.Numerics;

namespace Memoria.FF9.Formats;

public readonly record struct EffectCell(Vector2 Offset, Vector2 Size, Vector2 UvStart, Vector2 UvEnd, ushort Page);
public sealed record EffectCellFrame(uint? Tint, Vector2? Scale, EffectCell[] Cells);

public sealed record EffectCells(ushort Palette, ushort Size, EffectCellFrame[] Frames) : EffectGraphic
{
    internal static EffectCells Read(EffectData source)
    {
        int count = source.Word(0) & 0x7fff;
        int offset = 6 + 2 * count;
        if (count == 0 || offset > source.Length)
        {
            throw new InvalidDataException("Invalid cell frame count.");
        }
        EffectCellFrame[] frames = new EffectCellFrame[count];
        for (int i = 0; i < count; i++)
        {
            if (source.Word(6 + 2 * i) != offset)
            {
                throw new InvalidDataException("Invalid effect cell frame offset.");
            }
            int flags = source.Word(offset);
            offset += 2;
            uint? tint = null;
            Vector2? scale = null;
            if ((flags & 0x8000) != 0)
            {
                tint = source.Color(offset);
                offset += 4;
            }
            if ((flags & 0x4000) != 0)
            {
                scale = new Vector2(source.Word(offset), source.Word(offset + 2));
                offset += 4;
            }
            EffectCell[] cells = new EffectCell[flags & 0x3fff];
            for (int j = 0; j < cells.Length; j++)
            {
                Vector2 origin = new((sbyte)source.Byte(offset), (sbyte)source.Byte(offset + 1));
                cells[j] = new EffectCell(origin, Pair(2), Pair(4), Pair(6), source.Word(offset + 8));
                offset += 10;
            }
            frames[i] = new EffectCellFrame(tint, scale, cells);
        }
        source.End(offset);
        return new EffectCells(source.Word(2), source.Word(4), frames);

        Vector2 Pair(int index) => new(source.Byte(offset + index), source.Byte(offset + index + 1));
    }
}

public sealed record EffectScaledSprite(int Offset, ushort Mode, ReadOnlyMemory<byte> Shape, uint[] Colors, Vector2[] Scales, Vector2[] Coordinates) : EffectGraphic
{
    internal static EffectScaledSprite Read(EffectData source)
    {
        int count = source.Word(0);
        ushort mode = source.Word(4);
        uint[] colors = new uint[source.Word(6) * (mode == 0 ? 1 : 2)];
        if (count == 0 || colors.Length == 0)
        {
            throw new InvalidDataException("Invalid scaled sprite header.");
        }
        int cursor = 20;
        for (int i = 0; i < colors.Length; i++)
        {
            colors[i] = source.Color(cursor);
            cursor += 4;
        }
        Vector2[] scales = new Vector2[count];
        for (int i = 0; i < count; i++)
        {
            scales[i] = new Vector2(source.Word(cursor + 2), source.Word(cursor));
            cursor += 4;
        }
        Vector2[] uv = mode == 0 ? new Vector2[count] : [];
        for (int i = 0; i < uv.Length; i++)
        {
            uv[i] = new Vector2(source.Byte(cursor), source.Byte(cursor + 1));
            cursor += 2;
        }
        source.End(cursor);
        return new EffectScaledSprite((short)source.Word(2) * 4, mode, source.Slice(8, 12), colors, scales, uv);
    }
}

public sealed record EffectGradient(ushort Page, ushort Palette, ushort Parameters, uint[] Colors, ReadOnlyMemory<byte> Frames) : EffectGraphic
{
    internal static EffectGradient Read(EffectData source)
    {
        int count = source.Word(0);
        uint[] colors = new uint[source.Word(10) * 2];
        if (count == 0 || colors.Length == 0)
        {
            throw new InvalidDataException("Invalid effect gradient header.");
        }
        int end = 12 + colors.Length * 4;
        source.End(end + count * 4);
        for (int i = 0; i < colors.Length; i++)
        {
            colors[i] = source.Color(12 + i * 4);
        }
        return new EffectGradient(source.Word(4), source.Word(6), source.Word(8), colors, source.Slice(end, count * 4));
    }
}
