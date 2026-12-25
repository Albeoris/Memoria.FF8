using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string SmokeBulletDirectory = "ff7/data/battle/special/smog/";
    private Ff7BattleBillboardRenderer?[]? smokeBulletSprites;
    private PcTexture? smokeBulletSparks;
    private PixelImage? smokeBulletCloud;

    private void DrawSmokeBullet(ITriangleRenderer renderer, Ff7BattlePrimarySmokeBulletSpriteDraw draw, CameraView view)
    {
        smokeBulletSprites ??= new Ff7BattleBillboardRenderer?[9];
        Ff7BattleBillboardRenderer sprite = smokeBulletSprites[draw.Resource] ??= LoadSmokeBulletSprite(draw.Resource);
        DrawBlastSprite(renderer, view, sprite, draw.Position, draw.Frame, draw.Scale, draw.Brightness, 0, 1);
    }

    private Ff7BattleBillboardRenderer LoadSmokeBulletSprite(int resource)
    {
        switch (resource)
        {
            case 0:
                return LoadBillboard(SmokeBulletDirectory + "smoke.s", [SmokeBulletDirectory + "smoke.tex"], 1, _ => 0, TriangleBlend.Replace);
            case 2:
                return LoadBillboard(SmokeBulletDirectory + "baku1.s", [SmokeBulletDirectory + "baku1.tex"], 16, _ => 0, TriangleBlend.Replace);
            case 3:
                return LoadBillboard(SmokeBulletDirectory + "hit1.s", ["smog03.tex"], 5, _ => 0, TriangleBlend.Replace);
            case >= 4 and <= 7:
                smokeBulletSparks ??= ReadMagicTexture(MagicArchive(), "elehit.tex");
                IReadOnlyList<IReadOnlyList<BattleBillboardQuad>> frames = BattleBillboard.Read(Read(MagicArchive(), SmokeBulletDirectory + $"elehit{resource - 3}.s"));
                if (frames.Count != 12)
                {
                    throw new InvalidDataException("FFVII Smoke Bullet requires twelve spark frames.");
                }
                return new(frames, [smokeBulletSparks], _ => 0, TriangleBlend.Replace);
            case 8:
                return LoadSharedHitmarkBillboard(SmokeBulletDirectory + "jo_c01.s", 8, TriangleBlend.Replace);
            default:
                throw new InvalidDataException("Unknown FFVII Smoke Bullet sprite.");
        }
    }

    private void DrawSmokeBullet(ITriangleRenderer renderer, Ff7BattlePrimarySmokeBulletCloudDraw draw, CameraView view)
    {
        smokeBulletCloud ??= Ff7TextureDecoder.Decode(ReadMagicTexture(MagicArchive(), SmokeBulletDirectory + "kemu1.tex"), paletteOverride: 0);
        Vector3 anchor = view.Transform(draw.Position.Position);
        DrawEffectRibbon(renderer, view, smokeBulletCloud, anchor, 12, draw.Brightness, draw.Phase, 800, 128, 8);
    }
}
