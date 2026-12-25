using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string FlyingSickleDirectory = "ff7/data/battle/special/kama/";
    private Ff7BattleEffectModel? flyingSickleModel;
    private Ff7BattleBillboardRenderer?[]? flyingSickleSprites;

    private void DrawFlyingSickle(ITriangleRenderer renderer, Ff7BattlePrimaryFlyingSickleModelDraw draw, CameraView view)
    {
        flyingSickleModel ??= Ff7BattleEffectModel.Read(MagicArchive(), FlyingSickleDirectory, "kama1.rsd", vertexScale: 25);
        Matrix4x4 transform = draw.Basis.Matrix * Matrix4x4.CreateTranslation(draw.Position.Position);
        DrawModel(renderer, flyingSickleModel.Mesh, flyingSickleModel.Textures, transform, view, BeginEffectMaterial(), effectBlendMode: 4);
    }

    private void DrawFlyingSickle(ITriangleRenderer renderer, Ff7BattlePrimaryFlyingSickleSpriteDraw draw, CameraView view)
    {
        flyingSickleSprites ??= new Ff7BattleBillboardRenderer?[6];
        Ff7BattleBillboardRenderer sprite = flyingSickleSprites[draw.Sprite - 1] ??= LoadFlyingSickleSprite(draw.Sprite);
        Ff7BattleBraverPoint point = draw.Position;
        Vector3 position = SpriteAnchor(point.X, point.Y, point.Z, 0, view);
        sprite.Draw(renderer, draw.Frame, position, view.Width, view.Height, view.Focal, draw.Launch ? 1.375f : 3, brightness: draw.Launch ? 128f / 255 : 1, opacity: 128f / 255);
    }

    private Ff7BattleBillboardRenderer LoadFlyingSickleSprite(int sprite)
    {
        (string descriptor, string page) = sprite switch
        {
            1 => ("hassya.s", "kama03.tex"),
            2 => ("hit11.s", "kama00.tex"),
            3 => ("hit12.s", "kama00.tex"),
            4 => ("hit21.s", "kama00.tex"),
            5 => ("hit22.s", "kama00.tex"),
            6 => ("hit31.s", "kama01.tex"),
            _ => throw new InvalidDataException("Unknown FFVII Flying Sickle sprite.")
        };
        return LoadBillboard(FlyingSickleDirectory + descriptor, [FlyingSickleDirectory + page], sprite == 1 ? 8 : 6, _ => 0, TriangleBlend.AlphaAdd);
    }
}
