using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleBillboardRenderer? wind;

    private Ff7BattleBillboardRenderer? shrapnel;

    private void DrawWindCloud(ITriangleRenderer renderer, Ff7BattlePrimaryWindCloudDraw draw, CameraView view)
    {
        if (draw.Shrapnel)
        {
            shrapnel ??= LoadBillboard("explo.s", ["explo1.tex", "explo2.tex"], 8, page => page - 0x2C, TriangleBlend.Add);
            DrawShrapnel(draw.Sprites.A);
            DrawShrapnel(draw.Sprites.B);
            DrawShrapnel(draw.Sprites.C);
            DrawShrapnel(draw.Sprites.D);
            return;

            void DrawShrapnel(Ff7BattleCloudSprite sprite)
            {
                Vector3 anchor = SpriteAnchor(sprite.X, sprite.Y, sprite.Z, sprite.Scale >> 3, view);
                shrapnel.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, sprite.Scale / 4096f);
            }
        }
        DrawWindSprite(renderer, draw.Sprites.A, draw.Frame, 64, view);
        DrawWindSprite(renderer, draw.Sprites.B, draw.Frame, 64, view);
        DrawWindSprite(renderer, draw.Sprites.C, draw.Frame, 64, view);
        DrawWindSprite(renderer, draw.Sprites.D, draw.Frame, 64, view);
    }

    private void DrawWindSpiral(ITriangleRenderer renderer, Ff7BattlePrimaryWindSpiralDraw draw, CameraView view)
    {
        DrawWindSprite(renderer, draw.Sprite, draw.Frame, 36, view);
    }

    private void DrawWindSprite(ITriangleRenderer renderer, Ff7BattleCloudSprite sprite, int frame, byte brightness, CameraView view)
    {
        wind ??= LoadBillboard("daisenp.s", ["daisenp.tex"], 12, _ => 0, TriangleBlend.Add);
        Vector3 anchor = SpriteAnchor(sprite.X, sprite.Y, sprite.Z, sprite.Scale >> 2, view);
        wind.Draw(renderer, frame, anchor, view.Width, view.Height, view.Focal, sprite.Scale / 4096f, brightness: brightness / 255f);
    }
}
