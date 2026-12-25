using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string PetrifiedFrogDirectory = "ff7/data/battle/special/frog/";
    private Ff7BattleEffectModel?[]? petrifiedFrogModels;
    private Ff7BattleBillboardRenderer?[]? petrifiedFrogSprites;

    private void DrawPetrifiedFrog(ITriangleRenderer renderer, Ff7BattlePrimaryPetrifiedFrogModelDraw draw, CameraView view)
    {
        if (draw.Alpha == 0)
        {
            return;
        }
        petrifiedFrogModels ??= new Ff7BattleEffectModel?[3];
        string descriptor = draw.Model switch
        {
            0 => "sarchi.rsd",
            1 => "sarchi1.rsd",
            2 => "hikari.rsd",
            _ => throw new InvalidDataException("Unknown FFVII Petrified Frog model.")
        };
        Ff7BattleEffectModel model = petrifiedFrogModels[draw.Model] ??= Ff7BattleEffectModel.Read(MagicArchive(), PetrifiedFrogDirectory, descriptor, vertexScale: 25);
        if (draw.Model == 2)
        {
            DrawCameraEffectModel(renderer, view, model, draw.Basis.Matrix, view.Transform(draw.Position.Position), draw.Alpha, 1, cull: false);
            return;
        }
        Matrix4x4 transform = draw.Basis.Matrix * Matrix4x4.CreateTranslation(draw.Position.Position);
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Alpha), effectBlendMode: 1);
    }

    private void DrawPetrifiedFrog(ITriangleRenderer renderer, Ff7BattlePrimaryPetrifiedFrogSpriteDraw draw, CameraView view)
    {
        petrifiedFrogSprites ??= new Ff7BattleBillboardRenderer?[3];
        Ff7BattleBillboardRenderer sprite = petrifiedFrogSprites[draw.Resource - 3] ??= LoadPetrifiedFrogSprite(draw.Resource);
        DrawBlastSprite(renderer, view, sprite, draw.Position, draw.Frame, draw.Resource == 5 ? 12288 : 9216, draw.Resource == 5 ? (byte)255 : (byte)192, 0, 1);
    }

    private Ff7BattleBillboardRenderer LoadPetrifiedFrogSprite(int resource)
    {
        return resource switch
        {
            3 => LoadBillboard(PetrifiedFrogDirectory + "hit11.s", [PetrifiedFrogDirectory + "hit1.tex"], 8, _ => 0, TriangleBlend.Replace),
            4 => LoadBillboard(PetrifiedFrogDirectory + "baku11.s", [PetrifiedFrogDirectory + "baku1.tex"], 12, _ => 0, TriangleBlend.Replace),
            5 => LoadBillboard("todo_1.s", [PetrifiedFrogDirectory + "todo_1.tex"], 12, _ => 0, TriangleBlend.Add),
            _ => throw new InvalidDataException("Unknown FFVII Petrified Frog sprite.")
        };
    }
}
