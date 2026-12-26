using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleBillboardRenderer? climhazzardSpark;

    private void DrawClimhazzardSpark(ITriangleRenderer renderer, Ff7BattlePrimaryClimhazzardSparkDraw draw, CameraView view)
    {
        climhazzardSpark ??= LoadBillboard("hazard.s", ["climb.tex"], 6, _ => 0, TriangleBlend.AlphaAdd);
        climhazzardSpark.Draw(renderer, draw.Frame, view.Transform(draw.Position.Position), view.Width, view.Height, view.Focal, 1.5f, opacity: 128f / 255);
    }

    private static void DrawClimhazzardSegment(ITriangleRenderer renderer, Ff7BattlePrimaryClimhazzardSegmentDraw draw, CameraView view)
    {
        Vector4 start = Color(draw.Fade + 1);
        Vector4 end = Color(draw.Fade);
        DrawTrailQuad(renderer, view, draw.From.Base, draw.From.Tip, draw.To.Base, draw.To.Tip, start, start, end, end);

        static Vector4 Color(int fade)
        {
            float weight = 1 - ((fade << 12) / 40) / 4096f;
            return new(weight, 0, weight * (128f / 255), 1);
        }
    }
}
