using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleBillboardRenderer? bigBrawlSmoke;

    private void DrawBigBrawl(ITriangleRenderer renderer, Ff7BattlePrimaryBigBrawlDraw draw, CameraView view)
    {
        bigBrawlSmoke ??= LoadBillboard("ff7/data/battle/limit3/ranntou/kemuri.s", ["kemuri.tex"], 12, _ => 0, TriangleBlend.AlphaAdd);
        Ff7BattleParticlePoint p = draw.Position;
        Vector3 position = view.Transform(new(p.X, p.Y, p.Z));
        bigBrawlSmoke.Draw(renderer, draw.Frame, position, view.Width, view.Height, view.Focal, 4, brightness: 64f / 255, opacity: 128f / 255);
    }
}
