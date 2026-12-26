using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private sealed class CrossAssets(bool northern)
    {
        public readonly string Directory = northern ? "ff7/data/battle/special/nozan/" : "ff7/data/battle/special/sazan/";
        public readonly Ff7BattleEffectModel?[] Models = new Ff7BattleEffectModel?[3];
        public Ff7BattleBillboardRenderer? Star;
        public Ff7BattleBillboardRenderer? Spark;
        public Ff7BattleBillboardRenderer? Blast;
        public Ff7BattleBillboardRenderer[]? Hits;
    }

    private CrossAssets? southernCrossAssets;
    private CrossAssets? northernCrossAssets;

    private CrossAssets GetCrossAssets(bool northern)
    {
        return northern ? northernCrossAssets ??= new(true) : southernCrossAssets ??= new(false);
    }

    private void DrawSouthernCross(ITriangleRenderer renderer, Ff7BattlePrimarySouthernCrossDraw draw, CameraView view)
    {
        CrossAssets assets = GetCrossAssets(draw.Northern);
        if (draw.Resource == 4)
        {
            assets.Star ??= LoadBillboard(assets.Directory + "hosi.s", [draw.Northern ? "northe03.tex" : "southe03.tex"], 1, _ => 0, TriangleBlend.AlphaAdd);
            DrawBlastSprite(renderer, view, assets.Star, draw.Position, 0, draw.Scale, draw.Weight, 0, 128f / 255);
            return;
        }

        string name = draw.Resource switch
        {
            0 => draw.Northern ? "nozan.rsd" : "sazan.rsd",
            1 => "soto1.rsd",
            2 => "domu1.rsd",
            _ => throw new InvalidDataException("Unknown FFVII Southern Cross model.")
        };
        Ff7BattleEffectModel model = assets.Models[draw.Resource] ??= Ff7BattleEffectModel.Read(MagicArchive(), assets.Directory, name, vertexScale: 25);
        Matrix4x4 basis = draw.Basis!.Matrix;
        basis.Translation = draw.Position.Position;
        ModelColorBlend? blend = draw.Resource == 0 ? null : new(0, 0, 0, draw.Weight);
        DrawModel(renderer, model.Mesh, model.Textures, basis, view, BeginEffectMaterial(), colorBlend: blend, effectBlendMode: draw.Resource == 0 && !draw.Northern ? 4 : 1);
    }

    private void DrawSouthernCrossBurst(ITriangleRenderer renderer, Ff7BattleTimedBillboard draw, CameraView view)
    {
        bool northern = draw.Bank == Ff7BattleBillboardBank.NorthernCross;
        CrossAssets assets = GetCrossAssets(northern);
        if (draw.Resource == 5)
        {
            assets.Spark ??= LoadSharedHitmarkBillboard(assets.Directory + (northern ? "jo_c03.s" : "jo_c01.s"), 8);
            DrawBlastSprite(renderer, view, assets.Spark, draw.Position, draw.Frame, northern ? 6144 : 4096, 255, 0, 1);
            return;
        }
        Ff7BattleBillboardRenderer sprite;
        if (draw.Resource == 10)
        {
            sprite = assets.Blast ??= LoadBillboard(assets.Directory + "baku1.s", [northern ? "northe00.tex" : "southe00.tex"], 16, _ => 0, TriangleBlend.AlphaAdd);
        }
        else
        {
            assets.Hits ??= LoadBurstVariants(assets.Directory + "elehit", northern ? "northe01.tex" : "southe01.tex", 12);
            sprite = assets.Hits[draw.Resource - 6];
        }
        DrawBlastSprite(renderer, view, sprite, draw.Position, draw.Frame, 8192, 255, 0, 128f / 255);
    }
}
