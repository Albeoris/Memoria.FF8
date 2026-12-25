using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string UltimaBeamDirectory = "ff7/data/battle/special/tyokyu/";
    private Ff7BattleEffectModel?[]? ultimaBeamModels;
    private Ff7BattleBillboardRenderer?[]? ultimaBeamSprites;

    private void DrawUltimaBeamModel(ITriangleRenderer renderer, Ff7BattlePrimaryUltimaBeamModelDraw draw, CameraView view)
    {
        if (draw.Weight == 0)
        {
            return;
        }
        ReadOnlySpan<string> names = ["hado.rsd", "hado1.rsd", "tama1.rsd", "tama2.rsd", "moto.rsd", "soto.rsd", "senkou1.rsd", "hikari.rsd", "iwa1.rsd", "iwa2.rsd", "iwa3.rsd", "iwa4.rsd", "uchi1.rsd", "uchi2.rsd"];
        ultimaBeamModels ??= new Ff7BattleEffectModel?[names.Length];
        Ff7BattleEffectModel model = ultimaBeamModels[draw.Model] ??= Ff7BattleEffectModel.Read(MagicArchive(), UltimaBeamDirectory, names[draw.Model], vertexScale: draw.Model == 4 ? 50 : 25);
        Matrix4x4 transform = draw.Basis.Matrix;
        if (draw.Model == 7)
        {
            DrawCameraEffectModel(renderer, view, model, transform, view.Transform(draw.Position.Position), draw.Weight, 1, cull: false);
            return;
        }
        transform.Translation = draw.Position.Position;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(cull: draw.Model is not (4 or 6)), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
    }

    private void DrawUltimaBeamSprite(ITriangleRenderer renderer, Ff7BattlePrimaryUltimaBeamSpriteDraw draw, CameraView view)
    {
        DrawBlastSprite(renderer, view, UltimaBeamSprite(draw.Resource), draw.Position, draw.Frame, draw.Scale, draw.Brightness, draw.Roll, 128f / 255);
    }

    private void DrawUltimaBeamBurst(ITriangleRenderer renderer, Ff7BattleTimedBillboard draw, CameraView view)
    {
        DrawBlastSprite(renderer, view, UltimaBeamSprite(draw.Resource), draw.Position, draw.Frame, 24576, 255, 0, 128f / 255);
    }

    private Ff7BattleBillboardRenderer UltimaBeamSprite(int resource)
    {
        const string page = UltimaBeamDirectory + "energy00.tex";
        ultimaBeamSprites ??= new Ff7BattleBillboardRenderer?[5];
        return ultimaBeamSprites[resource - 14] ??= resource switch
        {
            14 => LoadBillboard(UltimaBeamDirectory + "kou.s", [page], 2, _ => 0, TriangleBlend.AlphaAdd),
            16 => LoadBillboard(UltimaBeamDirectory + "hahen1.s", [page], 7, _ => 0, TriangleBlend.AlphaAdd),
            17 => LoadBillboard(UltimaBeamDirectory + "baku1.s", [UltimaBeamDirectory + "energy03.tex"], 16, _ => 0, TriangleBlend.AlphaAdd),
            18 => LoadBillboard("kyu.s", [page], 2, _ => 0, TriangleBlend.AlphaAdd),
            _ => throw new InvalidDataException("Unknown FFVII Ultima Beam sprite.")
        };
    }

    private static void DrawUltimaBeamFlash(ITriangleRenderer renderer, Ff7BattlePrimaryUltimaBeamFlashDraw draw, CameraView view)
    {
        DrawScreenPulse(renderer, 0, 0, draw.Blue, view);
    }
}
