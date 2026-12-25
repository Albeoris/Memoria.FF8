using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string GrandSparkDirectory = "ff7/data/battle/special/jibasiri/";
    private Ff7BattleEffectModel? grandSparkTrail;
    private Ff7BattleEffectModel? grandSparkBlast;
    private Ff7BattleBillboardRenderer? grandSparkShards;
    private Ff7BattleBillboardRenderer? grandSparkBurst;
    private Ff7BattleBillboardRenderer? grandSparkSmoke;

    private void DrawGrandSpark(ITriangleRenderer renderer, Ff7BattlePrimaryGrandSparkModelDraw draw, CameraView view)
    {
        Ff7BattleEffectModel model = draw.Blast
            ? grandSparkBlast ??= Ff7BattleEffectModel.Read(MagicArchive(), GrandSparkDirectory, "baku11.rsd", vertexScale: 25)
            : grandSparkTrail ??= Ff7BattleEffectModel.Read(MagicArchive(), GrandSparkDirectory, "geki1.rsd", vertexScale: 25);
        Matrix4x4 transform = draw.Basis.Matrix * Matrix4x4.CreateTranslation(draw.Position.Position);
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Alpha), effectBlendMode: 1);
    }

    private void DrawGrandSpark(ITriangleRenderer renderer, Ff7BattlePrimaryGrandSparkSpriteDraw draw, CameraView view)
    {
        grandSparkShards ??= LoadBillboard(GrandSparkDirectory + "hahen1.s", ["ji00.tex"], 20, _ => 0, TriangleBlend.AlphaAdd);
        DrawBlastSprite(renderer, view, grandSparkShards, draw.Position, draw.Frame, draw.Frame < 4 ? 5120 : 8192, draw.Brightness, draw.Roll, 128f / 255);
    }

    private void DrawGrandSpark(ITriangleRenderer renderer, Ff7BattleTimedBillboard draw, CameraView view)
    {
        if (draw.Resource == 2)
        {
            grandSparkBurst ??= LoadBillboard(GrandSparkDirectory + "baku1.s", ["ji01.tex"], 12, _ => 0, TriangleBlend.AlphaAdd);
            DrawBlastSprite(renderer, view, grandSparkBurst, draw.Position, draw.Frame, 8192, 255, 0, 128f / 255);
        }
        else
        {
            grandSparkSmoke ??= LoadSharedHitmarkBillboard(GrandSparkDirectory + "kemu1.s", 8);
            DrawBlastSprite(renderer, view, grandSparkSmoke, draw.Position, draw.Frame, 8192, 255, 0, 1);
        }
    }

    private static void DrawGrandSpark(ITriangleRenderer renderer, Ff7BattlePrimaryGrandSparkFlashDraw draw, CameraView view)
    {
        DrawScreenPulse(renderer, draw.Red, 0, 0, view);
    }
}
