using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private sealed class NapalmAssets(bool hellBomber)
    {
        public readonly string Directory = hellBomber ? "ff7/data/battle/special/roket/" : "ff7/data/battle/special/naparm/";
        public readonly Ff7BattleEffectModel?[] Models = new Ff7BattleEffectModel?[7];
        public readonly Ff7BattleBillboardRenderer?[] Sprites = new Ff7BattleBillboardRenderer?[13];
        public readonly PcTexture[]?[] Pages = new PcTexture[3][];
    }

    private NapalmAssets? napalmAssets;
    private NapalmAssets? hellBomberAssets;

    private NapalmAssets GetNapalmAssets(bool hellBomber)
    {
        return hellBomber ? hellBomberAssets ??= new(true) : napalmAssets ??= new(false);
    }

    private void DrawNapalmMesh(ITriangleRenderer renderer, Ff7BattlePrimaryNapalmMeshDraw draw, CameraView view)
    {
        NapalmAssets assets = GetNapalmAssets(draw.HellBomber);
        string name = draw.Model switch
        {
            0 => "misa.rsd",
            2 => "sindom1.rsd",
            3 => "baku11.rsd",
            4 => "hikari.rsd",
            5 or 6 => "wa.rsd",
            _ => throw new InvalidDataException("FFVII Napalm has an unknown model.")
        };
        int scale = draw.HellBomber && draw.Model == 3 ? 40 : 25;
        Ff7BattleEffectModel model = assets.Models[draw.Model] ??= Ff7BattleEffectModel.Read(MagicArchive(), assets.Directory, name, vertexScale: scale);
        Matrix4x4 transform = draw.Basis.Matrix;
        transform.Translation = draw.Position.Position;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Alpha), effectBlendMode: draw.HellBomber && draw.Model == 0 ? 4 : 1);
    }

    private Ff7BattleBillboardRenderer NapalmSprite(bool hellBomber, int resource)
    {
        NapalmAssets assets = GetNapalmAssets(hellBomber);
        if (assets.Sprites[resource] is { } sprite)
        {
            return sprite;
        }
        int index = hellBomber && resource <= 10 ? resource + 1 : resource;
        bool opaque = hellBomber && resource == 11;
        (string name, int page, int count) = (opaque ? 12 : index) switch
        {
            7 => ("hunsya.s", 1, 3),
            8 => ("kemu11.s", 2, 16),
            9 => ("kemu2.s", 1, 16),
            10 => ("kemu3.s", 1, 8),
            11 => ("enmaku.s", 0, 6),
            12 => ("hahen1.s", 1, 7),
            _ => throw new InvalidDataException("FFVII Napalm has an unknown sprite.")
        };
        LgpArchive archive = MagicArchive();
        PcTexture[] pages = assets.Pages[page] ??= [ReadMagicTexture(archive, (hellBomber ? "rocket0" : "napalm0") + (page + 1) + ".tex")];
        sprite = new(BattleBillboard.Read(Read(archive, assets.Directory + name)), pages, _ => 0, opaque ? TriangleBlend.Replace : TriangleBlend.AlphaAdd);
        if (sprite.FrameCount != count)
        {
            throw new InvalidDataException("FFVII Napalm has an invalid sprite frame count.");
        }
        return assets.Sprites[resource] = sprite;
    }

    private void DrawNapalmSprite(ITriangleRenderer renderer, Ff7BattlePrimaryNapalmSpriteDraw draw, CameraView view)
    {
        Ff7BattleBillboardRenderer sprite = NapalmSprite(draw.HellBomber, draw.Resource);
        DrawBlastSprite(renderer, view, sprite, draw.Position, draw.Frame, draw.Scale, draw.Brightness, draw.Roll, draw.HellBomber && draw.Resource == 11 ? 1 : 128f / 255);
    }

    private void DrawNapalmSpark(ITriangleRenderer renderer, Ff7BattleWaveSparkDraw draw, CameraView view)
    {
        DrawBlastSprite(renderer, view, NapalmSprite(false, 10), draw.Position, draw.Frame, 6144, (byte)(128 - draw.Frame * 8), 0, 128f / 255);
    }

    private void DrawHellBomberSpark(ITriangleRenderer renderer, Ff7BattleTimedBillboard draw, CameraView view)
    {
        DrawBlastSprite(renderer, view, NapalmSprite(true, draw.Resource), draw.Position, draw.Frame, 6144, (byte)(128 - draw.Frame * 8), 0, 128f / 255);
    }
}
