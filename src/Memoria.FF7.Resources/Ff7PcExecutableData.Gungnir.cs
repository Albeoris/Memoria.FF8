using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public readonly record struct Ff7BattleGungnirVertex(Vector3 End, Vector3 Delta)
{
    public Vector3 Interpolate(int phase)
    {
        int weight = 4096 - phase;
        return End + new Vector3((int)Delta.X * weight >> 12, (int)Delta.Y * weight >> 12, (int)Delta.Z * weight >> 12);
    }
}

public sealed partial class Ff7PcExecutableData
{
    public static ImmutableArray<Ff7BattleGungnirVertex> LoadBattleGungnirSky(Ff7Installation installation, PcPolygonModel model, int resource)
    {
        (uint first, uint second) = resource switch
        {
            0 => (0x7FFE08u, 0x8029B8u),
            1 => (0x8013E0u, 0x803078u),
            _ => throw new ArgumentOutOfRangeException(nameof(resource))
        };
        const int count = 216;
        ReadOnlySpan<byte> indices = ReadEffectVertexMap(model, count, count);
        Ff7PcExecutableImage image = GetNativeImage(installation);
        ReadOnlySpan<byte> start = image.ReadVirtual(first, 4 + count * 8);
        ReadOnlySpan<byte> end = image.ReadVirtual(second, count * 8);
        if (BinaryPrimitives.ReadInt32LittleEndian(start) != count * 8)
        {
            throw new InvalidDataException("FFVII Gungnir sky vertex bank differs from the original mesh.");
        }
        var vertices = ImmutableArray.CreateBuilder<Ff7BattleGungnirVertex>(count);
        for (int i = 0; i < count; i++)
        {
            int offset = 8 * BinaryPrimitives.ReadInt32LittleEndian(indices[(i * 4)..]);
            Vector3 point = ReadPoint(end[offset..]);
            vertices.Add(new(point, ReadPoint(start[(4 + offset)..]) - point));
        }
        return vertices.MoveToImmutable();

        static Vector3 ReadPoint(ReadOnlySpan<byte> data)
        {
            return new(BinaryPrimitives.ReadInt16LittleEndian(data), BinaryPrimitives.ReadInt16LittleEndian(data[2..]), BinaryPrimitives.ReadInt16LittleEndian(data[4..]));
        }
    }
}
