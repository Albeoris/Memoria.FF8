using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string WaterGunDirectory = "ff7/data/battle/special/mizu/";
    private const string OilDirectory = "ff7/data/battle/special/oil/";
    private readonly Ff7BattleEffectModel?[] oilModels = new Ff7BattleEffectModel?[9];
    private Ff7BattleBillboardRenderer? oilImpact;
    private Ff7BattleEffectModel? waterGunModel;
    private Ff7BattleBillboardRenderer? waterGunSplash;
    private Ff7BattleBillboardRenderer? waterGunSpark;

    private void DrawWaterGunModel(ITriangleRenderer renderer, Ff7BattlePrimaryWaterGunModelDraw draw, CameraView view)
    {
        Ff7BattleEffectModel model = draw.Oil
            ? oilModels[draw.Resource] ??= Ff7BattleEffectModel.Read(MagicArchive(), OilDirectory, draw.Resource == 0 ? "mizu.rsd" : $"{draw.Resource}.rsd", vertexScale: 25)
            : waterGunModel ??= Ff7BattleEffectModel.Read(MagicArchive(), WaterGunDirectory, "mizu.rsd", vertexScale: 25);
        Matrix4x4 transform = draw.Basis.Matrix;
        transform.Translation = draw.Position.Position;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: draw.Resource == 0 ? null : new(0, 0, 0, draw.Alpha), effectBlendMode: 1);
    }

    private void DrawOilImpact(ITriangleRenderer renderer, Ff7BattleTimedBillboard draw, CameraView view)
    {
        oilImpact ??= LoadBillboard(OilDirectory + "hit1.s", ["oil03.tex"], 5, _ => 0, TriangleBlend.AlphaAdd);
        DrawBlastSprite(renderer, view, oilImpact, draw.Position, draw.Frame, 8192, 192, 0, 128f / 255);
    }

    private void DrawWaterGunSprite(ITriangleRenderer renderer, Ff7BattlePrimaryWaterGunSpriteDraw draw, CameraView view)
    {
        Ff7BattleBillboardRenderer sprite = draw.Resource switch
        {
            1 => waterGunSplash ??= LoadBillboard(WaterGunDirectory + "baku1.s", ["mizu01.tex"], 12, _ => 0, TriangleBlend.AlphaAdd),
            2 => waterGunSpark ??= LoadSharedHitmarkBillboard(WaterGunDirectory + "jo_c04.s", 6, TriangleBlend.AlphaAdd),
            _ => throw new InvalidDataException("Unknown FFVII Water Gun sprite.")
        };
        DrawBlastSprite(renderer, view, sprite, draw.Position, draw.Frame, draw.Resource == 1 ? 6144 : 8192, 192, 0, 128f / 255);
    }
}
