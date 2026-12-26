using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string TarotStarDirectory = "ff7/data/battle/special/club2/";
    private Ff7BattleEffectModel?[]? tarotStarModels;
    private Ff7BattleBillboardRenderer?[]? tarotStarSprites;

    private void DrawTarotStarModel(ITriangleRenderer renderer, Ff7BattlePrimaryTarotStarModelDraw draw, CameraView view)
    {
        if (draw.Weight == 0)
        {
            return;
        }
        tarotStarModels ??= new Ff7BattleEffectModel?[19];
        int index = draw.Model - 3;
        if (tarotStarModels[index] is not { } model)
        {
            string descriptor = draw.Model switch
            {
                3 => "baku1.rsd",
                4 => "elec1.rsd",
                >= 5 and <= 10 => $"isi{draw.Model - 4}.rsd",
                11 => "kueisa.rsd",
                _ => $"soto{draw.Model - 11}.rsd"
            };
            tarotStarModels[index] = model = Ff7BattleEffectModel.Read(MagicArchive(), TarotStarDirectory, descriptor, vertexScale: draw.Model == 3 ? 50 : 25);
        }
        Matrix4x4 transform = draw.Basis.Matrix;
        transform.Translation = draw.Position.Position;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: draw.Model is >= 5 and <= 10 ? 4 : 1);
    }

    private void DrawTarotStarSprite(ITriangleRenderer renderer, Ff7BattlePrimaryTarotStarSpriteDraw draw, CameraView view)
    {
        tarotStarSprites ??= new Ff7BattleBillboardRenderer?[3];
        int index = draw.Resource == 22 ? 0 : draw.Resource;
        Ff7BattleBillboardRenderer sprite = tarotStarSprites[index] ??= draw.Resource switch
        {
            1 => LoadBillboard(TarotStarDirectory + "bimu1.s", ["bimu1.tex"], 16, _ => 0, TriangleBlend.AlphaAdd, nativePageOrigin: true),
            2 => LoadBillboard(TarotStarDirectory + "bimu2.s", ["bimu2.tex"], 8, _ => 0, TriangleBlend.AlphaAdd, nativePageOrigin: true),
            22 => LoadSharedHitmarkBillboard(TarotStarDirectory + "jo_c04.s", 6, TriangleBlend.AlphaAdd),
            _ => throw new InvalidDataException("Unknown FFVII Star sprite.")
        };
        Vector3 anchor = view.Transform(draw.Position.Position);
        Ff7BattleBillboardRenderer.Axes? axes = null;
        if (draw.Basis is { } basis)
        {
            axes = new(view.TransformDirection(basis.Right.Position / 4096), view.TransformDirection(basis.Up.Position / 4096));
        }
        else
        {
            anchor = OffsetTowardCamera(anchor, draw.Scale >> 4);
        }
        sprite.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: draw.Brightness / 255f, opacity: 128f / 255, axes: axes);
    }
}
