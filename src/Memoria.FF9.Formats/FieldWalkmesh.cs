using System.Buffers.Binary;
using System.Numerics;

namespace Memoria.FF9.Formats;

public readonly record struct FieldLocation(int TriangleIndex, int FloorIndex, Vector3 Position);

public readonly record struct FieldIndices(int A, int B, int C)
{
    internal static FieldIndices Read(ReadOnlySpan<byte> data, int offset, int count, string label, bool optional = false)
    {
        int a = FieldNumbers.Index(data.I16(offset), count, label, optional);
        int b = FieldNumbers.Index(data.I16(offset + 2), count, label, optional);
        int c = FieldNumbers.Index(data.I16(offset + 4), count, label, optional);
        return new FieldIndices(a, b, c);
    }
}

public readonly record struct FieldTriangle(int Flags, int Data, int FloorIndex, int NormalIndex, FieldIndices Vertices, FieldIndices Edges, FieldIndices Neighbors, Vector3 Center, int PlaneDistance)
{
    public bool IsWalkable(byte attributeMask = 255, bool player = true)
    {
        int blocked = player ? 0x80 : 0x40;
        return (Flags & 1) != 0 && ((Flags >> 8) & attributeMask & blocked) == 0;
    }
}

public readonly record struct FieldEdge(int Flags, int CloneIndex);
public readonly record struct FieldNormal(int X, int Y, int Z, int ReciprocalY);
public sealed record FieldFloor(int Flags, Vector3 Position, IReadOnlyList<int> Triangles);
public sealed record FieldFloorFrame(int Flags, int Wait, IReadOnlyList<int> Triangles);
public sealed record FieldFloorAnimation(int Flags, int Rate, int Counter, int StartFrame, IReadOnlyList<FieldFloorFrame> Frames);

public sealed partial record FieldWalkmesh(Vector3 Position, Vector3 StartPosition, IReadOnlyList<Vector3> Vertices, IReadOnlyList<FieldTriangle> Triangles, IReadOnlyList<FieldFloor> Floors, IReadOnlyList<FieldEdge> Edges, IReadOnlyList<FieldNormal> Normals, IReadOnlyList<FieldFloorAnimation> Animations)
{
    public static FieldWalkmesh Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < 4 || BinaryPrimitives.ReadUInt32LittleEndian(data) != 0xacdcdead)
        {
            throw new InvalidDataException("Invalid field walkmesh signature.");
        }

        FieldData field = new(data[4..], 60);
        ReadOnlySpan<byte> header = field.Header;
        Vector3[] vertices = ReadVertices(field, header.U16(58), header.U16(56));
        FieldNormal[] normals = ReadNormals(field, header.U16(54), header.U16(52));
        FieldEdge[] edges = ReadEdges(field, header.U16(42), header.U16(40));
        FieldFloor[] floors = ReadFloors(field, header.U16(50), header.U16(48), header.U16(36));
        FieldTriangle[] triangles = ReadTriangles(field, header.U16(38), header.U16(36), vertices.Length, edges.Length, normals.Length, floors.Length);
        FieldFloorAnimation[] animations = ReadAnimations(field, header.U16(46), header.U16(44), triangles.Length);
        return new FieldWalkmesh(header.Position(8), header.Position(26), vertices, triangles, floors, edges, normals, animations);
    }

    private static Vector3[] ReadVertices(FieldData field, int offset, int count)
    {
        ReadOnlySpan<byte> table = field.Table(offset, count, 6);
        Vector3[] vertices = new Vector3[count];
        for (int i = 0; i < count; i++)
        {
            vertices[i] = table.Position(i * 6);
        }

        return vertices;
    }

    private static FieldNormal[] ReadNormals(FieldData field, int offset, int count)
    {
        ReadOnlySpan<byte> table = field.Table(offset, count, 16);
        FieldNormal[] normals = new FieldNormal[count];
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> normal = table.Slice(i * 16, 16);
            normals[i] = new FieldNormal(normal.I32(0), normal.I32(4), normal.I32(8), normal.I32(12));
        }

        return normals;
    }

    private static FieldEdge[] ReadEdges(FieldData field, int offset, int count)
    {
        ReadOnlySpan<byte> table = field.Table(offset, count, 4);
        FieldEdge[] edges = new FieldEdge[count];
        for (int i = 0; i < count; i++)
        {
            edges[i] = new FieldEdge(table.U16(i * 4), table.I16(i * 4 + 2));
        }

        return edges;
    }

    private static FieldTriangle[] ReadTriangles(FieldData field, int offset, int count, int vertexCount, int edgeCount, int normalCount, int floorCount)
    {
        ReadOnlySpan<byte> table = field.Table(offset, count, 40);
        FieldTriangle[] triangles = new FieldTriangle[count];
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> triangle = table.Slice(i * 40, 40);
            int floor = FieldNumbers.Index(triangle.I16(4), floorCount, "floor");
            int normal = FieldNumbers.Index(triangle.I16(6), normalCount, "normal", optional: true);
            FieldIndices vertices = FieldIndices.Read(triangle, 12, vertexCount, "vertex");
            FieldIndices edges = FieldIndices.Read(triangle, 18, edgeCount, "edge", optional: true);
            FieldIndices neighbors = FieldIndices.Read(triangle, 24, count, "neighbor", optional: true);
            triangles[i] = new FieldTriangle(triangle.U16(0), triangle.U16(2), floor, normal, vertices, edges, neighbors, triangle.Position(30), triangle.I32(36));
        }

        return triangles;
    }

    private static FieldFloor[] ReadFloors(FieldData field, int offset, int count, int triangleCount)
    {
        ReadOnlySpan<byte> table = field.Table(offset, count, 32);
        FieldFloor[] floors = new FieldFloor[count];
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> floor = table.Slice(i * 32, 32);
            int[] indices = ReadTriangleList(field, floor.U16(30), floor.U16(28), triangleCount);
            floors[i] = new FieldFloor(floor.U16(0), floor.Position(10), indices);
        }

        return floors;
    }

    private static FieldFloorAnimation[] ReadAnimations(FieldData field, int offset, int count, int triangleCount)
    {
        ReadOnlySpan<byte> table = field.Table(offset, count, 16);
        FieldFloorAnimation[] animations = new FieldFloorAnimation[count];
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> animation = table.Slice(i * 16, 16);
            int frameCount = animation.U16(2);
            ReadOnlySpan<byte> sequence = field.Table(animation.I32(12), frameCount, 8);
            FieldFloorFrame[] frames = new FieldFloorFrame[frameCount];
            for (int j = 0; j < frameCount; j++)
            {
                ReadOnlySpan<byte> frame = sequence.Slice(j * 8, 8);
                int[] indices = ReadTriangleList(field, frame.U16(6), frame.U16(4), triangleCount);
                frames[j] = new FieldFloorFrame(frame.U16(0), frame.I16(2), indices);
            }

            animations[i] = new FieldFloorAnimation(animation.U16(0), animation.I16(4), animation.U16(6), animation.I32(8), frames);
        }

        return animations;
    }

    private static int[] ReadTriangleList(FieldData field, int offset, int count, int triangleCount)
    {
        ReadOnlySpan<byte> table = field.Table(offset, count, 4);
        int[] indices = new int[count];
        for (int i = 0; i < count; i++)
        {
            indices[i] = FieldNumbers.Index(table.I32(i * 4), triangleCount, "triangle");
        }

        return indices;
    }
}
