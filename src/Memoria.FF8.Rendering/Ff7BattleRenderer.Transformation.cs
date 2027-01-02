using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleBillboardRenderer? toadSprites;
    private Ff7BattleBillboardRenderer? miniSprites;

    private void DrawTransformation(ITriangleRenderer renderer, Ff7BattlePrimaryTransformationDraw draw, CameraView view)
    {
        Ff7BattleBillboardRenderer sprites = draw.Family switch
        {
            Ff7BattlePrimaryFamily.Toad => toadSprites ??= LoadBillboard("todo_3.s", ["ff7/data/battle/magic/todo/todo_1.tex"], Ff7BattlePrimaryEffects.ToadFrames, _ => 0, TriangleBlend.Add),
            Ff7BattlePrimaryFamily.Mini => miniSprites ??= LoadBillboard("mini_1.s", ["mini_1.tex"], Ff7BattlePrimaryEffects.MiniFrames, _ => 0, TriangleBlend.Add),
            _ => throw new InvalidDataException("Unknown FFVII transformation sprite family.")
        };
        foreach (Ff7BattleTransformationSprite sprite in draw.Sprites)
        {
            sprites.Draw(renderer, draw.Frame, SpriteAnchor(sprite.X, sprite.Y, sprite.Z, sprite.Scale >> 2, view), view.Width, view.Height, view.Focal, sprite.Scale / 4096f);
        }
    }
}
