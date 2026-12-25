using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string SouthernCrossDirectory = "ff7/data/battle/special/sazan/";
    private readonly Ff7BattleEffectModel?[] southernCrossModels = new Ff7BattleEffectModel?[3];
    private Ff7BattleBillboardRenderer? southernCrossStar;
    private Ff7BattleBillboardRenderer? southernCrossSpark;
    private Ff7BattleBillboardRenderer? southernCrossBlast;
    private Ff7BattleBillboardRenderer[]? southernCrossHits;

    private void DrawSouthernCross(ITriangleRenderer renderer, Ff7BattlePrimarySouthernCrossDraw draw, CameraView view)
    {
        if (draw.Resource == 4)
        {
            southernCrossStar ??= LoadBillboard(SouthernCrossDirectory + "hosi.s", ["southe03.tex"], 1, _ => 0, TriangleBlend.AlphaAdd);
            DrawBlastSprite(renderer, view, southernCrossStar, draw.Position, 0, draw.Scale, draw.Weight, 0, 128f / 255);
            return;
        }

        string name = draw.Resource switch
        {
            0 => "sazan.rsd",
            1 => "soto1.rsd",
            2 => "domu1.rsd",
            _ => throw new InvalidDataException("Unknown FFVII Southern Cross model.")
        };
        Ff7BattleEffectModel model = southernCrossModels[draw.Resource] ??= Ff7BattleEffectModel.Read(MagicArchive(), SouthernCrossDirectory, name, vertexScale: 25);
        Matrix4x4 basis = draw.Basis!.Matrix;
        basis.Translation = draw.Position.Position;
        ModelColorBlend? blend = draw.Resource == 0 ? null : new(0, 0, 0, draw.Weight);
        DrawModel(renderer, model.Mesh, model.Textures, basis, view, BeginEffectMaterial(), colorBlend: blend, effectBlendMode: draw.Resource == 0 ? 4 : 1);
    }

    private void DrawSouthernCrossBurst(ITriangleRenderer renderer, Ff7BattleTimedBillboard draw, CameraView view)
    {
        if (draw.Resource == 5)
        {
            southernCrossSpark ??= LoadSharedHitmarkBillboard(SouthernCrossDirectory + "jo_c01.s", 8);
            DrawBlastSprite(renderer, view, southernCrossSpark, draw.Position, draw.Frame, 4096, 255, 0, 1);
            return;
        }
        Ff7BattleBillboardRenderer sprite;
        if (draw.Resource == 10)
        {
            sprite = southernCrossBlast ??= LoadBillboard(SouthernCrossDirectory + "baku1.s", ["southe00.tex"], 16, _ => 0, TriangleBlend.AlphaAdd);
        }
        else
        {
            southernCrossHits ??= LoadBurstVariants(SouthernCrossDirectory + "elehit", "southe01.tex", 12);
            sprite = southernCrossHits[draw.Resource - 6];
        }
        DrawBlastSprite(renderer, view, sprite, draw.Position, draw.Frame, 8192, 255, 0, 128f / 255);
    }
}
