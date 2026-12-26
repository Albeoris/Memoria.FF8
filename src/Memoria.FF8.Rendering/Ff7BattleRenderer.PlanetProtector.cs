using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleBillboardRenderer? planetProtectorStar;

    private void DrawPlanetProtector(ITriangleRenderer renderer, Ff7BattlePrimaryPlanetProtectorDraw draw, CameraView view)
    {
        planetProtectorStar ??= LoadBillboard("ff7/data/battle/limit/s_guard/stars.s", ["s_guard.tex"], 1, _ => 0, TriangleBlend.Add);
        foreach (Ff7BattlePlanetProtectorStar star in draw.Stars)
        {
            if (star.Remaining <= 0)
            {
                continue;
            }
            int scale = draw.Burst ? star.Scale : star.Scale * star.Remaining >> 3;
            int light = draw.Burst ? 128 - Math.Max(0, 5 - star.Remaining) * 128 / 5 : star.Remaining * 16;
            Vector3 position = view.Transform(new(star.Point.X, star.Point.Y, star.Point.Z));
            planetProtectorStar.Draw(renderer, 0, position, view.Width, view.Height, view.Focal, scale / 4096f, brightness: Math.Min(255, light * 2) / 255f, axes: LimitSpriteAxes(star.Roll));
        }
    }
}
