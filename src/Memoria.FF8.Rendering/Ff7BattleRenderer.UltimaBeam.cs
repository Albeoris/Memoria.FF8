using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string UltimaBeamDirectory = "ff7/data/battle/special/tyokyu/";
    private const string BigBreathDirectory = "ff7/data/battle/special/re_do/";
    private Ff7BattleEffectModel?[]? bigBreathModels;
    private Ff7BattleBillboardRenderer?[]? bigBreathSprites;
    private Ff7BattleEffectModel?[]? ultimaBeamModels;
    private Ff7BattleBillboardRenderer?[]? ultimaBeamSprites;

    private void DrawUltimaBeamModel(ITriangleRenderer renderer, Ff7BattlePrimaryUltimaBeamModelDraw draw, CameraView view)
    {
        if (draw.Weight == 0)
        {
            return;
        }
        Ff7BattleEffectModel?[] models = draw.BigBreath
            ? bigBreathModels ??= new Ff7BattleEffectModel?[11]
            : ultimaBeamModels ??= new Ff7BattleEffectModel?[14];
        Ff7BattleEffectModel model = models[draw.Model] ??= ReadBeamModel(draw.BigBreath, draw.Model);
        Matrix4x4 transform = draw.Basis.Matrix;
        if (!draw.BigBreath && draw.Model == 7)
        {
            DrawCameraEffectModel(renderer, view, model, transform, view.Transform(draw.Position.Position), draw.Weight, 1, cull: false);
            return;
        }
        transform.Translation = draw.Position.Position;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(cull: draw.Model is not (4 or 6)), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: draw.BigBreath && draw.Model >= 7 ? 4 : 1);
    }

    private Ff7BattleEffectModel ReadBeamModel(bool breath, int index)
    {
        ReadOnlySpan<string> shells = ["hado.rsd", "hado1.rsd", "tama1.rsd", "tama2.rsd", "moto.rsd", "soto.rsd", "senkou1.rsd"];
        ReadOnlySpan<string> additional = breath
            ? ["isi1.rsd", "isi2.rsd", "isi3.rsd", "isi4.rsd"]
            : ["hikari.rsd", "iwa1.rsd", "iwa2.rsd", "iwa3.rsd", "iwa4.rsd", "uchi1.rsd", "uchi2.rsd"];
        string descriptor = index < shells.Length ? shells[index] : additional[index - shells.Length];
        return Ff7BattleEffectModel.Read(MagicArchive(), breath ? BigBreathDirectory : UltimaBeamDirectory, descriptor, vertexScale: !breath && index == 4 ? 50 : 25);
    }

    private void DrawUltimaBeamSprite(ITriangleRenderer renderer, Ff7BattlePrimaryUltimaBeamSpriteDraw draw, CameraView view)
    {
        Ff7BattleBillboardRenderer sprite = draw.BigBreath ? BigBreathSprite(draw.Resource) : UltimaBeamSprite(draw.Resource);
        if (draw.BigBreath && draw.Resource == 11 && !draw.Core)
        {
            Vector3 anchor = OffsetTowardCamera(view.Transform(draw.Position.Position), 500);
            sprite.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, draw.Scale / 4096f, opacity: 128f / 255);
            return;
        }
        DrawBlastSprite(renderer, view, sprite, draw.Position, draw.Frame, draw.Scale, draw.Brightness, draw.Roll, 128f / 255);
    }

    private void DrawUltimaBeamBurst(ITriangleRenderer renderer, Ff7BattleTimedBillboard draw, CameraView view)
    {
        bool breath = draw.Bank == Ff7BattleBillboardBank.BigBreath;
        Ff7BattleBillboardRenderer sprite = breath ? BigBreathSprite(draw.Resource) : UltimaBeamSprite(draw.Resource);
        DrawBlastSprite(renderer, view, sprite, draw.Position, draw.Frame, breath ? 16384 : 24576, 255, 0, 128f / 255);
    }

    private Ff7BattleBillboardRenderer BigBreathSprite(int resource)
    {
        const string page = BigBreathDirectory + "energy00.tex";
        bigBreathSprites ??= new Ff7BattleBillboardRenderer?[4];
        return bigBreathSprites[resource - 11] ??= resource switch
        {
            11 => LoadBillboard(BigBreathDirectory + "kou.s", [page], 2, _ => 0, TriangleBlend.AlphaAdd),
            13 => LoadBillboard(BigBreathDirectory + "hahen1.s", [page], 7, _ => 0, TriangleBlend.AlphaAdd),
            14 => LoadBillboard(BigBreathDirectory + "baku1.s", [BigBreathDirectory + "energy02.tex"], 16, _ => 0, TriangleBlend.AlphaAdd),
            _ => throw new InvalidDataException("Unknown FFVII Big Breath sprite.")
        };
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
