using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleBillboardRenderer? sledFangFlare;
    private Ff7BattleBillboardRenderer? sledFangSmoke;

    private void DrawSledFang(ITriangleRenderer renderer, Ff7BattlePrimarySledFangDraw draw, CameraView view)
    {
        if (draw.Resource == 2)
        {
            DrawSledFangTrail(renderer, draw, view);
            return;
        }

        bool smoke = draw.Resource == 0;
        Ff7BattleBillboardRenderer sprite = smoke
            ? sledFangSmoke ??= LoadBillboard("ff7/data/battle/limit3/sld_fang/smoke_1.s", ["slmoke_1.tex"], 8, _ => 0, TriangleBlend.AlphaAdd, nativePageOrigin: true)
            : sledFangFlare ??= LoadBillboard("sld_fang.s", ["sld_fang.tex"], 3, _ => 0, TriangleBlend.AlphaAdd);
        Ff7BattleBillboardRenderer.Axes? axes = null;
        if (smoke)
        {
            (short cosine, short sine) = Ff7BattlePrimaryEffects.LimitSpriteTilt(draw.Yaw);
            axes = new(view.TransformDirection(new Vector3(cosine, 0, -sine) / 4096), view.TransformDirection(new Vector3(sine, 0, cosine) / 4096));
        }
        foreach (Ff7BattleFangSprite particle in draw.Sprites!)
        {
            Ff7BattleParticlePoint p = particle.Point;
            Vector3 position = smoke ? view.Transform(new(p.X, p.Y, p.Z)) : SpriteAnchor(p.X, p.Y, p.Z, particle.Scale >> 3, view);
            float scale = particle.Scale / 4096f;
            sprite.Draw(renderer, draw.Frame, position, view.Width, view.Height, view.Focal, scale, opacity: 128f / 255, verticalScale: smoke ? 2 * scale : scale, axes: axes);
        }
    }

    private static void DrawSledFangTrail(ITriangleRenderer renderer, Ff7BattlePrimarySledFangDraw draw, CameraView view)
    {
        int count = draw.Points!.Length - 1;
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        (Ff7BattleParticlePoint tip, _) = Ff7BattlePrimaryEffects.SledFangEdge(draw, 0);
        CameraSpaceVertex a = Corner(tip, 0);
        CameraSpaceVertex b = a;
        for (int i = 1; i <= count; i++)
        {
            var (left, right) = Ff7BattlePrimaryEffects.SledFangEdge(draw, i);
            int weight = 4096 / count * (count - i);
            CameraSpaceVertex c = Corner(left, weight);
            CameraSpaceVertex d = Corner(right, weight);
            CameraSpaceTriangleSubmission.Draw(renderer, c, d, a, view.Width, view.Height, view.Focal, material);
            CameraSpaceTriangleSubmission.Draw(renderer, d, b, a, view.Width, view.Height, view.Focal, material);
            a = c;
            b = d;
        }

        CameraSpaceVertex Corner(Ff7BattleParticlePoint point, int weight)
        {
            int light = (weight * (draw.Outer ? 40 : 32) + 2048) >> 12;
            int color = 8 + ((weight * (draw.Outer ? 152 : 128) + 2048) >> 12);
            Vector4 tint = new((draw.Blood ? color : light) / 255f, light / 255f, (draw.Blood ? light : color) / 255f, 1);
            return new(view.Transform(new(point.X, point.Y, point.Z)), Vector2.Zero, tint);
        }
    }
}
