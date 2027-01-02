using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private ImmutableArray<Ff7BattleKnightsFace> knightsShatter;

    private void DrawKnightsShatter(ITriangleRenderer renderer, Ff7BattlePrimaryKnightsShatterDraw draw, CameraView view)
    {
        if (knightsShatter.IsDefault)
        {
            knightsShatter = Ff7PcExecutableData.LoadKnightsShatter(EffectInstallation());
        }
        int sign = draw.Space.Sign;
        Matrix4x4 world = new(0, 0, -sign, 0, 0, 1, 0, 0, sign, 0, 0, 0, 0, -2000, draw.Space.TargetZ, 1);
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        for (int i = 0; i < knightsShatter.Length; i++)
        {
            ref readonly var face = ref knightsShatter.ItemRef(i);
            var shard = draw.Pose(i, face);
            if (shard.Intensity == 0)
            {
                continue;
            }
            Matrix4x4 matrix = shard.Matrix(draw.Age >= 30) * world;
            Vector4 color = new(new Vector3(shard.Intensity / 255f), 1);
            CameraSpaceVertex a = new(view.Transform(Vector3.Transform(face.A, matrix)), default, color);
            CameraSpaceVertex b = new(view.Transform(Vector3.Transform(face.B, matrix)), default, color);
            CameraSpaceVertex c = new(view.Transform(Vector3.Transform(face.C, matrix)), default, color);
            CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material, cull: true, clockwiseFront: true);
        }
        DrawScreenPulse(renderer, draw.Flash, draw.Flash, draw.Flash, view);
    }
}
