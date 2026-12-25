using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleBillboardRenderer? goblinPunchBurst;
    private Ff7BattleBillboardRenderer? goblinPunchImpact;

    private void DrawGoblinPunch(ITriangleRenderer renderer, Ff7BattlePrimaryGoblinPunchSpriteDraw draw, CameraView view)
    {
        Ff7BattleBillboardRenderer sprites = draw.Blast
            ? goblinPunchBurst ??= LoadBillboard("goblinp1.s", ["goblin_1.tex"], 12, _ => 0, TriangleBlend.AlphaAdd)
            : goblinPunchImpact ??= LoadBillboard("goblinp2.s", ["goblin_2.tex"], 1, _ => 0, TriangleBlend.AlphaAdd);
        Ff7BattleParticlePoint point = draw.Position;
        Vector3 anchor = SpriteAnchor(point.X, point.Y, point.Z, draw.Blast ? draw.Scale >> 2 : 0, view);
        sprites.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, draw.Scale / 4096f, opacity: 128f / 255);
    }

    private static void DrawGoblinPunch(ITriangleRenderer renderer, Ff7BattlePrimaryGoblinPunchLinesDraw draw, CameraView view)
    {
        if (renderer is not ILineRenderer lines)
        {
            throw new NotSupportedException("FFVII Goblin Punch requires an ordered line-capable raster backend.");
        }
        float weight = (8 - draw.Frame) / 8f;
        Vector4 startColor = new(Shade(80), Shade(20), Shade(28), 1);
        Vector4 endColor = new(Shade(240), Shade(80), Shade(96), 1);
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        foreach (Ff7BattleGoblinPunchLine segment in draw.Lines)
        {
            Ff7BattleParticlePoint point = segment.Start(draw.Frame);
            Vector3 start = view.Transform(new(point.X, point.Y, point.Z));
            Vector3 end = view.Transform(new((short)(point.X + segment.Length.X), (short)(point.Y + segment.Length.Y), (short)(point.Z + segment.Length.Z)));
            if (start.Z > 0 && end.Z > 0)
            {
                lines.DrawLine(Project(start, startColor), Project(end, endColor), material);
            }
        }

        float Shade(int component) => MathF.Round(component * weight) / 255f;

        TriangleVertex Project(Vector3 point, Vector4 color)
        {
            CameraSpaceScreenVertex projected = CameraSpaceTriangleSubmission.Project(new(point, Vector2.Zero, color), view.Width, view.Height, view.Focal);
            return new(projected.Position, projected.ReciprocalZ, projected.ReciprocalZ, Vector2.Zero, color);
        }
    }
}
