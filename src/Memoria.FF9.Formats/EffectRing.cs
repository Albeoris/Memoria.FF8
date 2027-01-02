using System.Numerics;

namespace Memoria.FF9.Formats;

public sealed record EffectRingMap(ushort Columns, ushort Page, ushort Palette, Vector2[] Coordinates, Vector2[] FrameOffsets);

/// <summary>Concentric rings with shared direction samples and a shaded or textured color track.</summary>
public sealed record EffectRing(int Frames, ushort Flags, Vector2[] Scale, int Steps, int Layers, uint[] Colors, EffectRingMap? Map,
    ushort RadiusFlags, ushort RadiusScale, ushort[] Radii, Vector2[] Directions) : EffectGraphic
{
    internal static EffectRing Read(EffectData source)
    {
        int count = source.Word(0);
        int mode = source.Byte(5);
        int edges = source.Byte(6) + 1;
        int segments = source.Byte(7);
        if (count == 0 || mode is not (1 or 2) || edges < 2 || segments == 0)
        {
            throw new InvalidDataException("Invalid effect ring header.");
        }

        int cursor = 8;
        Vector2[] scale = (source.Byte(4) & 2) == 0 ? [] : new Vector2[count];
        for (int i = 0; i < scale.Length; i++)
        {
            scale[i] = new Vector2(source.Word(cursor), source.Word(cursor + 2));
            cursor += 4;
        }
        int layers = mode == 2 && source.Byte(cursor) != 0 ? 2 : 1;
        int steps = source.Word(cursor + 2);
        cursor += 4;
        int colorCount = steps * layers * (mode == 2 ? edges : 1);
        if (steps == 0 || colorCount > (source.Length - cursor) / 4)
        {
            throw new InvalidDataException("Invalid effect ring color count.");
        }
        uint[] colors = new uint[colorCount];
        for (int i = 0; i < colors.Length; i++)
        {
            colors[i] = source.Color(cursor);
            cursor += 4;
        }

        EffectRingMap? map = null;
        if (mode == 1)
        {
            ushort columns = source.Word(cursor);
            int pairs = edges * (columns + 2);
            if (pairs > (source.Length - cursor - 8) / 2)
            {
                throw new InvalidDataException("Invalid effect ring UV count.");
            }
            Vector2[] uv = new Vector2[pairs];
            Vector2[] offsets = new Vector2[count];
            map = new EffectRingMap(columns, source.Word(cursor + 4), source.Word(cursor + 6), uv, offsets);
            cursor += 8;
            for (int i = 0; i < uv.Length; i++)
            {
                uv[i] = new Vector2(source.Byte(cursor), source.Byte(cursor + 1));
                cursor += 2;
            }
            for (int i = 0; i < offsets.Length; i++)
            {
                offsets[i] = new Vector2(source.Byte(cursor), source.Byte(cursor + 1));
                cursor += 2;
            }
        }
        ushort radiusFlags = source.Word(cursor);
        ushort radiusScale = source.Word(cursor + 2);
        cursor += 4;
        ushort[] radii = new ushort[edges];
        for (int i = 0; i < edges; i++)
        {
            radii[i] = source.Word(cursor);
            cursor += 2;
        }
        Vector2[] directions = new Vector2[segments + 1];
        for (int i = 0; i < directions.Length; i++)
        {
            directions[i] = new Vector2((short)source.Word(cursor), (short)source.Word(cursor + 2));
            cursor += 4;
        }
        source.End(cursor);
        return new EffectRing(count, source.Word(4), scale, steps, layers, colors, map, radiusFlags, radiusScale, radii, directions);
    }
}
