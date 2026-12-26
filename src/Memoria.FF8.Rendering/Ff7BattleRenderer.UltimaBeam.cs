using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string UltimaBeamDirectory = "ff7/data/battle/special/tyokyu/";
    private sealed class BeamResources(string directory, string page, string explosion)
    {
        public readonly string Directory = directory;
        public readonly string Page = page;
        public readonly string Explosion = explosion;
        public readonly Ff7BattleEffectModel?[] Models = new Ff7BattleEffectModel?[14];
        public readonly Ff7BattleBillboardRenderer?[] Sprites = new Ff7BattleBillboardRenderer?[19];
        public PcTexture[]? Atlas;
    }

    private BeamResources? bigBreath;
    private BeamResources? waveArtillery;
    private BeamResources? dragonCannon;
    private BeamResources? ultimaBeam;

    private BeamResources BeamBank(Ff7BattleBillboardBank bank)
    {
        const string big = "ff7/data/battle/special/re_do/";
        const string wave = "ff7/data/battle/special/syaku/";
        const string dragon = "ff7/data/battle/special/hadoho/";
        return bank switch
        {
            Ff7BattleBillboardBank.BigBreath => bigBreath ??= new(big, big + "energy00.tex", big + "energy02.tex"),
            Ff7BattleBillboardBank.WaveArtillery => waveArtillery ??= new(wave, "shaku00.tex", wave + "baku1.tex"),
            Ff7BattleBillboardBank.DragonCannon => dragonCannon ??= new(dragon, dragon + "energy00.tex", dragon + "energy02.tex"),
            Ff7BattleBillboardBank.UltimaBeam => ultimaBeam ??= new(UltimaBeamDirectory, UltimaBeamDirectory + "energy00.tex", UltimaBeamDirectory + "energy03.tex"),
            _ => throw new InvalidDataException("Unknown FFVII beam bank.")
        };
    }

    private void DrawUltimaBeamModel(ITriangleRenderer renderer, Ff7BattlePrimaryUltimaBeamModelDraw draw, CameraView view)
    {
        if (draw.Weight == 0)
        {
            return;
        }
        BeamResources bank = BeamBank(draw.Bank);
        Ff7BattleEffectModel model = bank.Models[draw.Model] ??= ReadBeamModel(bank.Directory, draw.Bank, draw.Model);
        Matrix4x4 transform = draw.Basis.Matrix;
        if (!draw.BigBreath && draw.Model == 7)
        {
            DrawCameraEffectModel(renderer, view, model, transform, view.Transform(draw.Position.Position), draw.Weight, 1, cull: false);
            return;
        }
        transform.Translation = draw.Position.Position;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(cull: draw.Model is not (4 or 6)), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: draw.Bank == Ff7BattleBillboardBank.BigBreath && draw.Model >= 7 ? 4 : 1);
    }

    private Ff7BattleEffectModel ReadBeamModel(string directory, Ff7BattleBillboardBank bank, int index)
    {
        ReadOnlySpan<string> shells = ["hado.rsd", "hado1.rsd", "tama1.rsd", "tama2.rsd", "moto.rsd", "soto.rsd", "senkou1.rsd"];
        ReadOnlySpan<string> additional = bank != Ff7BattleBillboardBank.UltimaBeam
            ? ["isi1.rsd", "isi2.rsd", "isi3.rsd", "isi4.rsd"]
            : ["hikari.rsd", "iwa1.rsd", "iwa2.rsd", "iwa3.rsd", "iwa4.rsd", "uchi1.rsd", "uchi2.rsd"];
        string descriptor = index < shells.Length ? shells[index] : additional[index - shells.Length];
        bool doubleCore = index == 4 && bank is Ff7BattleBillboardBank.UltimaBeam or Ff7BattleBillboardBank.WaveArtillery;
        return Ff7BattleEffectModel.Read(MagicArchive(), directory, descriptor, vertexScale: doubleCore ? 50 : 25);
    }

    private void DrawUltimaBeamSprite(ITriangleRenderer renderer, Ff7BattlePrimaryUltimaBeamSpriteDraw draw, CameraView view)
    {
        Ff7BattleBillboardRenderer sprite = BeamSprite(draw.Bank, draw.Resource);
        if (draw.Bank == Ff7BattleBillboardBank.BigBreath && draw.Resource == 11 && !draw.Core)
        {
            Vector3 anchor = OffsetTowardCamera(view.Transform(draw.Position.Position), 500);
            sprite.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, draw.Scale / 4096f, opacity: 128f / 255);
            return;
        }
        DrawBlastSprite(renderer, view, sprite, draw.Position, draw.Frame, draw.Scale, draw.Brightness, draw.Roll, 128f / 255);
    }

    private void DrawUltimaBeamBurst(ITriangleRenderer renderer, Ff7BattleTimedBillboard draw, CameraView view)
    {
        Ff7BattleBillboardRenderer sprite = BeamSprite(draw.Bank, draw.Resource);
        DrawBlastSprite(renderer, view, sprite, draw.Position, draw.Frame, draw.Bank == Ff7BattleBillboardBank.UltimaBeam ? 24576 : 16384, 255, 0, 128f / 255);
    }

    private Ff7BattleBillboardRenderer BeamSprite(Ff7BattleBillboardBank bank, int resource)
    {
        BeamResources assets = BeamBank(bank);
        if (assets.Sprites[resource] is { } cached)
        {
            return cached;
        }
        bool ultima = bank == Ff7BattleBillboardBank.UltimaBeam;
        if (resource == (ultima ? 17 : 14))
        {
            return assets.Sprites[resource] = LoadBillboard(assets.Directory + "baku1.s", [assets.Explosion], 16, _ => 0, TriangleBlend.AlphaAdd);
        }
        (string file, int frames) = resource switch
        {
            11 or 14 => (assets.Directory + "kou.s", 2),
            13 or 16 => (assets.Directory + "hahen1.s", 7),
            18 when ultima => ("kyu.s", 2),
            _ => throw new InvalidDataException("Unknown FFVII beam sprite.")
        };
        LgpArchive archive = MagicArchive();
        assets.Atlas ??= [ReadMagicTexture(archive, assets.Page)];
        Ff7BattleBillboardRenderer sprite = new(BattleBillboard.Read(Read(archive, file)), assets.Atlas, _ => 0, TriangleBlend.AlphaAdd);
        if (sprite.FrameCount != frames)
        {
            throw new InvalidDataException("FFVII beam sprite has an unexpected frame count.");
        }
        return assets.Sprites[resource] = sprite;
    }

    private static void DrawUltimaBeamFlash(ITriangleRenderer renderer, Ff7BattlePrimaryUltimaBeamFlashDraw draw, CameraView view)
    {
        DrawScreenPulse(renderer, 0, 0, draw.Blue, view);
    }
}
