using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public readonly record struct Ff7BattleShivaCorner(Vector3 Offset, Vector2 Uv);
public readonly record struct Ff7BattleShivaFace(Ff7BattleShivaCorner A, Ff7BattleShivaCorner B, Ff7BattleShivaCorner C, Vector3 Color, Ff7BattleParticlePoint Center, Ff7BattleParticlePoint Velocity)
{
    public Vector3 Position(int frame)
    {
        var p = Center;
        var v = Velocity;
        for (int i = 0; i <= frame; i++)
        {
            p = new((short)(p.X + v.X), (short)(p.Y + v.Y), (short)(p.Z + v.Z));
            v = new((short)(v.X * 3584 >> 12), (short)(v.Y * 3584 >> 12), (short)(v.Z * 3584 >> 12));
        }
        return new(p.X, p.Y, p.Z);
    }
}

public sealed partial class Ff7PcExecutableData
{
    public static ImmutableArray<Ff7BattleShivaFace> LoadBattleShivaCrystal(Ff7Installation installation, int resource)
    {
        int count = Ff7BattlePrimaryShivaCrystal.FaceCount(resource);
        Ff7PcExecutableImage image = GetNativeImage(installation);
        uint pointer = BinaryPrimitives.ReadUInt32LittleEndian(image.ReadVirtual(0x8B8250u + (uint)resource * 4, 4));
        int size = BinaryPrimitives.ReadInt32LittleEndian(image.ReadVirtual(pointer, 4));
        if (size <= 0 || size > ushort.MaxValue || (size & 7) != 0)
        {
            throw new InvalidDataException("Invalid Shiva crystal vertex table.");
        }
        var vertices = ReadEffectPositions(image.ReadVirtual(pointer + 4, size));
        ReadOnlySpan<byte> data = image.ReadVirtual(pointer + 4 + (uint)size, 4 + count * 20);
        if (BinaryPrimitives.ReadUInt16LittleEndian(data) != count)
        {
            throw new InvalidDataException("Invalid Shiva crystal fragment count.");
        }
        var faces = ImmutableArray.CreateBuilder<Ff7BattleShivaFace>(count);
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> row = data.Slice(4 + i * 20, 20);
            if (BinaryPrimitives.ReadUInt16LittleEndian(row[6..]) != 0xAC || BinaryPrimitives.ReadUInt16LittleEndian(row[14..]) != 0x3FF0)
            {
                throw new InvalidDataException("Invalid Shiva crystal texture page.");
            }
            Vector3 a = Vertex(row);
            Vector3 b = Vertex(row[2..]);
            Vector3 c = Vertex(row[4..]);
            Vector3 mean = (a + b + c) / 3;
            Ff7BattleParticlePoint center = new((short)mean.X, (short)mean.Y, (short)mean.Z);
            Vector3 offset = new(center.X, center.Y, center.Z);
            Vector3 normal = Vector3.Cross(b - a, c - b);
            Ff7BattleParticlePoint velocity = new(Speed(normal.X), Speed(normal.Y), Speed(normal.Z));
            Vector3 color = new(row[8], row[9], row[10]);
            faces.Add(new(new(a - offset, new(row[12], row[13])), new(b - offset, new(row[16], row[17])), new(c - offset, new(row[18], row[19])), color, center, velocity));
        }
        return faces.MoveToImmutable();

        Vector3 Vertex(ReadOnlySpan<byte> row)
        {
            int index = BinaryPrimitives.ReadUInt16LittleEndian(row);
            if ((index & 7) != 0 || index >= size)
            {
                throw new InvalidDataException("Invalid Shiva crystal vertex index.");
            }
            return vertices[index / 8];
        }

        static short Speed(float value) => (short)(-(int)value * 96 >> 12);
    }
}
