using System.Numerics;

namespace Memoria.FF8.Rendering;

public readonly record struct WorldTerrainVertex(Vector3 Position, Vector2 Uv, Vector3 Normal = default, float Deform = 0);
public readonly record struct Ff7WorldTriangleMetadata(Vector3 Next, Vector3 Last, float Corner);

/// <summary>Immutable geometry in WMX/16 units, retained across camera changes.</summary>
public sealed class WorldTerrainMesh
{
    public WorldTerrainMesh(WorldTerrainVertex[] vertices) : this(vertices, new object())
    {
    }

    internal WorldTerrainMesh(WorldTerrainVertex[] vertices, object cacheIdentity)
    {
        Vertices = vertices;
        CacheIdentity = cacheIdentity;
    }

    /// <summary>Stable identity for the uploaded vertices, with no reference to their managed storage.</summary>
    public object CacheIdentity { get; }
    public ReadOnlyMemory<WorldTerrainVertex> Vertices { get; }
    public ReadOnlyMemory<Ff7WorldTriangleMetadata> Ff7Triangles { get; init; }
}

public readonly record struct WorldTerrainView(Matrix4x4 View, Vector3 Offset, float Focal, bool NativeCurvature)
{
    public Ff7WorldTerrainView? Ff7 { get; init; }
}

public readonly record struct Ff7WorldTerrainView(float CenterY, int CurvatureThreshold, Vector3? BridgeAxis, float OffsetX = 0, bool Underwater = false)
{
    public Vector2? NativeTextureSize { get; init; }
}

/// <summary>Optional hardware transformation, horizon curvature and clipping for retained terrain geometry.</summary>
public interface IWorldTerrainRenderer
{
    void DrawTerrain(WorldTerrainMesh mesh, in WorldTerrainView view, in TriangleMaterial material, int startVertex = 0, int vertexCount = -1);
}
