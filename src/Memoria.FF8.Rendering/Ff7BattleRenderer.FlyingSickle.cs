using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private sealed class FlyingSickleAssets(bool shamSeal)
    {
        public readonly string Directory = shamSeal ? "ff7/data/battle/special/kama2/" : "ff7/data/battle/special/kama/";
        public Ff7BattleEffectModel? Model;
        public readonly Ff7BattleBillboardRenderer?[] Sprites = new Ff7BattleBillboardRenderer?[6];
        public readonly PcTexture[]?[] Pages = new PcTexture[3][];
    }

    private FlyingSickleAssets? flyingSickleAssets;
    private FlyingSickleAssets? shamSealAssets;

    private FlyingSickleAssets GetFlyingSickleAssets(bool shamSeal)
    {
        return shamSeal ? shamSealAssets ??= new(true) : flyingSickleAssets ??= new(false);
    }

    private void DrawFlyingSickle(ITriangleRenderer renderer, Ff7BattlePrimaryFlyingSickleModelDraw draw, CameraView view)
    {
        FlyingSickleAssets assets = GetFlyingSickleAssets(draw.ShamSeal);
        assets.Model ??= Ff7BattleEffectModel.Read(MagicArchive(), assets.Directory, draw.ShamSeal ? "kama2.rsd" : "kama1.rsd", vertexScale: 25);
        Matrix4x4 transform = draw.Basis.Matrix * Matrix4x4.CreateTranslation(draw.Position.Position);
        DrawModel(renderer, assets.Model.Mesh, assets.Model.Textures, transform, view, BeginEffectMaterial(), effectBlendMode: 4);
    }

    private void DrawFlyingSickle(ITriangleRenderer renderer, Ff7BattlePrimaryFlyingSickleSpriteDraw draw, CameraView view)
    {
        FlyingSickleAssets assets = GetFlyingSickleAssets(draw.ShamSeal);
        Ff7BattleBillboardRenderer sprite = assets.Sprites[draw.Sprite - 1] ??= LoadFlyingSickleSprite(assets, draw.Sprite, draw.ShamSeal);
        Ff7BattleBraverPoint point = draw.Position;
        Vector3 position = SpriteAnchor(point.X, point.Y, point.Z, 0, view);
        sprite.Draw(renderer, draw.Frame, position, view.Width, view.Height, view.Focal, draw.Launch ? 1.375f : 3, brightness: draw.Launch ? 128f / 255 : 1, opacity: 128f / 255);
    }

    private Ff7BattleBillboardRenderer LoadFlyingSickleSprite(FlyingSickleAssets assets, int sprite, bool shamSeal)
    {
        (string descriptor, string page) = sprite switch
        {
            1 => (shamSeal ? "hassya1.s" : "hassya.s", "kama03.tex"),
            2 => ("hit11.s", "kama00.tex"),
            3 => ("hit12.s", "kama00.tex"),
            4 => ("hit21.s", "kama00.tex"),
            5 => ("hit22.s", "kama00.tex"),
            6 => ("hit31.s", "kama01.tex"),
            _ => throw new InvalidDataException("Unknown FFVII Flying Sickle sprite.")
        };
        int index = sprite switch
        {
            1 => 2,
            6 => 1,
            _ => 0
        };
        LgpArchive archive = MagicArchive();
        PcTexture[] pages = assets.Pages[index] ??= [ReadMagicTexture(archive, assets.Directory + page)];
        Ff7BattleBillboardRenderer sheet = new(BattleBillboard.Read(Read(archive, assets.Directory + descriptor)), pages, _ => 0, TriangleBlend.AlphaAdd);
        if (sheet.FrameCount != (sprite == 1 ? 8 : 6))
        {
            throw new InvalidDataException("FFVII Flying Sickle has an invalid frame count.");
        }
        return sheet;
    }
}
