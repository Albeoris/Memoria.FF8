using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Resources;

public readonly record struct Ff7BattleExplosionCorner(ushort Index, byte U, byte V, byte Red, byte Green, byte Blue);
public readonly record struct Ff7BattleExplosionFace(Ff7BattleExplosionCorner A, Ff7BattleExplosionCorner B, Ff7BattleExplosionCorner C, Ff7BattleExplosionCorner D, bool Quad, bool Textured, bool Translucent)
{
    public bool AlternatePalette { get; init; }
}
public sealed record Ff7BattleExplosionMesh(ImmutableArray<Vector3> Vertices, ImmutableArray<Ff7BattleExplosionFace> Faces, ushort Clut);

public sealed partial class Ff7PcExecutableData
{
    private static Ff7BattleExplosionMesh ReadExplosionMesh(ReadOnlySpan<byte> table, bool expectsTextures = true, ushort? alternateClut = null, ushort expectedBlend = 0x20)
    {
        int size = BinaryPrimitives.ReadInt32LittleEndian(table);
        if (size <= 0 || size > table.Length - 20 || (size & 7) != 0)
        {
            throw new InvalidDataException("Invalid FFVII effect mesh vertex bank.");
        }
        ImmutableArray<Vector3> vertices = ReadEffectPositions(table.Slice(4, size));
        table = table[(size + 4)..];
        if ((BinaryPrimitives.ReadUInt16LittleEndian(table[2..]) & 0x60) != expectedBlend)
        {
            throw new InvalidDataException("Unsupported FFVII effect mesh texture blend mode.");
        }
        ushort? clut = null;
        ImmutableArray<Ff7BattleExplosionFace>.Builder faces = ImmutableArray.CreateBuilder<Ff7BattleExplosionFace>(192);
        for (int group = 0; group < 4; group++)
        {
            bool textured = group < 2;
            bool quad = (group & 1) != 0;
            int stride = (textured ? 16 : 20) + (quad ? 4 : 0);
            if (table.Length < 4)
            {
                throw new InvalidDataException("Truncated FFVII effect mesh face group.");
            }
            int count = BinaryPrimitives.ReadUInt16LittleEndian(table);
            table = table[4..];
            if (table.Length < stride * count)
            {
                throw new InvalidDataException("Truncated FFVII effect mesh faces.");
            }
            for (int face = 0; face < count; face++)
            {
                ReadOnlySpan<byte> row = table[..stride];
                bool alternate = false;
                if (textured)
                {
                    ushort palette = BinaryPrimitives.ReadUInt16LittleEndian(row[10..]);
                    clut ??= palette;
                    alternate = palette == alternateClut;
                    if (clut != palette && !alternate)
                    {
                        throw new InvalidDataException("FFVII effect mesh changed palette within a draw.");
                    }
                }
                int modeOffset = textured ? quad ? 19 : 7 : 11;
                faces.Add(new(Corner(row, 0), Corner(row, 1), Corner(row, 2), quad ? Corner(row, 3) : default, quad, textured, (row[modeOffset] & 2) != 0) { AlternatePalette = alternate });
                table = table[stride..];
            }

            Ff7BattleExplosionCorner Corner(ReadOnlySpan<byte> row, int corner)
            {
                int offset = BinaryPrimitives.ReadUInt16LittleEndian(row[(corner * 2)..]);
                if (offset >= size || (offset & 7) != 0)
                {
                    throw new InvalidDataException("Invalid FFVII effect mesh vertex offset.");
                }
                ushort index = (ushort)(offset / 8);
                if (textured)
                {
                    int uv = corner == 0 ? 8 : 10 + corner * 2;
                    byte gray = row[quad ? 18 : 6];
                    return new(index, row[uv], row[uv + 1], gray, gray, gray);
                }
                int color = 8 + corner * 4;
                return new(index, 0, 0, row[color], row[color + 1], row[color + 2]);
            }
        }
        if (!table.IsEmpty || clut.HasValue != expectsTextures)
        {
            throw new InvalidDataException("Invalid FFVII effect mesh table length or palette.");
        }
        return new(vertices, faces.DrainToImmutable(), clut.GetValueOrDefault());
    }
}
