using System.Collections.Immutable;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private PixelImage? escapeCapture;
    private ImmutableArray<Ff7BattleEscapeTile> escapeTiles;

    private bool PrepareEscapeCapture(Ff7BattlePrimaryState? primary)
    {
        if (primary is not null)
        {
            for (int i = 0; i < primary.Draws.Count; i++)
            {
                if (primary.Draws[i] is not Ff7BattlePrimaryEscapeDraw draw)
                {
                    continue;
                }
                // Restoring JSON recreates the draw and controller arrays independently.
                ImmutableArray<Ff7BattleEscapeTile> tiles = draw.Tiles;
                for (int index = 0; index < primary.Slots.Count; index++)
                {
                    if (primary.Slots[index] is Ff7BattlePrimaryEscapeController controller && controller.Owner == draw.Owner)
                    {
                        tiles = controller.Tiles;
                        break;
                    }
                }
                if (escapeTiles != tiles)
                {
                    escapeCapture = null;
                    escapeTiles = tiles;
                }
                return escapeCapture is null;
            }
        }
        escapeCapture = null;
        escapeTiles = default;
        return false;
    }

    private static PixelImage CaptureBattleSurface(ITriangleRenderer renderer, CameraView view)
    {
        PixelBounds viewport = ViewportLayout.Fit(320, 240, view.Width, view.Height);
        PixelBounds area = viewport with { Height = Math.Max(1, viewport.Height * 168 / 240) };
        if (renderer is not IFramebufferCaptureRenderer capture || !capture.TryCaptureArgb(view.Width, view.Height, area, 320, 168, out uint[] pixels))
        {
            throw new NotSupportedException("This FFVII effect requires a readable battle framebuffer.");
        }
        PixelImage image = new(320, 168);
        for (int i = 0; i < pixels.Length; i++)
        {
            uint pixel = pixels[i];
            image.Pixels[i] = new((byte)(pixel >> 16), (byte)(pixel >> 8), (byte)pixel, 255);
        }
        return image;
    }

    private void DrawEscape(ITriangleRenderer renderer, Ff7BattlePrimaryEscapeDraw draw, CameraView view)
    {
        const int columns = Ff7BattlePrimaryEscapeDraw.Columns;
        const int rows = Ff7BattlePrimaryEscapeDraw.Rows;
        PixelBounds viewport = ViewportLayout.Fit(320, 240, view.Width, view.Height);
        if (escapeCapture is null)
        {
            escapeCapture = CaptureBattleSurface(renderer, view);
            if (draw.Frame != 0)
            {
                // A cold resume needs the live arena for the capture, then the hidden scene behind the tiles.
                ClearEscapeBackground(renderer, view);
            }
        }

        bool breaking = draw.Frame >= 30;
        TriangleMaterial material = new(escapeCapture, TriangleBlend.Replace, breaking ? TriangleDepthComparison.GreaterEqual : TriangleDepthComparison.Always, breaking, Sampler: TriangleSampler.PointClamp);
        Span<Ff7BattleEscapePoint> points = stackalloc Ff7BattleEscapePoint[Ff7BattlePrimaryEscapeDraw.VertexCount];
        draw.BuildGrid(points);
        float focal = view.NativeFocal * viewport.Width / 320f;
        for (int row = 0; row < rows; row++)
        {
            for (int column = 0; column < columns; column++)
            {
                int index = row * (columns + 1) + column;
                Ff7BattleEscapePoint p0 = points[index];
                Ff7BattleEscapePoint p1 = points[index + 1];
                Ff7BattleEscapePoint p2 = points[index + columns + 1];
                Ff7BattleEscapePoint p3 = points[index + columns + 2];
                int x = 0;
                int y = 0;
                Matrix4x4 transform = default;
                if (breaking)
                {
                    x = (p0.X + p1.X + p2.X + p3.X) >> 2;
                    y = (p0.Y + p1.Y + p2.Y + p3.Y) >> 2;
                    transform = draw.Tiles[row * columns + column].Transform(draw.Frame - 30, x, y, view.NativeFocal);
                }
                int left = column * 8 + (column == 20 ? 1 : 0);
                int right = column * 8 + (column == 19 ? 7 : 8);
                CameraSpaceVertex a = Corner(p0, left, row * 8);
                CameraSpaceVertex b = Corner(p1, right, row * 8);
                CameraSpaceVertex c = Corner(p2, left, row * 8 + 8);
                CameraSpaceVertex d = Corner(p3, right, row * 8 + 8);
                CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, focal, material);
                CameraSpaceTriangleSubmission.Draw(renderer, b, d, c, view.Width, view.Height, focal, material);

                CameraSpaceVertex Corner(Ff7BattleEscapePoint point, int u, int v)
                {
                    Vector3 position = breaking ? Vector3.Transform(new Vector3(point.X - x, point.Y - y, 0), transform) : new(point.X, point.Y, view.NativeFocal);
                    position.Y = -position.Y;
                    return new(position, new(u / 320f, v / 168f));
                }
            }
        }
    }

    private static void ClearEscapeBackground(ITriangleRenderer renderer, CameraView view)
    {
        Vector4 black = new(0, 0, 0, 1);
        TriangleVertex a = new(Vector2.Zero, 0, 1, default, black);
        TriangleVertex b = new(new(view.Width, 0), 0, 1, default, black);
        TriangleVertex c = new(new(0, view.Height), 0, 1, default, black);
        TriangleVertex d = new(new(view.Width, view.Height), 0, 1, default, black);
        TriangleMaterial material = new(null, TriangleBlend.Replace, TriangleDepthComparison.Always) { PreserveTargetAlpha = false };
        renderer.Draw(a, b, c, material);
        renderer.Draw(b, d, c, material);
    }
}
