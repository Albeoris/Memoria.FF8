using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed partial class Ff7PcExecutableData
{
    private static ReadOnlySpan<byte> ReadSuperNovaVertexMap(PcPolygonModel model, int count, int sourceCount)
    {
        ReadOnlySpan<byte> raw = model.Raw.Span;
        if (model.Vertices.Count != count || raw.Length < 128 + count * 4 || BinaryPrimitives.ReadInt32LittleEndian(raw[60..]) != 1)
        {
            throw new InvalidDataException("FFVII Super Nova requires an original model vertex map.");
        }
        ReadOnlySpan<byte> indices = raw[^(count * 4)..];
        for (int i = 0; i < count; i++)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(indices[(i * 4)..]) >= sourceCount)
            {
                throw new InvalidDataException("FFVII Super Nova model references an invalid displacement.");
            }
        }
        return indices;
    }

    public static ImmutableArray<Vector3> LoadBattleSuperNovaSun(Ff7Installation installation, PcPolygonModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        const int sourceCount = 624;
        const int count = 640;
        const int poses = 8;
        ReadOnlySpan<byte> indices = ReadSuperNovaVertexMap(model, count, sourceCount);
        Ff7PcExecutableImage image = GetNativeImage(installation);
        ReadOnlySpan<byte> table = image.ReadVirtual(0x7D7790, poses * 4);
        ImmutableArray<Vector3>.Builder vertices = ImmutableArray.CreateBuilder<Vector3>(poses * count);
        for (int pose = 0; pose < poses; pose++)
        {
            uint address = BinaryPrimitives.ReadUInt32LittleEndian(table[(pose * 4)..]);
            ReadOnlySpan<byte> points = image.ReadVirtual(address, sourceCount * 8);
            for (int i = 0; i < count; i++)
            {
                int index = BinaryPrimitives.ReadInt32LittleEndian(indices[(i * 4)..]);
                ReadOnlySpan<byte> p = points[(index * 8)..];
                vertices.Add(new(BinaryPrimitives.ReadInt16LittleEndian(p), BinaryPrimitives.ReadInt16LittleEndian(p[2..]), BinaryPrimitives.ReadInt16LittleEndian(p[4..])));
            }
        }
        return vertices.MoveToImmutable();
    }
}
