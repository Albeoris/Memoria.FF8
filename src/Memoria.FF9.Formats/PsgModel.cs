using System.Buffers.Binary;
using System.Numerics;

namespace Memoria.FF9.Formats;

public readonly record struct PsgBone(int Parent, short Length);
public readonly record struct PsgVertex(int Bone, Vector3 Position, ushort Attribute);
public readonly record struct PsgCorner(int Vertex, Vector2 Uv);
public readonly record struct PsgFace(PsgCorner A, PsgCorner B, PsgCorner C, PsgCorner? D, byte Texture, Vector3 Color, byte Flags);
public sealed record PsgMesh(PsgVertex[] Vertices, PsgFace[] Faces);

/// <summary>Unrelocated effect geometry. The part offsets are relative to the start of the model.</summary>
public sealed record PsgModel(PsgBone[] Bones, PsgMesh[] Meshes, int Length)
{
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
            int quads = Word(part + 2);
            int triangles = Word(part + 4);
            if (data.Span.Slice(part + 6, 12).ContainsAnyExcept((byte)0))
            {
                throw new NotSupportedException("Unsupported PSG primitive layout.");
            }

            int counts = Offset(part + 20);
            int positions = Offset(part + 24);
            int faces = Offset(part + 28);
            int uvs = Offset(part + 32);
            int limit = Offset(part + 36);
            int corners = quads * 4 + triangles * 3;
            if (counts != end || positions != Align(counts + 2 * bones.Length) || faces < positions || (faces - positions) % 8 != 0 ||
                uvs != faces + 24L * quads + 20L * triangles || limit != Align(uvs + corners * 2) || limit > data.Length)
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

            PsgFace[] polygons = new PsgFace[quads + triangles];
            int record = faces;
            for (int j = 0; j < polygons.Length; j++)
            {
                bool quad = j < quads;
                int rgb = record + (quad ? 16 : 8);
                Vector3 color = new(data.Span[rgb], data.Span[rgb + 1], data.Span[rgb + 2]);
                byte texture = data.Span[record + (quad ? 19 : 6)];
                byte flags = data.Span[record + (quad ? 21 : 18)];
                polygons[j] = new PsgFace(Corner(0), Corner(1), Corner(2), quad ? Corner(3) : null, texture, color, flags);
                record += quad ? 24 : 20;

                PsgCorner Corner(int index)
                {
                    int vertex = Word(record + 2 * index);
                    int uv = Word(record + (quad ? 8 : 12) + 2 * index);
                    if (vertex >= vertexCount || uv >= corners)
                    {
                        throw new InvalidDataException("PSG polygon index outside its part.");
                    }
                    int offset = uvs + uv * 2;
                    return new PsgCorner(vertex, new Vector2(data.Span[offset], data.Span[offset + 1]));
                }
            }
            parts[i] = new PsgMesh(vertices, polygons);
            end = limit;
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
