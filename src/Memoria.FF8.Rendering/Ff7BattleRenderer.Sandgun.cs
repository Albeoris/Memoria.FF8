using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string SandgunDirectory = "ff7/data/battle/special/reza2/";
    private Ff7BattleBillboardRenderer? sandgunMuzzle;
    private Ff7BattleBillboardRenderer? sandgunBlast;

    private void DrawSandgun(ITriangleRenderer renderer, Ff7BattlePrimarySandgunDraw draw, CameraView view)
    {
        switch (draw.Resource)
        {
            case 0:
                sandgunMuzzle ??= LoadBillboard(SandgunDirectory + "hassya.s", [SandgunDirectory + "hassya.tex"], 4, _ => 0, TriangleBlend.AlphaAdd);
                Ff7BattleSearchScopeBasis basis = draw.Basis!;
                Ff7BattleBillboardRenderer.Axes axes = new(view.TransformDirection(basis.Right.Position / 4096), view.TransformDirection(basis.Up.Position / 4096));
                sandgunMuzzle.Draw(renderer, draw.Frame, view.Transform(draw.Position.Position), view.Width, view.Height, view.Focal, brightness: 192f / 255, opacity: 128f / 255, axes: axes);
                break;
            case 1:
                sandgunBlast ??= LoadSharedHitmarkBillboard(SandgunDirectory + "jo_c05.s", 8);
                DrawBlastSprite(renderer, view, sandgunBlast, draw.Position, draw.Frame, 8192, 255, 0, 1);
                break;
            case 2:
                DrawSandgunRibbons(renderer, draw, view);
                break;
            default:
                throw new InvalidDataException("Unknown FFVII Sandgun layer.");
        }
    }

    private static void DrawSandgunRibbons(ITriangleRenderer renderer, Ff7BattlePrimarySandgunDraw draw, CameraView view)
    {
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        foreach (Ff7BattleSandgunSegment segment in draw.Segments)
        {
            if (segment.Remaining == 0)
            {
                continue;
            }
            float strength = segment.Remaining * 16 / 255f;
            Vector4 color = new(0, strength * 0.5f, strength, 1);
            CameraSpaceVertex a = Corner(segment.Start, 20);
            CameraSpaceVertex b = Corner(segment.End, 20);
            CameraSpaceVertex c = Corner(segment.Start, -20);
            CameraSpaceVertex d = Corner(segment.End, -20);
            CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
            CameraSpaceTriangleSubmission.Draw(renderer, b, d, c, view.Width, view.Height, view.Focal, material);

            CameraSpaceVertex Corner(Ff7BattleParticlePoint point, int offset)
            {
                Vector3 position = new(point.X, (short)(point.Y + offset), point.Z);
                return new(view.Transform(position), Vector2.Zero, color);
            }
        }
    }
}
