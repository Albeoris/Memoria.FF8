using System.Numerics;

namespace Memoria.FF8.Rendering;

/// <summary>Common screen-space primitives submitted to the selected triangle backend.</summary>
public static class TrianglePrimitives
{
    public static void Quad(ITriangleRenderer renderer, Vector2 origin, Vector2 size, float depth, Vector4 color, TriangleMaterial material, Vector2 uvEnd, Vector2 uvStart = default, bool pointSampleRectangle = false)
    {
        QuadFromCorners(renderer, origin, origin + size, depth, color, material, uvEnd, uvStart, pointSampleRectangle ? size : null);
    }

    internal static void QuadFromCorners(ITriangleRenderer renderer, Vector2 origin, Vector2 end, float depth, Vector4 color, TriangleMaterial material, Vector2 uvEnd, Vector2 uvStart, Vector2? pointSampleSize)
    {
        Vector4 screenRectangle = default;
        Vector4 texelRectangle = default;
        if (pointSampleSize is Vector2 size && material.Texture is { } texture)
        {
            Vector2 textureSize = new(texture.Width, texture.Height);
            screenRectangle = new(origin, size.X, size.Y);
            Vector2 texelOrigin = uvStart * textureSize;
            Vector2 texelSize = (uvEnd - uvStart) * textureSize;
            texelRectangle = new(texelOrigin, texelSize.X, texelSize.Y);
        }
        TriangleVertex a = new(origin, depth, 1, uvStart, color) { TextureScreenRectangle = screenRectangle, TextureTexelRectangle = texelRectangle };
        TriangleVertex b = new(new Vector2(end.X, origin.Y), depth, 1, new Vector2(uvEnd.X, uvStart.Y), color) { TextureScreenRectangle = screenRectangle, TextureTexelRectangle = texelRectangle };
        TriangleVertex c = new(new Vector2(origin.X, end.Y), depth, 1, new Vector2(uvStart.X, uvEnd.Y), color) { TextureScreenRectangle = screenRectangle, TextureTexelRectangle = texelRectangle };
        TriangleVertex d = new(end, depth, 1, uvEnd, color) { TextureScreenRectangle = screenRectangle, TextureTexelRectangle = texelRectangle };
        renderer.Draw(a, b, c, material);
        renderer.Draw(b, d, c, material);
    }
}
