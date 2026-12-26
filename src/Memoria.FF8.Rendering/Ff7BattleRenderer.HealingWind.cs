using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleEffectModel? healingWindAura;
    private Ff7BattleBillboardRenderer? healingWindLight;
    private Ff7BattleBillboardRenderer? healingWindSpark;

    private void DrawHealingWind(ITriangleRenderer renderer, Ff7BattlePrimaryHealingWindDraw draw, CameraView view)
    {
        if (draw.Resource == 3)
        {
            foreach (Ff7BattleHealingWindTrail trail in draw.Trails!)
            {
                DrawHealingWindTrail(renderer, view, trail);
            }
            return;
        }

        Ff7BattleParticlePoint point = draw.Position;
        Vector3 anchor = view.Transform(new(point.X, point.Y, point.Z));
        if (draw.Resource == 0)
        {
            healingWindAura ??= Ff7BattleEffectModel.Read(MagicArchive(), "ff7/data/battle/limit/iyashi/", "aura.rsd", 25);
            DrawCameraEffectModel(renderer, view, healingWindAura, Matrix4x4.CreateScale(draw.Scale / 4096f), anchor, 255, 1, cull: false);
            return;
        }
        Ff7BattleBillboardRenderer sprite = draw.Resource == 1
            ? healingWindLight ??= LoadBillboard("iyashi.s", ["iyashi00.tex"], 7, _ => 0, TriangleBlend.Add)
            : healingWindSpark ??= LoadBillboard("iyashi2.s", ["iyashi01.tex"], 8, _ => 0, TriangleBlend.Add);
        sprite.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal);
    }

    private static void DrawHealingWindTrail(ITriangleRenderer renderer, CameraView view, Ff7BattleHealingWindTrail trail)
    {
        int count = trail.Count;
        if (count < 2)
        {
            return;
        }
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        CameraSpaceVertex a = Corner(0, -1);
        CameraSpaceVertex b = Corner(0, 1);
        for (int i = 1; i < count; i++)
        {
            CameraSpaceVertex c = Corner(i, -1);
            CameraSpaceVertex d = Corner(i, 1);
            CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
            CameraSpaceTriangleSubmission.Draw(renderer, b, d, c, view.Width, view.Height, view.Focal, material);
            a = c;
            b = d;
        }

        CameraSpaceVertex Corner(int index, int sign)
        {
            Ff7BattleParticlePoint point = trail.Point(index);
            int y = point.Y + sign * (count - index) * 20;
            Vector4 color = new(new Vector3(index * 16 / 255f), 1);
            return new(view.Transform(new(point.X, y, point.Z)), Vector2.Zero, color);
        }
    }
}
