using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Resources;

public readonly record struct Ff7BattleTitanCorner(int Index, Vector2 Uv, Vector3 Color);
public readonly record struct Ff7BattleTitanFace(Ff7BattleTitanCorner A, Ff7BattleTitanCorner B, Ff7BattleTitanCorner C, Ff7BattleTitanCorner D, Vector3 Velocity)
{
    public bool Quad => D.Index >= 0;
}

public sealed record Ff7BattleTitanMesh(ImmutableArray<Vector3> Vertices, ImmutableArray<Ff7BattleTitanFace> Faces);
public sealed record Ff7BattleTitanTerrain(Ff7BattleTitanMesh Ground, ImmutableArray<Vector3> Raised, Ff7BattleTitanMesh Slab, Ff7BattleTitanMesh Pit, Ff7BattleTitanMesh Stone);

public sealed partial class Ff7PcExecutableData
{
    public static Ff7BattleTitanTerrain LoadBattleTitan(Ff7Installation installation)
    {
        Ff7PcExecutableImage image = GetNativeImage(installation);
        ImmutableArray<Vector3> raised = ReadEffectPositions(image.ReadVirtual(0x8C6758, 101 * 8));
        return new(Read(0x8C4B78, 101, 171, 0), raised, Read(0x8C6A80, 108, 196, 8), Read(0x8C8B30, 32, 31, 0, true), Read(0x8C9230, 5, 6, 0));

        Ff7BattleTitanMesh Read(uint address, int vertices, int triangles, int quads, bool colored = false)
        {
            int length = BinaryPrimitives.ReadInt32LittleEndian(image.ReadVirtual(address, 4));
            if (length != vertices * 8)
            {
                throw new InvalidDataException("Invalid Titan terrain vertex count.");
            }
            ImmutableArray<Vector3> points = ReadEffectPositions(image.ReadVirtual(address + 4, length));
            uint start = address + 4 + (uint)length;
            if (colored)
            {
                start += 8;
            }
            int stride = colored ? 20 : 16;
            ReadOnlySpan<byte> table = image.ReadVirtual(start, 8 + triangles * stride + quads * 20);
            if (BinaryPrimitives.ReadInt16LittleEndian(table) != triangles || BinaryPrimitives.ReadInt16LittleEndian(table[(4 + triangles * stride)..]) != quads)
            {
                throw new InvalidDataException("Invalid Titan terrain face counts.");
            }
            ImmutableArray<Ff7BattleTitanFace>.Builder faces = ImmutableArray.CreateBuilder<Ff7BattleTitanFace>(triangles + quads);
            for (int i = 0; i < triangles + quads; i++)
            {
                bool quad = i >= triangles;
                ReadOnlySpan<byte> row = quad ? table.Slice(8 + triangles * stride + (i - triangles) * 20, 20) : table.Slice(4 + i * stride, stride);
                Ff7BattleTitanCorner a = Corner(row, 0, 8);
                Ff7BattleTitanCorner b = Corner(row, 1, 12);
                Ff7BattleTitanCorner c = Corner(row, 2, colored ? 16 : 14);
                Ff7BattleTitanCorner d = quad ? Corner(row, 3, 16) : new(-1, default, default);
                Vector3 speed = default;
                if (vertices == raised.Length)
                {
                    Vector3 normal = Vector3.Cross(raised[b.Index] - raised[a.Index], raised[c.Index] - raised[a.Index]);
                    while (Math.Abs(normal.X) > 16384 || Math.Abs(normal.Y) > 16384 || Math.Abs(normal.Z) > 16384)
                    {
                        normal = new((int)normal.X >> 1, (int)normal.Y >> 1, (int)normal.Z >> 1);
                    }
                    if (normal.LengthSquared() > 0)
                    {
                        Vector3 unit = normal * (4096f / normal.Length());
                        speed = new(Component(unit.X), Component(unit.Y), Component(unit.Z));
                    }
                }
                faces.Add(new(a, b, c, d, speed));

                Ff7BattleTitanCorner Corner(ReadOnlySpan<byte> source, int corner, int offset)
                {
                    int vertex = BinaryPrimitives.ReadUInt16LittleEndian(source[(corner * 2)..]);
                    if ((vertex & 7) != 0 || vertex >= length)
                    {
                        throw new InvalidDataException("Invalid Titan terrain vertex reference.");
                    }
                    Vector2 uv = colored ? default : new(source[offset] / 192f, source[offset + 1] / 256f);
                    Vector3 color = colored ? new Vector3(source[offset], source[offset + 1], source[offset + 2]) / 255f : new Vector3(source[quad ? 18 : 6] / 128f);
                    return new(vertex / 8, uv, color);
                }
            }
            return new(points, faces.MoveToImmutable());
        }

        static int Component(float value) => (-(int)value * 200) >> 12;
    }
}
