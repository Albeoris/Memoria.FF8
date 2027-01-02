using System.Buffers.Binary;
using System.Numerics;

namespace Memoria.FF9.Formats;

public readonly record struct PsgBone(int Parent, short Length);
public readonly record struct PsgVertex(int Bone, Vector3 Position, ushort Attribute);
public readonly record struct PsgCorner(int Vertex, Vector2 Uv, Vector3 Color);
public readonly record struct PsgFace(PsgCorner A, PsgCorner B, PsgCorner C, PsgCorner? D, byte? Texture, bool Gouraud, byte Flags);
public sealed record PsgMesh(PsgVertex[] Vertices, PsgFace[] Faces);

/// <summary>Unrelocated effect geometry. The part offsets are relative to the start of the model.</summary>
public sealed record PsgModel(PsgBone[] Bones, PsgMesh[] Meshes, int Length)
{
    // Counts are stored in packet order. Textured records address a shared UV
    // array. Shaded records index RGB words immediately after the aligned UVs.
    private readonly record struct Packet(int Stride, int Corners, int Flags, int? Texture, int? Uv, int? ColorIndices, int? FlatRgb);

    private static readonly Packet[] Packets =
    [
        new(24, 4, 21, 19, 8, null, 16),
        new(20, 3, 18, 6, 12, null, 8),
        new(32, 4, 28, 29, 8, 16, null),
        new(24, 3, 15, 22, 6, 16, null),
        new(24, 4, 20, null, null, 8, null),
        new(20, 3, 19, null, null, 8, null),
        new(16, 4, 13, null, null, null, 8),
        new(12, 3, 11, null, null, null, 8)
    ];

    public static PsgModel Read(ReadOnlyMemory<byte> data)
    {
        if (data.Length < 20 || (data.Span[0] & 1) != 0 || data.Span[2] == 0 || data.Span[3] == 0)
        {
            throw new InvalidDataException("Invalid or relocated PSG header.");
        }

        PsgBone[] bones = new PsgBone[data.Span[2]];
        PsgMesh[] parts = new PsgMesh[data.Span[3]];
        int skeleton = Offset(12);
        int directory = Offset(16);
        int end = directory + parts.Length * 40;
        if (skeleton < 20 || skeleton + 4L * bones.Length != directory || end < directory || end > data.Length)
        {
            throw new InvalidDataException("Invalid PSG skeleton or part directory.");
        }
        for (int i = 0; i < bones.Length; i++)
        {
            int cursor = skeleton + i * 4;
            int parent = i == 0 ? -1 : data.Span[cursor + 3];
            if (parent >= i)
            {
                throw new InvalidDataException($"Invalid parent of PSG bone {i}.");
            }
            bones[i] = new PsgBone(parent, Signed(cursor));
        }

        for (int i = 0; i < parts.Length; i++)
        {
            int part = directory + i * 40;
            int faceCount = 0;
            int faceBytes = 0;
            int uvCount = 0;
            for (int kind = 0; kind < Packets.Length; kind++)
            {
                Packet packet = Packets[kind];
                int count = Word(part + 2 + kind * 2);
                faceCount += count;
                faceBytes += count * packet.Stride;
                if (packet.Uv.HasValue)
                {
                    uvCount += count * packet.Corners;
                }
            }

            int counts = Offset(part + 20);
            int positions = Offset(part + 24);
            int faces = Offset(part + 28);
            int uvs = Offset(part + 32);
            int limit = Offset(part + 36);
            if (counts != end || positions != Align(counts + 2 * bones.Length) || faces < positions || (faces - positions) % 8 != 0 ||
                uvs != faces + (long)faceBytes || limit != Align(uvs + uvCount * 2) || limit > data.Length)
            {
                throw new InvalidDataException($"Invalid extents of PSG part {i}.");
            }
            int vertexCount = (faces - positions) / 8;
            PsgVertex[] vertices = new PsgVertex[vertexCount];
            int written = 0;
            for (int bone = 0; bone < bones.Length; bone++)
            {
                int count = Word(counts + 2 * bone);
                if (count > vertices.Length - written)
                {
                    throw new InvalidDataException("PSG vertex run exceeds its part.");
                }
                for (int j = 0; j < count; j++)
                {
                    int vertex = positions + written * 8;
                    Vector3 position = new(Signed(vertex), Signed(vertex + 2), Signed(vertex + 4));
                    vertices[written++] = new PsgVertex(bone, position, Word(vertex + 6));
                }
            }
            if (written != vertices.Length)
            {
                throw new InvalidDataException("Missing PSG vertex bindings.");
            }

            PsgFace[] polygons = new PsgFace[faceCount];
            int record = faces;
            int faceIndex = 0;
            end = limit;
            for (int kind = 0; kind < Packets.Length; kind++)
            {
                Packet packet = Packets[kind];
                int count = Word(part + 2 + kind * 2);
                for (int face = 0; face < count; face++)
                {
                    byte? texture = packet.Texture is int offset ? data.Span[record + offset] : null;
                    polygons[faceIndex++] = new PsgFace(Corner(0), Corner(1), Corner(2), packet.Corners == 4 ? Corner(3) : null, texture, packet.ColorIndices.HasValue, data.Span[record + packet.Flags]);
                    record += packet.Stride;
                }

                PsgCorner Corner(int index)
                {
                    int vertex = Word(record + 2 * index);
                    if (vertex >= vertexCount)
                    {
                        throw new InvalidDataException("PSG vertex outside its part.");
                    }
                    Vector2 uv = default;
                    if (packet.Uv is int coordinates)
                    {
                        int key = Word(record + coordinates + 2 * index);
                        if (key >= uvCount)
                        {
                            throw new InvalidDataException("PSG texture coordinate outside its part.");
                        }
                        int address = uvs + key * 2;
                        uv = new Vector2(data.Span[address], data.Span[address + 1]);
                    }
                    int rgb;
                    if (packet.ColorIndices is int colors)
                    {
                        int key = Word(record + colors + 2 * index);
                        if (key >= (data.Length - limit) / 4)
                        {
                            throw new InvalidDataException("PSG color outside its part.");
                        }
                        rgb = limit + key * 4;
                        end = Math.Max(end, rgb + 4);
                    }
                    else
                    {
                        rgb = record + packet.FlatRgb!.Value;
                    }
                    return new PsgCorner(vertex, uv, new Vector3(data.Span[rgb], data.Span[rgb + 1], data.Span[rgb + 2]));
                }
            }
            parts[i] = new PsgMesh(vertices, polygons);
        }
        return new PsgModel(bones, parts, end);

        int Offset(int index)
        {
            int value = BinaryPrimitives.ReadInt32LittleEndian(data.Span[index..]);
            if ((uint)value > data.Length)
            {
                throw new InvalidDataException("Invalid PSG offset.");
            }
            return value;
        }

        static long Align(long value) => (value + 3) & ~3L;
        short Signed(int index) => BinaryPrimitives.ReadInt16LittleEndian(data.Span[index..]);
        ushort Word(int index) => BinaryPrimitives.ReadUInt16LittleEndian(data.Span[index..]);
    }
}
