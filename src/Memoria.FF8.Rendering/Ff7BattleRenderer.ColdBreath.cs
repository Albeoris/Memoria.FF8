using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string ColdBreathDirectory = "ff7/data/battle/special/hubuki/";
    private Ff7BattleEffectModel? coldBreathWind;
    private Ff7BattleEffectModel? coldBreathIce;
    private Ff7BattleBillboardRenderer? coldBreathFog;
    private Ff7BattleBillboardRenderer? coldBreathBlast;

    private void DrawColdBreath(ITriangleRenderer renderer, Ff7BattlePrimaryColdBreathDraw draw, CameraView view)
    {
        if (draw.Weight == 0 || draw.Scale == 0)
        {
            return;
        }
        switch (draw.Resource)
        {
            case 0:
            case 1:
                Ff7BattleEffectModel model = draw.Resource == 0
                    ? coldBreathWind ??= Ff7BattleEffectModel.Read(MagicArchive(), ColdBreathDirectory, "hubuki1.rsd", vertexScale: 25)
                    : coldBreathIce ??= Ff7BattleEffectModel.Read(MagicArchive(), ColdBreathDirectory, "kouri4.rsd", vertexScale: 25);
                Matrix4x4 basis = draw.Basis?.Matrix ?? Matrix4x4.CreateScale(draw.Scale / 4096f);
                basis.Translation = draw.Position.Position;
                DrawModel(renderer, model.Mesh, model.Textures, basis, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
                break;
            case 2:
                coldBreathFog ??= LoadBillboard(ColdBreathDirectory + "kemu1.s", [ColdBreathDirectory + "kemu1.tex"], 1, _ => 0, TriangleBlend.AlphaAdd);
                Vector3 anchor = new(draw.Position.X, -draw.Position.Y, draw.Position.Z);
                coldBreathFog.Draw(renderer, 0, anchor, view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: draw.Weight / 255f, opacity: 128f / 255);
                break;
            case 4:
                DrawColdBreathSnow(renderer, draw, view);
                break;
            default:
                throw new InvalidDataException("Unknown FFVII Cold Breath layer.");
        }
    }

    private void DrawColdBreathBlast(ITriangleRenderer renderer, Ff7BattleTimedBillboard draw, CameraView view)
    {
        coldBreathBlast ??= LoadBillboard(ColdBreathDirectory + "baku1.s", [ColdBreathDirectory + "baku1.tex"], 16, _ => 0, TriangleBlend.AlphaAdd);
        DrawBlastSprite(renderer, view, coldBreathBlast, draw.Position, draw.Frame, 4096, 255, 0, 128f / 255);
    }

    private static void DrawColdBreathSnow(ITriangleRenderer renderer, Ff7BattlePrimaryColdBreathDraw draw, CameraView view)
    {
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.Always, false);
        Vector4 color = new(new Vector3(draw.Weight / 255f), 1);
        Vector2 pixel = new(view.Width / 320f, view.Height / 240f);
        for (int i = 0; i < draw.Flakes.Length; i++)
        {
            int drift = draw.Drift * ((i & 1) == 0 ? 2 : 4);
            Vector2 point = new((draw.Flakes[i].X + drift) % 320, (draw.Flakes[i].Y + drift) % 160);
            point *= pixel;
            TriangleVertex a = new(point, 1, 1, default, color);
            TriangleVertex b = a with { Position = new(point.X + pixel.X, point.Y) };
            TriangleVertex c = a with { Position = new(point.X, point.Y + pixel.Y) };
            TriangleVertex d = a with { Position = point + pixel };
            renderer.Draw(a, b, c, material);
            renderer.Draw(b, d, c, material);
        }
    }
}
