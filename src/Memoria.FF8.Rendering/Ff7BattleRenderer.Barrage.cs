using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleBillboardRenderer? barrageSmoke;
    private Ff7BattleBillboardRenderer? barrageBlast;

    private void DrawBarrage(ITriangleRenderer renderer, Ff7BattlePrimaryBarrageDraw draw, CameraView view)
    {
        Ff7BattleBillboardRenderer strip = draw.Smoke
            ? barrageSmoke ??= LoadBillboard("ff7/data/battle/special/zenbaku/smoke_1.s", ["ff7/data/battle/special/zenbaku/smoke_1.tex"], 8, _ => 0, TriangleBlend.Add)
            : barrageBlast ??= LoadBillboard("baku_1.s", ["ff7/data/battle/special/zenbaku/baku1.tex"], 16, _ => 0, TriangleBlend.Add);
        Ff7BattleCloudSprite sprite = draw.Sprite;
        Vector3 anchor = SpriteAnchor(sprite.X, sprite.Y, sprite.Z, sprite.Scale >> 4, view);
        strip.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, sprite.Scale / 4096f);
    }
}
