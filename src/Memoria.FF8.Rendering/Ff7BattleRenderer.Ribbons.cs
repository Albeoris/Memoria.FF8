using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private static void DrawEffectRibbon(ITriangleRenderer renderer, CameraView view, PixelImage texture, Vector3 anchor, float scale, int brightness, int phase, int phaseStep, int size, int segments)
    {
        int half = size / 2;
        Vector4 color = new(new Vector3(Math.Min(255, brightness * 2) / 255f), 1);
        TriangleMaterial material = new(texture, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false, Sampler: TriangleSampler.PointClamp);
        CameraSpaceVertex Vertex(int x, int v, int u) => new(anchor + new Vector3(x * scale, (half - v) * scale, 0), new((u + 0.5f) / texture.Width, (v + 0.5f) / texture.Height), color);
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
