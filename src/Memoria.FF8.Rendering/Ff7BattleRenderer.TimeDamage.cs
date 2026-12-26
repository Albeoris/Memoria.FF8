using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private PixelImage? timeDamageCapture;
    private Ff7BattleBraverPoint? timeDamageOrigin;
    private Ff7BattleBillboardRenderer? clockOrb;
    private Ff7BattleBillboardRenderer? clockHand;
    private Ff7BattleBillboardRenderer? fadingClockHand;

    private void PrepareTimeDamageCapture(Ff7BattlePrimaryState? primary)
    {
        if (primary is not null)
        {
            for (int i = 0; i < primary.Draws.Count; i++)
            {
                if (primary.Draws[i] is not Ff7BattlePrimaryTimeDamageDraw { UsesCapture: true } draw)
                {
                    continue;
                }
                // Restored packets are separate objects. The controller owns the anchor across ticks.
                Ff7BattleBraverPoint origin = draw.Origin;
                for (int j = 0; j < primary.Slots.Count; j++)
                {
                    if (primary.Slots[j] is Ff7BattlePrimaryTimeDamageController clock && clock.Origin == origin)
                    {
                        origin = clock.Origin;
                        break;
                    }
                }
                if (!ReferenceEquals(timeDamageOrigin, origin))
                {
                    timeDamageCapture = null;
                    timeDamageOrigin = origin;
                }
                return;
            }
        }
        timeDamageCapture = null;
        timeDamageOrigin = null;
    }

    private void DrawTimeDamage(ITriangleRenderer renderer, Ff7BattlePrimaryTimeDamageDraw draw, CameraView view)
    {
        PixelBounds viewport = ViewportLayout.Fit(320, 240, view.Width, view.Height);
        Vector2 scale = new(viewport.Width / 320f, viewport.Height / 240f);
        Vector2 screenOrigin = new(viewport.X, viewport.Y);
        Vector3 position = view.Transform(draw.Origin.Position);
        Vector2 projected = CameraSpaceTriangleSubmission.Project(new(position with { Z = Math.Max(1f, position.Z) }, default), view.Width, view.Height, view.Focal).Position;
        Vector2 center = (projected - screenOrigin) / scale;
        // The native battle viewport ends at row 165, above the command window.
        center = Vector2.Clamp(Vector2.Truncate(center), new(60, 60), new(259, 105));
        if (draw.UsesCapture)
        {
            timeDamageCapture ??= CaptureBattleSurface(renderer, view);
            DrawTimeDamageGrid(renderer, draw, view.NativeFocal, center, scale, screenOrigin, timeDamageCapture);
        }

        if (draw.Intensity == 0)
        {
            return;
        }
        const string page = "timedmg.tex";
        clockOrb ??= LoadBillboard("ff7/data/battle/special/timedmg/tama.s", [page], 1, _ => 0, TriangleBlend.Add);
        Ff7BattleBillboardRenderer hand = draw.SolidHands
            ? clockHand ??= LoadBillboard("hari.s", [page], 1, _ => 0)
            : fadingClockHand ??= LoadBillboard("hari.s", [page], 1, _ => 0, TriangleBlend.Add);
        float brightness = draw.Intensity / 128f;
        Vector2 offset = (screenOrigin + center * scale - new Vector2(view.Width, view.Height) * 0.5f) / scale;
        Span<Vector2> orbit = stackalloc Vector2[Ff7BattlePrimaryTimeDamageDraw.Segments];
        float focal = view.NativeFocal * scale.X;
        for (int ring = 0; ring < 4; ring++)
        {
            draw.BuildOrbit(orbit, ring, view.NativeFocal);
            foreach (Vector2 point in orbit)
            {
                Vector3 anchor = new(offset.X * 5 + point.X * 2, -offset.Y * 5 - point.Y * 2, 5 * view.NativeFocal);
                clockOrb.Draw(renderer, 0, anchor, view.Width, view.Height, focal, 0.5f, brightness: brightness);
            }
        }
        Vector3 pivot = new(offset.X * 2, -offset.Y * 2, 2 * view.NativeFocal);
        for (int i = 0; i < 2; i++)
        {
            float angle = ((draw.Frame << 8) / (i == 0 ? 1 : 12)) * (MathF.Tau / 4096f);
            (float sin, float cos) = MathF.SinCos(angle);
            Ff7BattleBillboardRenderer.Axes axes = new(new(cos, -sin, 0), new(-sin, -cos, 0));
            hand.Draw(renderer, 0, pivot, view.Width, view.Height, focal, 0.25f, brightness: brightness, verticalScale: i == 0 ? 0.25f : 0.1875f, axes: axes);
        }
    }

    private static void DrawTimeDamageGrid(ITriangleRenderer renderer, Ff7BattlePrimaryTimeDamageDraw draw, int focal, Vector2 center, Vector2 scale, Vector2 origin, PixelImage image)
    {
        const int segments = Ff7BattlePrimaryTimeDamageDraw.Segments;
        const int count = Ff7BattlePrimaryTimeDamageDraw.VertexCount;
        Span<Ff7BattleTimeDamageVertex> grid = stackalloc Ff7BattleTimeDamageVertex[count];
        draw.BuildGrid(grid, focal);
        Span<TriangleVertex> vertices = stackalloc TriangleVertex[count];
        Vector2 textureSize = new(image.Width, image.Height);
        for (int i = 0; i < grid.Length; i++)
        {
            Ff7BattleTimeDamageVertex p = grid[i];
            Vector2 uv = (center + new Vector2(p.U + 0.5f, p.V + 0.5f)) / textureSize;
            vertices[i] = new(origin + (center + new Vector2(p.X, p.Y)) * scale, 0, 1, uv, Vector4.One);
        }
        TriangleMaterial material = new(image, TriangleBlend.Replace, TriangleDepthComparison.Always, false, Sampler: TriangleSampler.PointClamp);
        for (int row = 0; row < segments; row++)
        {
            for (int i = 0; i < segments; i++)
            {
                int left = row * segments + i;
                int right = row * segments + (i + 1) % segments;
                renderer.Draw(vertices[left], vertices[right], vertices[left + segments], material);
                renderer.Draw(vertices[right], vertices[right + segments], vertices[left + segments], material);
            }
        }
    }
}
