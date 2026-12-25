using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleBillboardRenderer? level4SuicideBlast;

    private void DrawLevel4Suicide(ITriangleRenderer renderer, Ff7BattlePrimaryLevel4SuicideDraw draw, CameraView view)
    {
        if (draw.Layer == Ff7BattleLevel4SuicideLayer.Path)
        {
            DrawLevel4SuicidePath(renderer, draw, view);
            return;
        }

        Ff7BattleBraverPoint point = draw.Position ?? throw new InvalidDataException("FFVII L4 Suicide lost its particle origin.");
        if (draw.Layer == Ff7BattleLevel4SuicideLayer.Blast)
        {
            level4SuicideBlast ??= LoadBillboard("lv4jiba.s", ["lv4ji_1.tex"], 12, _ => 0, TriangleBlend.AlphaAdd);
            Vector3 anchor = SpriteAnchor(point.X, point.Y, point.Z, draw.Scale >> 3, view);
            level4SuicideBlast.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, draw.Scale / 4096f, opacity: 128f / 255);
            return;
        }

        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        CameraSpaceVertex center = new(view.Transform(point.Position), default, Color(0x0E0E24));
        foreach (Ff7BattleLevel4SuicideSpark spark in draw.Sparks)
        {
            CameraSpaceVertex tip = new(view.Transform(spark.Tip.Position), default, Color(0x02030A));
            CameraSpaceVertex side = new(view.Transform(spark.Side.Position), default, Color(spark.Color));
            CameraSpaceTriangleSubmission.Draw(renderer, tip, side, center, view.Width, view.Height, view.Focal, material);
        }

        static Vector4 Color(int rgb) => new((rgb & 255) / 255f, (rgb >> 8 & 255) / 255f, (rgb >> 16 & 255) / 255f, 1);
    }

    private static void DrawLevel4SuicidePath(ITriangleRenderer renderer, Ff7BattlePrimaryLevel4SuicideDraw draw, CameraView view)
    {
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        Vector4 color = new(new Vector3(draw.Brightness / 255f), 1);
        Span<CameraSpaceVertex> rings = stackalloc CameraSpaceVertex[8];
        for (int i = draw.Frame; i < draw.Path.Length; i++)
        {
            Ff7BattleLevel4SuicideNode node = draw.Path[i];
            Vector3 center = node.Center.Position;
            Vector3 right = new Vector3(node.Cosine, 0, -node.Sine) * (26f / 4096);
            Vector3 up = new(0, node.Vertical * (26f / 4096), 0);
            int start = (i & 1) * 4;
            rings[start] = new(view.Transform(center - up), default, color);
            rings[start + 1] = new(view.Transform(center + right), default, color);
            rings[start + 2] = new(view.Transform(center + up), default, color);
            rings[start + 3] = new(view.Transform(center - right), default, color);
            if (i == draw.Frame)
            {
                continue;
            }

            int previous = 4 - start;
            for (int edge = 0; edge < 4; edge++)
            {
                int next = (edge + 1) & 3;
                CameraSpaceVertex a = rings[start + edge];
                CameraSpaceVertex b = rings[start + next];
                CameraSpaceVertex c = rings[previous + edge];
                CameraSpaceVertex d = rings[previous + next];
                if (a.Position.Z + b.Position.Z + c.Position.Z + d.Position.Z < 0)
                {
                    continue;
                }
                CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
                CameraSpaceTriangleSubmission.Draw(renderer, b, d, c, view.Width, view.Height, view.Focal, material);
            }
        }
    }
}
