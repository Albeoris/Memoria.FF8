using System.Numerics;

namespace Memoria.FF9.Formats;

/// <summary>World polygon code stored in the X component of the first vertex tangent.</summary>
public readonly record struct WorldTerrain(ushort Code)
{
    public int EventId => Code >> 14;
    public int AreaId => Code >> 8 & 63;
    public int Topography => Code >> 2 & 63;
    public int Flags => Code & 3;
}

/// <summary>Absolute world coordinates in Unity units. X increases east and Z decreases south.</summary>
public readonly record struct WorldLocation(Vector3 Position, WorldTerrain Terrain, int BlockIndex, int Layer, int Triangle)
{
    public int CellX => (int)(Position.X / WorldGrid.CellSize);
    public int CellY => (int)(-Position.Z / WorldGrid.CellSize);
    public int EventTag => Terrain.EventId == 0 ? 0 : 0x8000 | CellY << 8 | CellX << 2 | Terrain.EventId;
}

public static class WorldGrid
{
    public const int Columns = 24;
    public const int Rows = 20;
    public const int BlockSize = 64;
    public const int CellSize = BlockSize / 2;
    public const int FixedPointScale = 256;
    public const int Width = Columns * BlockSize;
    public const int Depth = Rows * BlockSize;

    public static Vector2 Wrap(float x, float z)
    {
        if (!float.IsFinite(x))
        {
            throw new ArgumentOutOfRangeException(nameof(x));
        }
        if (!float.IsFinite(z))
        {
            throw new ArgumentOutOfRangeException(nameof(z));
        }
        x %= Width;
        z %= Depth;
        if (x < 0)
        {
            x += Width;
        }
        if (z > 0)
        {
            z -= Depth;
        }
        return new Vector2(x == Width ? 0 : x, z == -Depth ? 0 : z);
    }
}

/// <summary>A triangle list in block-local coordinates, retaining the native triangle and UV ordering.</summary>
public sealed class WorldMesh
{
    public string Name { get; }
    public Vector3[] Vertices { get; }
    public Vector3[] Normals { get; init; } = [];
    public bool Visible { get; init; } = true;
    public Vector2[] Uvs { get; }
    public int[] Indices { get; }
    public WorldTerrain[] Terrain { get; }

    public WorldMesh(string name, Vector3[] vertices, Vector2[] uvs, int[] indices, ReadOnlySpan<Vector4> tangents)
    {
        if (vertices.Length == 0 || vertices.Length != uvs.Length || vertices.Length != tangents.Length || indices.Length == 0 || indices.Length % 3 != 0)
        {
            throw new InvalidDataException($"Invalid world mesh channels in '{name}'.");
        }
        Name = name;
        Vertices = vertices;
        Uvs = uvs;
        Indices = indices;
        Terrain = new WorldTerrain[indices.Length / 3];
        for (int i = 0; i < indices.Length; i++)
        {
            int index = indices[i];
            if ((uint)index >= vertices.Length)
            {
                throw new InvalidDataException($"Invalid vertex index in '{name}'.");
            }
            if (i % 3 == 0)
            {
                float value = tangents[index].X;
                if (value is < 0 or > ushort.MaxValue || value != MathF.Truncate(value))
                {
                    throw new InvalidDataException($"Invalid world polygon code in '{name}'.");
                }
                Terrain[i / 3] = new WorldTerrain((ushort)value);
            }
        }
    }

    /// <summary>Returns the first downward ray hit in stored order. Actor placement also tests surfaces excluded from ordinary movement.</summary>
    public bool TryProject(float x, float z, out int triangle, out float height, bool verifyPlacement = false, bool flying = false, float rayOrigin = float.PositiveInfinity)
    {
        if (!float.IsFinite(x) || !float.IsFinite(z))
        {
            throw new ArgumentException("World projection coordinates must be finite.");
        }

        for (int i = 0; i < Terrain.Length; i++)
        {
            // The player omits these polygon codes from ordinary world raycasts.
            if (!verifyPlacement && Terrain[i].Code is (4078 or 4088 or 2040))
            {
                continue;
            }

            Vector3 a = Vertices[Indices[i * 3]];
            Vector3 b = Vertices[Indices[i * 3 + 1]];
            Vector3 c = Vertices[Indices[i * 3 + 2]];
            if (x < MathF.Min(a.X, MathF.Min(b.X, c.X)) || x > MathF.Max(a.X, MathF.Max(b.X, c.X)) ||
                z < MathF.Min(a.Z, MathF.Min(b.Z, c.Z)) || z > MathF.Max(a.Z, MathF.Max(b.Z, c.Z)))
            {
                continue;
            }

            Vector3 ab = b - a;
            Vector3 ac = c - a;
            Vector3 normal = Vector3.Cross(ab, ac);
            if (verifyPlacement ? MathF.Abs(normal.Y) < 1e-8f : normal.Y <= 0.1f * normal.Length())
            {
                continue;
            }

            float dx = x - a.X;
            float dz = z - a.Z;
            float u = dz * ac.X - dx * ac.Z;
            float v = dx * ab.Z - dz * ab.X;
            if (normal.Y > 0 ? u < 0 || v < 0 || u + v > normal.Y : u > 0 || v > 0 || u + v < normal.Y)
            {
                continue;
            }
            float hit = a.Y - (normal.X * dx + normal.Z * dz) / normal.Y;
            if (hit > rayOrigin)
            {
                continue;
            }
            // This volume blocks the rest of its mesh for non-flying controllers.
            if (!flying && Terrain[i].Code == 12782)
            {
                break;
            }
            triangle = i;
            height = hit;
            return true;
        }
        triangle = -1;
        height = 0;
        return false;
    }
}
