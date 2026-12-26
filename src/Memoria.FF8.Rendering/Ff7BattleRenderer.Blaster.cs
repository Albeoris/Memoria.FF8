using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string BlasterDirectory = "ff7/data/battle/special/b_2/";
    private Ff7BattleEffectModel?[]? blasterModels;
    private Ff7BattleBillboardRenderer? blasterPlume;
    private Ff7BattleBillboardRenderer? blasterBurst;

    private void DrawBlaster(ITriangleRenderer renderer, Ff7BattlePrimaryBlasterDraw draw, CameraView view)
    {
        if (draw.Resource is 21 or 22)
        {
            Ff7BattleBillboardRenderer sprite = draw.Resource == 21
                ? blasterPlume ??= LoadBillboard(BlasterDirectory + "baku2.s", ["blaste03.tex"], 8, _ => 0, TriangleBlend.AlphaAdd)
                : blasterBurst ??= LoadBillboard(BlasterDirectory + "baku1.s", ["blaste02.tex"], 16, _ => 0, TriangleBlend.AlphaAdd);
            DrawBlastSprite(renderer, view, sprite, draw.Position, draw.Frame, draw.Resource == 21 ? 16384 : 20480, 255, 0, 128f / 255);
            return;
        }
        blasterModels ??= new Ff7BattleEffectModel?[20];
        Ff7BattleEffectModel model = blasterModels[draw.Resource] ??= ReadBlasterModel(draw.Resource);
        if (draw.Resource is 18 or 19)
        {
            DrawCameraEffectModel(renderer, view, model, Matrix4x4.CreateScale(2), view.Transform(draw.Position.Position), draw.Weight, 1, cull: false);
            return;
        }
        Matrix4x4 basis = draw.Basis!.Matrix;
        basis.Translation = draw.Position.Position;
        DrawModel(renderer, model.Mesh, model.Textures, basis, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
    }

    private Ff7BattleEffectModel ReadBlasterModel(int resource)
    {
        string name = resource switch
        {
            0 => "wa.rsd",
            1 => "senkou1.rsd",
            2 => "ene.rsd",
            3 => "enesoto.rsd",
            4 => "tama1.rsd",
            5 => "tama2.rsd",
            6 => "moto.rsd",
            7 => "soto.rsd",
            8 => "netu1.rsd",
            9 => "honou1.rsd",
            >= 10 and <= 17 => $"uchi{resource - 9}.rsd",
            18 => "hikari1.rsd",
            19 => "hikari2.rsd",
            _ => throw new InvalidDataException("FFVII Blaster has an unknown model.")
        };
        return Ff7BattleEffectModel.Read(MagicArchive(), BlasterDirectory, name, vertexScale: resource == 2 ? 20 : 25);
    }
}
