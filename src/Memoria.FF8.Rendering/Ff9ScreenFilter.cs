using System.Numerics;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

internal static class Ff9ScreenFilter
{
    internal static void Draw(ITriangleRenderer renderer, ScreenFade? filter, int frame, Vector2 origin, Vector2 size)
    {
        if (filter is not { } fade)
        {
            return;
        }
        Vector3 color = fade.Sample(frame) / 255;
        if (color == Vector3.Zero)
        {
            return;
        }
        TriangleBlend blend = (fade.Mode & 2) != 0 ? TriangleBlend.Subtract : TriangleBlend.Add;
        TriangleMaterial material = new(null, blend, TriangleDepthComparison.Always, false);
        TrianglePrimitives.Quad(renderer, origin, size, 0, new Vector4(color, 1), material, Vector2.One);
    }
}
