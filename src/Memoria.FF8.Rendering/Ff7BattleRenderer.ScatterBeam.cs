using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string ScatterBeamDirectory = "ff7/data/battle/special/kakusan/";
    private Ff7BattleEffectModel?[]? scatterBeamModels;
    private Ff7BattleBillboardRenderer?[]? scatterBeamSprites;

    private void DrawScatterBeamModel(ITriangleRenderer renderer, Ff7BattlePrimaryScatterBeamModelDraw draw, CameraView view)
    {
        scatterBeamModels ??= new Ff7BattleEffectModel?[4];
        Ff7BattleEffectModel model = scatterBeamModels[draw.Model] ??= Ff7BattleEffectModel.Read(MagicArchive(), ScatterBeamDirectory, $"geki{draw.Model + 1}.rsd", vertexScale: 25);
        Matrix4x4 transform = Matrix4x4.CreateScale(0.5f);
        transform.Translation = draw.Position.Position;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 4);
    }

    private void DrawScatterBeamSprite(ITriangleRenderer renderer, Ff7BattlePrimaryScatterBeamSpriteDraw draw, CameraView view)
    {
        scatterBeamSprites ??= new Ff7BattleBillboardRenderer?[6];
        Ff7BattleBillboardRenderer sprite = scatterBeamSprites[draw.Resource - 4] ??= draw.Resource switch
        {
            4 => LoadBillboard(ScatterBeamDirectory + "hikari1.s", ["kaku01.tex"], 2, _ => 0, TriangleBlend.AlphaAdd),
            5 => LoadBillboard("han.s", ["kaku00.tex"], 3, _ => 0, TriangleBlend.AlphaAdd),
            6 => LoadBillboard(ScatterBeamDirectory + "reza1.s", ["kaku02.tex"], 6, _ => 0, TriangleBlend.AlphaAdd),
            7 => LoadBillboard(ScatterBeamDirectory + "bimu1.s", ["kaku03.tex"], 16, _ => 0, TriangleBlend.AlphaAdd),
            8 => LoadBillboard(ScatterBeamDirectory + "bimu2.s", ["kaku03.tex"], 8, _ => 0, TriangleBlend.AlphaAdd),
            9 => LoadBillboard(ScatterBeamDirectory + "hit1.s", ["kaku00.tex"], 8, _ => 0, TriangleBlend.AlphaAdd),
            _ => throw new InvalidDataException("Unknown FFVII Scatter Beam sprite.")
        };
        if (draw.Basis is { } basis)
        {
            Ff7BattleBillboardRenderer.Axes axes = new(view.TransformDirection(basis.Right.Position / 4096), view.TransformDirection(basis.Up.Position / 4096));
            sprite.Draw(renderer, draw.Frame, view.Transform(draw.Position.Position), view.Width, view.Height, view.Focal, brightness: draw.Brightness / 255f, opacity: 128f / 255, axes: axes);
            return;
        }
        DrawBlastSprite(renderer, view, sprite, draw.Position, draw.Frame, 8192, draw.Brightness, 0, 128f / 255);
    }
}
