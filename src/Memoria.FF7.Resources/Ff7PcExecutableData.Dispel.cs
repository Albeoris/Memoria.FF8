using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public readonly record struct Ff7BattleDispelVertex(Vector3 Position, Vector3 Color, Vector2 Uv);
public readonly record struct Ff7BattleDispelFace(Ff7BattleDispelVertex A, Ff7BattleDispelVertex B, Ff7BattleDispelVertex C, Ff7BattleDispelVertex D, bool Quad, Vector3 Center, Vector3 Velocity);
public sealed record Ff7BattleDispelResources(ImmutableArray<Ff7BattleDispelFace> Barrier, ImmutableArray<short> Fade, ImmutableArray<Ff7BattleDispelFace> Crystal, ImmutableArray<short> QuarterSine);

public sealed partial class Ff7PcExecutableData
{
    public static Ff7BattleDispelResources LoadBattleDispel(Ff7Installation installation)
    {
        Ff7PcExecutableImage image = GetNativeImage(installation);
        ReadOnlySpan<byte> barrier = image.ReadVirtual(0x8ACC60, 4 + 328 + 12 + Ff7BattlePrimaryEffects.BarrierShards * 20);
        ReadOnlySpan<byte> crystal = image.ReadVirtual(0x8ABF50, 4 + 80 + 4 + 16 * 16 + 4 + 8 * 20);
        if (BinaryPrimitives.ReadInt32LittleEndian(barrier) != 328 || BinaryPrimitives.ReadInt32LittleEndian(barrier[340..]) != Ff7BattlePrimaryEffects.BarrierShards ||
            BinaryPrimitives.ReadInt32LittleEndian(crystal) != 80 || BinaryPrimitives.ReadUInt16LittleEndian(crystal[84..]) != 16 || BinaryPrimitives.ReadUInt16LittleEndian(crystal[344..]) != 8)
        {
            throw new InvalidDataException("Invalid FFVII dispel vertex or face counts.");
        }

        ImmutableArray<Ff7BattleDispelFace>.Builder wall = ImmutableArray.CreateBuilder<Ff7BattleDispelFace>(Ff7BattlePrimaryEffects.BarrierShards);
        for (int face = 0; face < Ff7BattlePrimaryEffects.BarrierShards; face++)
        {
            ReadOnlySpan<byte> row = barrier.Slice(344 + face * 20, 20);
            ReadOnlySpan<byte> vertices = barrier.Slice(4, 328);
            Ff7BattleDispelVertex a = BarrierVertex(vertices, row, 0);
            Ff7BattleDispelVertex b = BarrierVertex(vertices, row, 1);
            Ff7BattleDispelVertex c = BarrierVertex(vertices, row, 2);
            Vector3 center = Truncate((a.Position + b.Position + c.Position) / 3);
            wall.Add(new(a, b, c, default, false, center, default));
        }
        ImmutableArray<short>.Builder fades = ImmutableArray.CreateBuilder<short>(19);
        ReadOnlySpan<byte> fade = image.ReadVirtual(0x8ADAE0, 38);
        for (int index = 0; index < 19; index++)
        {
            short weight = BinaryPrimitives.ReadInt16LittleEndian(fade[(index * 2)..]);
            if (weight is < 0 or > 4096)
            {
                throw new InvalidDataException("Invalid FFVII barrier shard fade.");
            }
            fades.Add(weight);
        }

        ImmutableArray<Ff7BattleDispelFace>.Builder shell = ImmutableArray.CreateBuilder<Ff7BattleDispelFace>(24);
        for (int face = 0; face < 24; face++)
        {
            bool quad = face >= 16;
            ReadOnlySpan<byte> row = quad ? crystal.Slice(348 + (face - 16) * 20, 20) : crystal.Slice(88 + face * 16, 16);
            ReadOnlySpan<byte> vertices = crystal.Slice(4, 80);
            Ff7BattleDispelVertex a = CrystalVertex(vertices, row, 0);
            Ff7BattleDispelVertex b = CrystalVertex(vertices, row, 1);
            Ff7BattleDispelVertex c = CrystalVertex(vertices, row, 2);
            Ff7BattleDispelVertex d = quad ? CrystalVertex(vertices, row, 3) : default;
            Vector3 cross = Truncate(Vector3.Cross(b.Position - c.Position, a.Position - b.Position) / 4096);
            float length = cross.Length();
            double reciprocal = length > 0 ? 4096f / length : 0;
            Vector3 normal = new((int)(cross.X * reciprocal), (int)(cross.Y * reciprocal), (int)(cross.Z * reciprocal));
            Vector3 velocity = new((int)normal.X * 384 >> 12, (int)normal.Y * 384 >> 12, (int)normal.Z * 384 >> 12);
            shell.Add(new(a, b, c, d, quad, default, velocity));
        }
        ImmutableArray<short>.Builder sine = ImmutableArray.CreateBuilder<short>(1025);
        ReadOnlySpan<byte> table = image.ReadVirtual(0x8AD2D8, 2050);
        for (int index = 0; index <= 1024; index++)
        {
            sine.Add(BinaryPrimitives.ReadInt16LittleEndian(table[(index * 2)..]));
        }
        return new(wall.MoveToImmutable(), fades.MoveToImmutable(), shell.MoveToImmutable(), sine.MoveToImmutable());
    }

    private static Vector3 Truncate(Vector3 value) => new((int)value.X, (int)value.Y, (int)value.Z);

    private static Ff7BattleDispelVertex BarrierVertex(ReadOnlySpan<byte> vertices, ReadOnlySpan<byte> row, int index)
    {
        ReadOnlySpan<byte> color = row[(8 + index * 4)..];
        return new(DispelPoint(vertices, row, index), new Vector3(color[0], color[1], color[2]) / 255, default);
    }

    private static Ff7BattleDispelVertex CrystalVertex(ReadOnlySpan<byte> vertices, ReadOnlySpan<byte> row, int index)
    {
        int uv = index == 0 ? 8 : 10 + index * 2;
        return new(DispelPoint(vertices, row, index), Vector3.One, new(row[uv], row[uv + 1]));
    }

    private static Vector3 DispelPoint(ReadOnlySpan<byte> vertices, ReadOnlySpan<byte> row, int index)
    {
        int offset = BinaryPrimitives.ReadUInt16LittleEndian(row[(2 * index)..]);
        if ((offset & 7) != 0 || offset > vertices.Length - 8)
        {
            throw new InvalidDataException("FFVII dispel face references a missing vertex.");
        }
        ReadOnlySpan<byte> point = vertices[offset..];
        return new(BinaryPrimitives.ReadInt16LittleEndian(point), BinaryPrimitives.ReadInt16LittleEndian(point[2..]), BinaryPrimitives.ReadInt16LittleEndian(point[4..]));
    }
}
