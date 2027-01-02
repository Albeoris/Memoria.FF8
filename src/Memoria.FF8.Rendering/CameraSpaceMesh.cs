using System.Numerics;

namespace Memoria.FF8.Rendering;

/// <summary>Transforms indexed mesh vertices once per submission. The next transform reuses the same storage.</summary>
internal sealed class CameraSpaceMesh
{
    private CameraSpaceVertex[] vertices = [];

    public ReadOnlySpan<CameraSpaceVertex> Transform(ReadOnlySpan<Vector3> positions, ReadOnlySpan<Vector2> uvs, Matrix4x4 matrix, Vector4? color, Vector2 scale, Vector2 offset, bool flipV = false, Vector4[]? colors = null)
    {
        if (positions.Length != uvs.Length)
        {
            throw new ArgumentException("Expected one texture coordinate per vertex.", nameof(uvs));
        }
        if (vertices.Length < positions.Length)
        {
            vertices = new CameraSpaceVertex[positions.Length];
        }
        for (int i = 0; i < positions.Length; i++)
        {
            Vector2 uv = uvs[i] * scale + offset;
            if (flipV)
            {
                uv.Y = 1 - uv.Y;
            }
            vertices[i] = new CameraSpaceVertex(Vector3.Transform(positions[i], matrix), uv, colors is null ? color : colors[i] * (color ?? Vector4.One));
        }
        return vertices.AsSpan(0, positions.Length);
    }

    public static void Draw(ITriangleRenderer renderer, ReadOnlySpan<CameraSpaceVertex> vertices, ReadOnlySpan<int> indices, int width, int height, float focal, TriangleMaterial material, bool cull, bool affine)
    {
        for (int i = 0; i < indices.Length; i += 3)
        {
            CameraSpaceTriangleSubmission.Draw(renderer, vertices[indices[i]], vertices[indices[i + 1]], vertices[indices[i + 2]], width, height, focal, material, cull: cull, clockwiseFront: true, affine: affine);
        }
    }
}
