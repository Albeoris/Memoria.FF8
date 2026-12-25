using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleBillboardRenderer? chocobuckleSmoke;

    private void DrawChocobuckle(ITriangleRenderer renderer, Ff7BattlePrimaryChocobuckleDraw draw, CameraView view)
    {
        if (draw.Kind == Ff7ChocobucklePart.Actor)
        {
            confusionAnimation ??= Ff7BattleSummonAnimation.Load(MagicArchive(), "confdat");
            DrawEffectActor(renderer, view, confusionAnimation, draw.Position, draw.Yaw, draw.Frame, draw.FadeOut, pitch: draw.Pitch, roll: draw.Roll);
            return;
        }
        Ff7BattleBillboardRenderer sprite = draw.Kind == Ff7ChocobucklePart.Smoke
            ? chocobuckleSmoke ??= LoadEffectSmoke("ff7/data/battle/blue/chyobo/", TriangleBlend.AlphaAdd)
            : confusionSprite ??= LoadBillboard("confu_1.s", ["confu_1.tex"], 1, _ => 0, TriangleBlend.AlphaAdd);
        Vector3 anchor = SpriteAnchor(draw.Position.X, draw.Position.Y, draw.Position.Z, draw.Scale >> 3, view);
        sprite.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: draw.Brightness / 255f, opacity: 128f / 255);
    }
}
