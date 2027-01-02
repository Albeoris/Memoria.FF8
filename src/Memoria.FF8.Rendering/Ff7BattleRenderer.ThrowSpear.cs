using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private static void DrawThrowSpearTrail(ITriangleRenderer renderer, Ff7BattlePrimaryThrowSpearTrailDraw trail, CameraView view)
    {
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        (CameraSpaceVertex first, CameraSpaceVertex second) = Edge(trail.Edges[0]);
        for (int i = 1; i < trail.Edges.Length; i++)
        {
            (CameraSpaceVertex a, CameraSpaceVertex b) = Edge(trail.Edges[i]);
            CameraSpaceTriangleSubmission.Draw(renderer, a, b, first, view.Width, view.Height, view.Focal, material);
            CameraSpaceTriangleSubmission.Draw(renderer, b, second, first, view.Width, view.Height, view.Focal, material);
            first = a;
            second = b;
        }

        (CameraSpaceVertex, CameraSpaceVertex) Edge(Ff7BattleThrowSpearEdge edge)
        {
            float shade = edge.Brightness / 255f;
            Vector4 color = new(shade, shade, shade, 1);
            return (Vertex(edge.First, color), Vertex(edge.Second, color));
        }

        CameraSpaceVertex Vertex(Ff7BattleParticlePoint point, Vector4 color) => new(view.Transform(new(point.X, point.Y, point.Z)), Vector2.Zero, color);
    }
}
