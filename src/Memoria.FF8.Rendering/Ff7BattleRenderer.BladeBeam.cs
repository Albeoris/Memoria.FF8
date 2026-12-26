using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleEffectModel? bladeCutter;
    private Ff7BattleBillboardRenderer? bladeLine;
    private Ff7BattleBillboardRenderer? bladeWake;
    private Ff7BattleBillboardRenderer? bladeBurst;

    private void DrawBladeBeam(ITriangleRenderer renderer, Ff7BattlePrimaryBladeBeamDraw draw, CameraView view)
    {
        if (draw.Resource == 0)
        {
            bladeCutter ??= Ff7BattleEffectModel.Read(MagicArchive(), "ff7/data/battle/limit/hakou/", "cutter.rsd", 40);
            Matrix4x4 transform = draw.Basis!.Matrix;
            transform.Translation = draw.Point.Position;
            DrawModel(renderer, bladeCutter.Mesh, bladeCutter.Textures, transform, view, BeginEffectMaterial(), effectBlendMode: 1);
            return;
        }
        if (draw.Resource == 1)
        {
            DrawBladeLine(renderer, view, draw.Point, draw.Frame, draw.Basis!);
            return;
        }
        if (draw.Resource == 2)
        {
            bladeWake ??= LoadBillboard("expld.s", ["hakou.tex"], 5, _ => 0, TriangleBlend.AlphaAdd);
            Vector3 up = view.TransformDirection(draw.Basis!.Up.Position / 4096);
            Vector3 right = new(up.Y, -up.X, 0);
            if (right.LengthSquared() <= 0)
            {
                return;
            }
            Ff7BattleBillboardRenderer.Axes axes = new(Vector3.Normalize(right), up);
            bladeWake.Draw(renderer, draw.Frame, view.Transform(draw.Point.Position), view.Width, view.Height, view.Focal, draw.Scale / 4096f, opacity: 128f / 255, axes: axes);
            return;
        }

        if (draw.Resource == 4)
        {
            DrawBladeBeamRays(renderer, view, draw);
            return;
        }
        bladeBurst ??= LoadBillboard("hitmark.s", ["hakou.tex"], 4, _ => 0, TriangleBlend.AlphaAdd);
        float brightness = draw.Weight / 128f;
        if (draw.Sparks is { } sparks)
        {
            foreach (Ff7BattleBladeBeamSpark spark in sparks)
            {
                Ff7BattleParticlePoint point = spark.Point;
                bladeBurst.Draw(renderer, spark.Frame, view.Transform(new(point.X, point.Y, point.Z)), view.Width, view.Height, view.Focal, spark.Scale / 4096f, brightness: brightness, opacity: 128f / 255);
            }
        }
        else if (draw.Scale > 0)
        {
            bladeBurst.Draw(renderer, draw.Frame, view.Transform(draw.Point.Position), view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: brightness, opacity: 128f / 255);
        }
    }

    private static void DrawBladeBeamRays(ITriangleRenderer renderer, CameraView view, Ff7BattlePrimaryBladeBeamDraw draw)
    {
        if (renderer is not ILineRenderer lines)
        {
            throw new NotSupportedException("FFVII Blade Beam rays require a line-capable raster backend.");
        }
        Vector4 glow = new(draw.Weight / 255f);
        Vector4 dark = new(0, 0, 0, 1);
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        foreach (Ff7BattleBladeBeamSpark spark in draw.Sparks!)
        {
            Vector3 point = new(spark.Point.X, spark.Point.Y, spark.Point.Z);
            Vector3 step = new(spark.Velocity.X, spark.Velocity.Y, spark.Velocity.Z);
            Vector3 start = view.Transform(point + step * draw.Frame);
            Vector3 end = view.Transform(point + step * Math.Max(0, draw.Frame - 3));
            if (start.Z > 0 && end.Z > 0)
            {
                lines.DrawLine(ProjectLineVertex(view, start, glow), ProjectLineVertex(view, end, dark), material);
            }
        }
    }

    private void DrawBladeLine(ITriangleRenderer renderer, CameraView view, Ff7BattleBraverPoint point, int frame, Ff7BattleSearchScopeBasis basis)
    {
        bladeLine ??= LoadBillboard("ff7/data/battle/limit/hakou/line.s", ["hakou.tex"], 3, _ => 0, TriangleBlend.AlphaAdd);
        Ff7BattleBillboardRenderer.Axes axes = new(view.TransformDirection(basis.Right.Position / 4096), view.TransformDirection(basis.Up.Position / 4096));
        bladeLine.Draw(renderer, frame, view.Transform(point.Position), view.Width, view.Height, view.Focal, 1, opacity: 128f / 255, axes: axes);
    }
}
