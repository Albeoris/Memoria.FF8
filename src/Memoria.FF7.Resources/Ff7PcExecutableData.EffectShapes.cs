using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed partial class Ff7PcExecutableData
{
    private static ReadOnlySpan<byte> ReadEffectVertexMap(PcPolygonModel model, int count, int sourceCount)
    {
        ReadOnlySpan<byte> raw = model.Raw.Span;
        if (model.Vertices.Count != count || raw.Length < 128 + count * 4 || BinaryPrimitives.ReadInt32LittleEndian(raw[60..]) != 1)
        {
            throw new InvalidDataException("FFVII animated effect requires an original model vertex map.");
        }
        ReadOnlySpan<byte> indices = raw[^(count * 4)..];
        for (int i = 0; i < count; i++)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(indices[(i * 4)..]) >= sourceCount)
            {
                throw new InvalidDataException("FFVII animated effect model references an invalid displacement.");
            }
        }
        return indices;
    }

    private static ImmutableArray<Vector3> ReadEffectShapes(Ff7Installation installation, PcPolygonModel model, uint tableAddress, int sourceCount, int count, int poses)
    {
        ArgumentNullException.ThrowIfNull(model);
        ReadOnlySpan<byte> indices = ReadEffectVertexMap(model, count, sourceCount);
        Ff7PcExecutableImage image = GetNativeImage(installation);
        ReadOnlySpan<byte> table = image.ReadVirtual(tableAddress, poses * 4);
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
