using System.Buffers.Binary;
using System.Numerics;

namespace Memoria.FF9.Formats;

public readonly record struct WorldPackedVertex(short X, short Y, short Z, ushort Attribute)
{
    public Vector3 Position => new Vector3(X, -Y, Z) / WorldGrid.FixedPointScale;
}

public readonly record struct WorldPackedFace(byte A, byte B, byte C, byte Flags, Vector2 UvA, Vector2 UvB, Vector2 UvC, ushort Palette, ushort Page, WorldTerrain Terrain);

/// <summary>One model in an NWP sector range or the shared world pack. Offsets in all parts are model-relative.</summary>
public readonly ref struct WorldPackedModel
{
    private readonly ReadOnlySpan<byte> data;

    public int PartCount => data[0];
    public byte Flags => data[1];
    public ushort Id => BinaryPrimitives.ReadUInt16LittleEndian(data[2..]);

    public WorldPackedModel(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 8 || bytes[0] == 0)
        {
            throw new InvalidDataException("Missing packed world model.");
        }
        int length = BinaryPrimitives.ReadInt32LittleEndian(bytes[4..]);
        int next = 8 + bytes[0] * 4;
        if (length < next || length > bytes.Length || bytes[length..].ContainsAnyExcept((byte)0))
        {
            throw new InvalidDataException("Invalid packed world model length.");
        }
        data = bytes[..length];
        for (int i = 0; i < PartCount; i++)
        {
            if (Offset(i) != next)
            {
                throw new InvalidDataException($"Invalid packed world part offset {i}.");
            }
            WorldModelPart part = this[i];
            next = part.End;
        }
        if (data[next..].ContainsAnyExcept((byte)0))
        {
            throw new InvalidDataException("Unexpected packed world model data.");
        }
    }

    private int Offset(int index) => BinaryPrimitives.ReadInt32LittleEndian(data[(8 + index * 4)..]);

    public WorldModelPart this[int index]
    {
        get
        {
            if ((uint)index >= PartCount)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }
            Vector3 origin = PartCount == 4 ? new Vector3(index % 2 * WorldGrid.CellSize, 0, -(index / 2) * WorldGrid.CellSize) : Vector3.Zero;
            return new WorldModelPart(data, Offset(index), origin);
        }
    }
}

public readonly ref struct WorldModelPart
{
    private readonly ReadOnlySpan<byte> vertices;
    private readonly ReadOnlySpan<byte> faces;

    public byte Id { get; }
    public Vector3 Origin { get; }
    public int VertexCount => vertices.Length / 8;
    public int FaceCount => faces.Length / 16;
    public ReadOnlySpan<byte> Attributes { get; }
    internal int End { get; }

    internal WorldModelPart(ReadOnlySpan<byte> data, int offset, Vector3 origin)
    {
        if (offset < 0 || offset > data.Length - 12)
        {
            throw new InvalidDataException("Truncated world model part.");
        }
        Origin = origin;
        ReadOnlySpan<byte> header = data[offset..];
        int vertexCount = header[0];
        Id = header[1];
        int faceCount = BinaryPrimitives.ReadUInt16LittleEndian(header[2..]);
        int positions = BinaryPrimitives.ReadInt32LittleEndian(header[4..]);
        int triangles = BinaryPrimitives.ReadInt32LittleEndian(header[8..]);
        if (positions < offset + 12 || positions > data.Length - vertexCount * 8 || triangles != positions + vertexCount * 8 || triangles > data.Length - faceCount * 16)
        {
            throw new InvalidDataException("Invalid world model part buffers.");
        }
        Attributes = data[(offset + 12)..positions];
        vertices = data[positions..triangles];
        End = triangles + faceCount * 16;
        faces = data[triangles..End];
    }

    public WorldPackedVertex Vertex(int index)
    {
        if ((uint)index >= VertexCount)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }
        ReadOnlySpan<byte> data = vertices[(index * 8)..];
        return new WorldPackedVertex(BinaryPrimitives.ReadInt16LittleEndian(data), BinaryPrimitives.ReadInt16LittleEndian(data[2..]), BinaryPrimitives.ReadInt16LittleEndian(data[4..]), BinaryPrimitives.ReadUInt16LittleEndian(data[6..]));
    }

    public WorldPackedFace Face(int index)
    {
        if ((uint)index >= FaceCount)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }
        ReadOnlySpan<byte> data = faces[(index * 16)..];
        if (data[0] >= VertexCount || data[1] >= VertexCount || data[2] >= VertexCount)
        {
            throw new InvalidDataException($"Invalid packed world triangle {index}.");
        }
        Vector2 a = new(data[4], data[5]);
        Vector2 b = new(data[8], data[9]);
        Vector2 c = new(data[12], data[13]);
        WorldTerrain terrain = new(BinaryPrimitives.ReadUInt16LittleEndian(data[14..]));
        return new WorldPackedFace(data[0], data[1], data[2], data[3], a, b, c, BinaryPrimitives.ReadUInt16LittleEndian(data[6..]), BinaryPrimitives.ReadUInt16LittleEndian(data[10..]), terrain);
    }
}
