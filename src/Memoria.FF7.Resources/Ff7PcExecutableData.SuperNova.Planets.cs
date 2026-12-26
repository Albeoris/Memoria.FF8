using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public readonly record struct Ff7BattleJupiterVertex(Vector3 Start, Vector3 End)
{
    public Vector3 Interpolate(int phase)
    {
        Vector3 delta = End - Start;
        return Start + new Vector3((int)delta.X * phase >> 8, (int)delta.Y * phase >> 8, (int)delta.Z * phase >> 8);
    }
}

public sealed partial class Ff7PcExecutableData
{
    public static ImmutableArray<Ff7BattleJupiterVertex> LoadBattleSuperNovaJupiter(Ff7Installation installation, PcPolygonModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        const int count = 1080;
        ReadOnlySpan<byte> indices = ReadSuperNovaVertexMap(model, count, count);
        Ff7PcExecutableImage image = GetNativeImage(installation);
        ReadOnlySpan<byte> start = image.ReadVirtual(0x7C5C18, count * 8);
        ReadOnlySpan<byte> end = image.ReadVirtual(0x7C7DD8, count * 8);
        ImmutableArray<Ff7BattleJupiterVertex>.Builder vertices = ImmutableArray.CreateBuilder<Ff7BattleJupiterVertex>(count);
        for (int i = 0; i < count; i++)
        {
            int index = BinaryPrimitives.ReadInt32LittleEndian(indices[(i * 4)..]);
            vertices.Add(new(ReadPoint(start[(index * 8)..]), ReadPoint(end[(index * 8)..])));
        }
        return vertices.MoveToImmutable();

        static Vector3 ReadPoint(ReadOnlySpan<byte> data)
        {
            return new(BinaryPrimitives.ReadInt16LittleEndian(data), BinaryPrimitives.ReadInt16LittleEndian(data[2..]), BinaryPrimitives.ReadInt16LittleEndian(data[4..]));
        }
    }

    public static Ff7BattleSuperNovaFace[] LoadBattleSuperNovaPlanet(Ff7Installation installation, int resource)
    {
        (int address, int vertices, int count) = resource switch
        {
            1 => (0x7C33F0, 258, 512),
            28 => (0x7D3B98, 162, 320),
            29 => (0x7D54C0, 162, 320),
            _ => throw new ArgumentOutOfRangeException(nameof(resource))
        };
        ReadOnlySpan<byte> data = GetNativeImage(installation).ReadVirtual((uint)address, 8 + 8 * vertices + 16 * count);
        if (BinaryPrimitives.ReadInt32LittleEndian(data) != 8 * vertices || BinaryPrimitives.ReadUInt16LittleEndian(data[(4 + 8 * vertices)..]) != count)
        {
            throw new InvalidDataException("Invalid FFVII Super Nova planet geometry.");
        }
        Ff7BattleSuperNovaFace[] faces = Ff7BattleSuperNovaStage.ReadFaces(data);
        if (resource == 28)
        {
            Vector2 page = new(0, 124);
            for (int i = 0; i < faces.Length; i++)
            {
                Ff7BattleSuperNovaFace face = faces[i];
                faces[i] = face with { UvA = face.UvA - page, UvB = face.UvB - page, UvC = face.UvC - page };
            }
        }
        return faces;
    }
}
