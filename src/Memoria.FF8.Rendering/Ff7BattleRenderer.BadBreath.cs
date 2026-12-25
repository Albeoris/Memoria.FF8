using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleBillboardRenderer? badBreath;
    private Ff7BattleBillboardRenderer? shadyBreath;

    private void DrawBadBreath(ITriangleRenderer renderer, Ff7BattlePrimaryBadBreathDraw draw, CameraView view)
    {
        Ff7BattleBillboardRenderer sprites = draw.Shady
            ? shadyBreath ??= LoadBillboard("ayasii.s", ["ayasii_1.tex"], Ff7BattlePrimaryEffects.BadBreathFrames, _ => 0, TriangleBlend.Add)
            : badBreath ??= LoadBillboard("kusai.s", ["kusai_1.tex"], Ff7BattlePrimaryEffects.BadBreathFrames, _ => 0, TriangleBlend.Add);
        foreach (Ff7BattleBadBreathSprite sprite in draw.Sprites)
        {
            Vector3 anchor = OffsetTowardCamera(view.Transform(sprite.Position.Position), sprite.Scale >> 2);
            sprites.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, sprite.Scale / 4096f, brightness: 64 / 255f);
        }
    }
}
