using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleBillboardRenderer? grudgeHit;
    private Ff7BattleBillboardRenderer? grudgeSkull;

    private void DrawGrudge(ITriangleRenderer renderer, Ff7BattlePrimaryGrudgeDraw draw, CameraView view)
    {
        Ff7BattleBillboardRenderer sprite = draw.Skull
            ? grudgeSkull ??= LoadBillboard("jodeth1.s", ["jodeth1.tex"], 1, _ => 0, TriangleBlend.AlphaAdd)
            : grudgeHit ??= LoadBillboard("hit.s", ["ff7/data/battle/special/korosi/hit_1.tex"], 12, _ => 0, TriangleBlend.AlphaAdd);
        Vector3 anchor = SpriteAnchor(draw.Position.X, draw.Position.Y, draw.Position.Z, draw.Scale >> 2, view);
        sprite.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: draw.Brightness / 255f, opacity: 128f / 255);
    }
}
