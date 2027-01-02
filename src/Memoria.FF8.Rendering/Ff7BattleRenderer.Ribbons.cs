using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private static void DrawRibbonSegment(ITriangleRenderer renderer, CameraView view, Ff7BattleRibbonSegment segment, int halfHeight, Vector4 startColor, Vector4 endColor)
    {
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        CameraSpaceVertex a = Corner(segment.Start, -halfHeight, startColor);
        CameraSpaceVertex b = Corner(segment.End, -halfHeight, endColor);
        CameraSpaceVertex c = Corner(segment.Start, halfHeight, startColor);
        CameraSpaceVertex d = Corner(segment.End, halfHeight, endColor);
        CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
        CameraSpaceTriangleSubmission.Draw(renderer, b, d, c, view.Width, view.Height, view.Focal, material);

        CameraSpaceVertex Corner(Ff7BattleParticlePoint point, int offset, Vector4 color)
        {
            Vector3 position = new(point.X, (short)(point.Y + offset), point.Z);
            return new(view.Transform(position), Vector2.Zero, color);
        }
    }

    private static void DrawEffectRibbon(ITriangleRenderer renderer, CameraView view, PixelImage texture, Vector3 anchor, float scale, int brightness, int phase, int phaseStep, int size, int segments, int uOffset = 0)
    {
        int half = size / 2;
        Vector4 color = new(new Vector3(Math.Min(255, brightness * 2) / 255f), 1);
        TriangleMaterial material = new(texture, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false, Sampler: TriangleSampler.PointClamp);
        CameraSpaceVertex Vertex(int x, int v, int u) => new(anchor + new Vector3(x * scale, (half - v) * scale, 0), new((uOffset + u + 0.5f) / texture.Width, (v + 0.5f) / texture.Height), color);
        int x = Ff7BattlePrimaryEffects.RibbonOffset(phase);
        CameraSpaceVertex left = Vertex(x - half, 0, 0);
        CameraSpaceVertex right = Vertex(x + half, 0, size);
        for (int row = 1; row <= segments; row++)
        {
            int v = row * size / segments;
            x = Ff7BattlePrimaryEffects.RibbonOffset(phase + row * phaseStep);
            CameraSpaceVertex nextLeft = Vertex(x - half, v, 0);
            CameraSpaceVertex nextRight = Vertex(x + half, v, size);
            CameraSpaceTriangleSubmission.Draw(renderer, left, right, nextLeft, view.Width, view.Height, view.Focal, material);
            CameraSpaceTriangleSubmission.Draw(renderer, right, nextRight, nextLeft, view.Width, view.Height, view.Focal, material);
            left = nextLeft;
            right = nextRight;
        }
    }
}
