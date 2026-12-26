using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string EmeraldBeamDirectory = "ff7/data/battle/weapon/weapon3/";
    private Ff7BattleEffectModel?[]? emeraldBeamModels;
    private Ff7BattleBillboardRenderer?[]? emeraldBeamSprites;

    private void DrawEmeraldBeamModel(ITriangleRenderer renderer, Ff7BattlePrimaryEmeraldBeamModelDraw draw, CameraView view)
    {
        if (draw.Weight == 0)
        {
            return;
        }
        emeraldBeamModels ??= new Ff7BattleEffectModel?[3];
        if (emeraldBeamModels[draw.Model - 4] is not { } model)
        {
            string descriptor = draw.Model switch
            {
                4 => "flash_1.rsd",
                5 => "ring_1.rsd",
                6 => "w_ball.rsd",
                _ => throw new InvalidDataException("Unknown FFVII Emerald Beam model.")
            };
            emeraldBeamModels[draw.Model - 4] = model = Ff7BattleEffectModel.Read(MagicArchive(), EmeraldBeamDirectory, descriptor, vertexScale: draw.Model == 4 ? 150 : 75);
        }
        Matrix4x4 transform = draw.Basis.Matrix;
        if (draw.Model == 4)
        {
            Vector3 anchor = OffsetTowardCamera(view.Transform(draw.Position.Position), draw.DepthOffset);
            DrawCameraEffectModel(renderer, view, model, transform, anchor, draw.Weight, 1, cull: false);
            return;
        }
        transform.Translation = draw.Position.Position;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
    }

    private void DrawEmeraldBeamSprite(ITriangleRenderer renderer, Ff7BattlePrimaryEmeraldBeamSpriteDraw draw, CameraView view)
    {
        emeraldBeamSprites ??= new Ff7BattleBillboardRenderer?[4];
        if (emeraldBeamSprites[draw.Resource] is not { } sprite)
        {
            string name = draw.Resource switch
            {
                0 => "awa_1",
                1 => "exp_1",
                2 => "line_1",
                3 => "tama_1",
                _ => throw new InvalidDataException("Unknown FFVII Emerald Beam sprite.")
            };
            string path = draw.Resource == 2 ? name : EmeraldBeamDirectory + name;
            emeraldBeamSprites[draw.Resource] = sprite = LoadBillboard(path + ".s", [path + ".tex"], draw.Resource == 1 ? 16 : 1, _ => 0, TriangleBlend.AlphaAdd, nativePageOrigin: true);
        }
        Vector3 anchor = view.Transform(draw.Position.Position);
        Ff7BattleBillboardRenderer.Axes? axes = null;
        if (draw.Basis is { } basis)
        {
            axes = new(view.TransformDirection(basis.Right.Position / 4096), view.TransformDirection(basis.Up.Position / 4096));
        }
        else
        {
            anchor = OffsetTowardCamera(anchor, draw.Scale >> (draw.Resource == 3 ? 4 : 3));
        }
        sprite.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: draw.Brightness / 255f, opacity: 128f / 255, axes: axes);
    }
}
