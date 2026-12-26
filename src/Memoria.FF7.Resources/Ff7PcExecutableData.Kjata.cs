using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public readonly record struct Ff7BattleKjataCorner(Vector3 Offset, Vector2 Uv);
public readonly record struct Ff7BattleKjataFace(Ff7BattleKjataCorner A, Ff7BattleKjataCorner B, Ff7BattleKjataCorner C, Vector3 Center, Ff7BattleParticlePoint Normal, byte Brightness);

public sealed partial class Ff7PcExecutableData
{
    public static ImmutableArray<Ff7BattleKjataFace> LoadBattleKjata(Ff7Installation installation)
    {
        const int count = 280;
        const uint address = 0x859320;
        var image = GetNativeImage(installation);
        int size = BinaryPrimitives.ReadInt32LittleEndian(image.ReadVirtual(address, 4));
        if (size <= 0 || size > ushort.MaxValue || (size & 7) != 0)
        {
            throw new InvalidDataException("Invalid Kjata crystal vertex size.");
        }
        var vertices = ReadEffectPositions(image.ReadVirtual(address + 4, size));
        ReadOnlySpan<byte> table = image.ReadVirtual(address + 4 + (uint)size, 4 + count * 16);
        if (BinaryPrimitives.ReadUInt16LittleEndian(table) != count || BinaryPrimitives.ReadUInt16LittleEndian(table[2..]) != 0xAE)
        {
            throw new InvalidDataException("Invalid Kjata crystal face group.");
        }
        var faces = ImmutableArray.CreateBuilder<Ff7BattleKjataFace>(count);
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> row = table.Slice(4 + i * 16, 16);
            Vector3 a = Vertex(row);
            Vector3 b = Vertex(row[2..]);
            Vector3 c = Vertex(row[4..]);
            if (BinaryPrimitives.ReadUInt16LittleEndian(row[10..]) != 0x3FF0 && (a != b || b != c))
            {
                throw new InvalidDataException("Invalid Kjata crystal texture page.");
            }
            Vector3 mean = (a + b + c) / 3;
            Vector3 center = new((int)mean.X, (int)mean.Y, (int)mean.Z);
            Vector3 normal = Vector3.Cross(c - b, b - a);
            while (Math.Abs(normal.X) > 16384 || Math.Abs(normal.Y) > 16384 || Math.Abs(normal.Z) > 16384)
            {
                normal = new((int)normal.X >> 1, (int)normal.Y >> 1, (int)normal.Z >> 1);
            }
            float factor = normal == Vector3.Zero ? 0 : 4096f / normal.Length();
            short Offset(float n) => (short)((int)((double)n * factor) * 2000 >> 12);
            faces.Add(new(new(a - center, new(row[8], row[9])), new(b - center, new(row[12], row[13])), new(c - center, new(row[14], row[15])), center, new(Offset(normal.X), Offset(normal.Y), Offset(normal.Z)), row[6]));
        }
        return faces.MoveToImmutable();

        Vector3 Vertex(ReadOnlySpan<byte> row)
        {
            int offset = BinaryPrimitives.ReadUInt16LittleEndian(row);
            if ((offset & 7) != 0 || offset >= size)
            {
                throw new InvalidDataException("Invalid Kjata crystal vertex index.");
            }
            return vertices[offset / 8];
        }
    }
}
