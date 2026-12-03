using System.Numerics;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

/// <summary>Original stored shape/yaw with canonical raw anchor and selected ground elevation.</summary>
public readonly record struct NativeWorldShadowDraw(byte ShapeId, Vector3 Anchor, short NativeYaw, float GroundHeight, float Scale = 1)
{
    public WorldRenderObjectId? ObjectId { get; init; }
    /// <summary>Fractional native yaw units before the shape-specific correction; absent at logical endpoints.</summary>
    public float? PresentationYaw { get; init; }
}
public readonly record struct WorldShadowVertex(Vector3 Position, Vector2 Uv);
public readonly record struct WorldShadowTriangle(WorldShadowVertex A, WorldShadowVertex B, WorldShadowVertex C);
public sealed record WorldShadowGeometry(int TextureMember, IReadOnlyList<WorldShadowTriangle> Triangles);

public static class WorldShadowPresentation
{
    public static WorldShadowGeometry Create(NativeWorldShadowDraw draw, NativeWorldContactShape shape)
    {
        WorldShadowTriangle[] triangles = new WorldShadowTriangle[TriangleCount];
        int texture = Write(draw, shape, triangles);
        return new(texture, Array.AsReadOnly(triangles));
    }

    internal const int TriangleCount = 4;

    internal static int Write(NativeWorldShadowDraw draw, NativeWorldContactShape shape, Span<WorldShadowTriangle> triangles)
    {
        if (!float.IsFinite(draw.GroundHeight) || !float.IsFinite(draw.Scale) || draw.Scale <= 0 || draw.PresentationYaw is float presentedYaw && !float.IsFinite(presentedYaw))
        {
            throw new ArgumentOutOfRangeException(nameof(draw));
        }
        int length = shape.Length;
        int width = shape.Width;
        (Vector3 First, Vector3 Second, Vector3 Third, Vector3 Fourth) corners = shape.Kind switch
        {
            1 or 4 => (new(-(length >> 1), 0, width >> 1), new(length >> 1, 0, width >> 1), new(length >> 1, 0, -(width >> 1)), new(-(length >> 1), 0, -(width >> 1))),
            2 => (new(-length, 0, width >> 1), new(0, 0, width >> 1), new(0, 0, -(width >> 1)), new(-length, 0, -(width >> 1))),
            3 => (new(-(length >> 2), 0, -(width >> 1)), new(-(length >> 1), 0, width >> 1), new(length >> 1, 0, width >> 1), new(length >> 2, 0, -(width >> 1))),
            _ => throw new NotSupportedException($"Unsupported native world shadow contact kind {shape.Kind}.")
        };
        float yaw = draw.PresentationYaw is float presented ? presented + WorldStaticModelTransform.AllocationYaw(draw.ShapeId, 0) : WorldStaticModelTransform.AllocationYaw(draw.ShapeId, draw.NativeYaw);
        Matrix4x4 rotation = Matrix4x4.CreateRotationY(yaw * MathF.Tau / 4096);
        Vector3 World(Vector3 point)
        {
            Vector3 native = Vector3.Transform(point * draw.Scale, rotation);
            return new(draw.Anchor.X + native.X, draw.GroundHeight, draw.Anchor.Z - native.Z);
        }
        Vector3 a = World(corners.First);
        Vector3 b = World(corners.Second);
        Vector3 c = World(corners.Third);
        Vector3 d = World(corners.Fourth);
        Vector3 ab = (a + b) / 2;
        Vector3 cd = (c + d) / 2;
        WriteQuad(triangles, b, c, ab, cd, 0);
        WriteQuad(triangles[2..], ab, cd, a, d, 8);
        int entity = NativeTrainWorldObject.ClassifyShape(draw.ShapeId);
        return entity is >= 32 and <= 40 or 132 ? 13 : 12;
    }

    private static void WriteQuad(Span<WorldShadowTriangle> triangles, Vector3 topLeft, Vector3 topRight, Vector3 bottomLeft, Vector3 bottomRight, int textureY)
    {
        WorldShadowVertex tl = new(topLeft, new Vector2(0.5f / 16, (textureY + 0.5f) / 16));
        WorldShadowVertex tr = new(topRight, new Vector2(15.5f / 16, (textureY + 0.5f) / 16));
        WorldShadowVertex bl = new(bottomLeft, new Vector2(0.5f / 16, (textureY + 7.5f) / 16));
        WorldShadowVertex br = new(bottomRight, new Vector2(15.5f / 16, (textureY + 7.5f) / 16));
        triangles[0] = new(tl, tr, bl);
        triangles[1] = new(bl, tr, br);
    }
}
