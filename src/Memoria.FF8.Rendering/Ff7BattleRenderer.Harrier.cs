using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string HarrierDirectory = "ff7/data/battle/special/harrier/";
    private Ff7BattleEffectModel?[]? harrierModels;
    private Ff7BattleBillboardRenderer? harrierLaunch;
    private Ff7BattleBillboardRenderer?[]? harrierSprites;

    private void DrawHarrier(ITriangleRenderer renderer, Ff7BattlePrimaryHarrierModelDraw draw, CameraView view)
    {
        harrierModels ??= new Ff7BattleEffectModel?[2];
        Ff7BattleEffectModel model = harrierModels[draw.Model] ??= Ff7BattleEffectModel.Read(MagicArchive(), HarrierDirectory, draw.Model == 0 ? "harir1.rsd" : "harir2.rsd", vertexScale: 25);
        Matrix4x4 transform = draw.Basis.Matrix;
        transform.Translation = draw.Position.Position;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), effectBlendMode: 1);
    }

    private void DrawHarrier(ITriangleRenderer renderer, Ff7BattlePrimaryHarrierLaunchDraw draw, CameraView view)
    {
        harrierLaunch ??= LoadBillboard(HarrierDirectory + "hassya.s", ["harrie02.tex"], 4, _ => 0, TriangleBlend.Replace);
        Ff7BattleBillboardRenderer.Axes axes = new(view.TransformDirection(draw.Basis.Right.Position / 4096), view.TransformDirection(draw.Basis.Up.Position / 4096));
        harrierLaunch.Draw(renderer, draw.Frame, view.Transform(draw.Position.Position), view.Width, view.Height, view.Focal, axes: axes);
    }

    private void DrawHarrier(ITriangleRenderer renderer, Ff7BattlePrimaryHarrierSpriteDraw draw, CameraView view)
    {
        harrierSprites ??= new Ff7BattleBillboardRenderer?[3];
        Ff7BattleBillboardRenderer sprite = harrierSprites[draw.Resource - 2] ??= LoadHarrierSprite(draw.Resource);
        DrawBlastSprite(renderer, view, sprite, draw.Position, draw.Frame, (5 - draw.Resource) * 4096, 255, 0, 1);
    }

    private Ff7BattleBillboardRenderer LoadHarrierSprite(int resource)
    {
        return resource switch
        {
            2 => LoadBillboard(HarrierDirectory + "baku1.s", ["harrie00.tex"], 16, _ => 0, TriangleBlend.Replace),
            3 => LoadBillboard(HarrierDirectory + "elec1.s", ["harrie01.tex"], 8, _ => 0, TriangleBlend.Replace),
            4 => LoadSharedHitmarkBillboard(HarrierDirectory + "jo_c01.s", 8, TriangleBlend.Replace),
            _ => throw new InvalidDataException("Unknown FFVII Harrier sprite.")
        };
    }
}
