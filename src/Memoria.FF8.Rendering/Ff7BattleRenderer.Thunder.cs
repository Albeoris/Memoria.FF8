using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string ThunderDirectory = "ff7/data/battle/special/sander/";
    private Ff7BattleBillboardRenderer? thunderBeam;
    private Ff7BattleEffectModel? thunderGround;
    private Ff7BattleEffectModel? thunderBlast;

    private void DrawThunderModel(ITriangleRenderer renderer, Ff7BattlePrimaryThunderModelDraw draw, CameraView view)
    {
        if (draw.Resource == 2)
        {
            thunderBeam ??= LoadBillboard("00.s", [ThunderDirectory + "thunde00.tex", ThunderDirectory + "thunde01.tex", ThunderDirectory + "thunde02.tex"], 10, page => page - 44, TriangleBlend.Add);
            Ff7BattleBillboardRenderer.Axes axes = new(view.TransformDirection(draw.Basis.Right.Position / 4096), view.TransformDirection(draw.Basis.Up.Position / 4096));
            thunderBeam.Draw(renderer, draw.Frame, view.Transform(draw.Position.Position), view.Width, view.Height, view.Focal, brightness: draw.Weight / 255f, axes: axes);
            return;
        }
        Ff7BattleEffectModel model = draw.Resource switch
        {
            0 => thunderGround ??= Ff7BattleEffectModel.Read(MagicArchive(), ThunderDirectory, "geki1.rsd", vertexScale: 25),
            1 => thunderBlast ??= Ff7BattleEffectModel.Read(MagicArchive(), ThunderDirectory, "baku11.rsd", vertexScale: 25),
            _ => throw new InvalidDataException("FFVII Thunder has an invalid model resource.")
        };
        Matrix4x4 transform = draw.Basis.Matrix;
        transform.Translation = draw.Position.Position;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
    }
}
