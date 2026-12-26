using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string ShowerDirectory = "ff7/data/battle/special/shower/";
    private Ff7BattleEffectModel? showerLight;
    private Ff7BattleBillboardRenderer?[]? showerSprites;
    private PcTexture[]? showerWaterPage;

    private void DrawShower(ITriangleRenderer renderer, Ff7BattlePrimaryShowerDraw draw, CameraView view)
    {
        Ff7BattleParticlePoint point = draw.Position;
        if (draw.Resource == 0)
        {
            showerLight ??= Ff7BattleEffectModel.Read(MagicArchive(), ShowerDirectory, "hikari.rsd", vertexScale: 25);
            DrawCameraEffectModel(renderer, view, showerLight, draw.Basis!.Matrix, view.Transform(new(point.X, point.Y, point.Z)), draw.Weight, 1, cull: false);
            return;
        }
        showerSprites ??= new Ff7BattleBillboardRenderer?[5];
        Ff7BattleBillboardRenderer sprite = showerSprites[draw.Resource - 1] ??= LoadShowerSprite(draw.Resource);
        Vector3 position = SpriteAnchor(point.X, point.Y, point.Z, 0, view);
        sprite.Draw(renderer, draw.Frame, position, view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: draw.Weight / 255f, opacity: draw.Resource == 4 ? 1 : 128f / 255);
    }

    private Ff7BattleBillboardRenderer LoadShowerSprite(int resource)
    {
        switch (resource)
        {
            case 1:
                return LoadBillboard(ShowerDirectory + "doku1.s", [ShowerDirectory + "doku00.tex"], 16, _ => 0, TriangleBlend.AlphaAdd);
            case 2:
            case 3:
                LgpArchive archive = MagicArchive();
                showerWaterPage ??= [ReadMagicTexture(archive, ShowerDirectory + "doku02.tex")];
                string file = resource == 2 ? "tama.s" : "mizu.s";
                Ff7BattleBillboardRenderer sprite = new(BattleBillboard.Read(Read(archive, ShowerDirectory + file)), showerWaterPage, _ => 0, TriangleBlend.AlphaAdd);
                if (sprite.FrameCount != 1)
                {
                    throw new InvalidDataException("FFVII Shower requires single-frame droplets.");
                }
                return sprite;
            case 4:
                return LoadSharedHitmarkBillboard(ShowerDirectory + "jo_c01.s", 8);
            case 5:
                return LoadBillboard(ShowerDirectory + "baku1.s", [ShowerDirectory + "doku01.tex"], 12, _ => 0, TriangleBlend.AlphaAdd);
            default:
                throw new InvalidDataException("Unknown FFVII Shower sprite.");
        }
    }
}
