using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleBillboardRenderer? glassImpact;

    private void DrawGlassFlash(ITriangleRenderer renderer, Ff7BattlePrimaryGlassFlashDraw draw, CameraView view)
    {
        glassImpact ??= LoadSharedHitmarkBillboard("ff7/data/battle/magic/hitmark/jo_c01.s", 8);
        Vector3 position = view.Transform(draw.Origin.Position);
        position.Z -= 32 * draw.Scale >> 12;
        glassImpact.Draw(renderer, draw.Frame, position, view.Width, view.Height, view.Focal, draw.Scale / 4096f);
    }

    private static void DrawGlassFan(ITriangleRenderer renderer, Ff7BattlePrimaryGlassFanDraw draw, CameraView view)
    {
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        Vector3 origin = draw.Origin.Position;
        Vector3 radial = origin - new Vector3(0, origin.Y, 1700);
        Vector3 right = Vector3.Normalize(new Vector3(radial.Z, 0, -radial.X));
        CameraSpaceVertex center = new(view.Transform(origin), default, new Vector4(128f / 255, 128f / 255, 128f / 255, 1));
        Span<CameraSpaceVertex> rim = stackalloc CameraSpaceVertex[8];
        for (int i = 0; i < rim.Length; i++)
        {
            Ff7BattleParticlePoint p = draw.Rim[i];
            rim[i] = new(view.Transform(origin + right * p.X - Vector3.UnitY * p.Y), default, new Vector4(0, 0, 0, 1));
        }
        for (int i = 0; i < rim.Length; i++)
        {
            CameraSpaceTriangleSubmission.Draw(renderer, rim[i], rim[(i + 1) & 7], center, view.Width, view.Height, view.Focal, material);
        }
    }

    private static void DrawGlassBurst(ITriangleRenderer renderer, Ff7BattlePrimaryGlassBurstDraw draw, CameraView view)
    {
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        float weight = ((15 - draw.Frame) * 128 / 15) / 255f;
        Vector4 tint = new(weight, weight, weight, 1);
        foreach (Ff7BattleGlassShard shard in draw.Shards)
        {
            Matrix4x4 transform = shard.Transform(draw.Origin, draw.Frame);
            CameraSpaceVertex a = new(view.Transform(Vector3.Transform(new Vector3(0, -50, 0), transform)), default, tint);
            CameraSpaceVertex b = new(view.Transform(Vector3.Transform(new Vector3(-50, 50, 0), transform)), default, tint);
            CameraSpaceVertex c = new(view.Transform(Vector3.Transform(new Vector3(50, 50, 0), transform)), default, tint);
            CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
        }
    }
}
