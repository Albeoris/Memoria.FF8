using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private PixelImage? whirlsandArena;
    private PixelImage? whirlsandSand;

    private Ff7BattlePrimaryWhirlsandSurfaceDraw? PrepareWhirlsandCapture(ITriangleRenderer renderer, Ff7BattlePrimaryState? primary)
    {
        if (primary is not null)
        {
            for (int i = 0; i < primary.Draws.Count; i++)
            {
                if (primary.Draws[i] is not Ff7BattlePrimaryWhirlsandSurfaceDraw { Layer: 0 } surface)
                {
                    continue;
                }
                whirlsandArena ??= CaptureArenaPage(renderer, new(0, -32768, Ff7BattleWhirlsandSurface.CenterZ), new(0.25f, 0, 0), new(0, 0, 0.5f));
                return surface;
            }
        }
        whirlsandArena = null;
        return null;
    }

    private PixelImage CaptureArenaPage(ITriangleRenderer renderer, Vector3 position, Vector3 right, Vector3 up, int height = 256, float depth = 0.25f)
    {
        const int width = 128;
        CameraView overhead = new(position, right, up, new(0, depth, 0), width, height, 512, Vector2.Zero, 512);
        renderer.Begin(width, height, new(0, 0, 0, 1), 0);
        try
        {
            DrawArena(renderer, overhead);
            if (renderer is not IFramebufferCaptureRenderer capture || !capture.TryCaptureArgb(out uint[] pixels) || pixels.Length != width * height)
            {
                throw new NotSupportedException("FFVII terrain effects require a readable arena framebuffer.");
            }
            PixelImage image = new(width, height);
            for (int i = 0; i < pixels.Length; i++)
            {
                uint pixel = pixels[i];
                image.Pixels[i] = new((byte)(pixel >> 16), (byte)(pixel >> 8), (byte)pixel, 255);
            }
            return image;
        }
        finally
        {
            renderer.End();
        }
    }

    private void DrawWhirlsandSurface(ITriangleRenderer renderer, Ff7BattlePrimaryWhirlsandSurfaceDraw draw, CameraView view)
    {
        Ff7BattleWhirlsandSurface surface = draw.Surface;
        if (surface.Scale == 0)
        {
            return;
        }
        bool terrain = draw.Layer == 0;
        PixelImage texture = terrain
            ? whirlsandArena ?? throw new InvalidOperationException("FFVII Whirlsand lost its arena capture.")
            : whirlsandSand ??= Ff7TextureDecoder.Decode(ReadMagicTexture(MagicArchive(), "ant1.tex"));
        // Replace the flat ground depth before drawing any actors over the depression.
        TriangleMaterial material = terrain
            ? new(texture, TriangleBlend.Replace, TriangleDepthComparison.Always, true, Sampler: TriangleSampler.PointClamp)
            : new(texture, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false, Sampler: TriangleSampler.PointClamp);
        Matrix4x4 transform = Matrix4x4.CreateScale(surface.Scale / 4096f) * Matrix4x4.CreateRotationY(draw.Angle * (MathF.Tau / 4096));
        transform.Translation = new(0, 0, Ff7BattleWhirlsandSurface.CenterZ);
        Span<CameraSpaceVertex> vertices = stackalloc CameraSpaceVertex[32];
        for (int ring = 0; ring <= 16; ring++)
        {
            int current = (ring & 1) * 16;
            int previous = 16 - current;
            int radius = Math.Min(63, ring * 4);
            int height = surface.RingHeight(ring);
            int brightness = (surface.RingBrightness(ring) * draw.Strength + 2048) >> 12;
            Vector4 color = new(new Vector3(Math.Min(255, brightness * 2) / 255f), 1);
            for (int sector = 0; sector < 16; sector++)
            {
                (int sine, int cosine) = WhirlsandDirections[sector];
                int x = radius * 64 * sine >> 12;
                int z = -radius * 64 * cosine >> 12;
                int u = terrain ? 64 + (((sine * radius >> 12) * surface.Scale) >> 12) : 128 + (sine * radius >> 11);
                int v = terrain ? 128 + (((cosine * radius >> 11) * surface.Scale) >> 12) : 128 + (cosine * radius >> 11);
                Vector3 point = Vector3.Transform(new Vector3(x, height, z), transform);
                vertices[current + sector] = new(view.Transform(point), new(u / (float)texture.Width, v / (float)texture.Height), color);
            }
            if (ring == 0)
            {
                continue;
            }
            for (int sector = 0; sector < 16; sector++)
            {
                int next = (sector + 1) & 15;
                CameraSpaceVertex a = vertices[previous + sector];
                CameraSpaceVertex b = vertices[previous + next];
                CameraSpaceVertex c = vertices[current + sector];
                CameraSpaceVertex d = vertices[current + next];
                CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
                CameraSpaceTriangleSubmission.Draw(renderer, b, d, c, view.Width, view.Height, view.Focal, material);
            }
        }
    }

    private static readonly (int Sine, int Cosine)[] WhirlsandDirections = Enumerable.Range(0, 16).Select(angle => ((int)(Math.Sin(angle * Math.PI / 8) * 4096), (int)(Math.Cos(angle * Math.PI / 8) * 4096))).ToArray();

    private static void DrawWhirlsandDust(ITriangleRenderer renderer, Ff7BattlePrimaryWhirlsandDustDraw draw, CameraView view)
    {
        Vector3 point = view.Transform(draw.Position.Position);
        if (point.Z <= 0)
        {
            return;
        }
        CameraSpaceScreenVertex projected = CameraSpaceTriangleSubmission.Project(new(point, Vector2.Zero), view.Width, view.Height, view.Focal);
        float size = view.Focal * 2 / view.NativeFocal;
        Vector4 color = new(draw.Red / 255f, draw.Red / 255f, draw.Blue / 255f, 1);
        TriangleVertex a = new(projected.Position, projected.ReciprocalZ, projected.ReciprocalZ, Vector2.Zero, color);
        TriangleVertex b = a with { Position = a.Position + new Vector2(size, 0) };
        TriangleVertex c = a with { Position = a.Position + new Vector2(0, size) };
        TriangleVertex d = a with { Position = a.Position + new Vector2(size, size) };
        TriangleMaterial material = new(null, draw.Additive ? TriangleBlend.Add : TriangleBlend.Replace, TriangleDepthComparison.GreaterEqual, !draw.Additive);
        renderer.Draw(a, b, c, material);
        renderer.Draw(b, d, c, material);
    }

    private void DrawWhirlsandShadow(ITriangleRenderer renderer, Ff7BattlePrimaryWhirlsandShadowDraw draw, CameraView view)
    {
        if (shadow is null)
        {
            return;
        }
        BattleShadowParameters parameters = draw.Shadow;
        Matrix4x4 shape = Matrix4x4.CreateScale(parameters.X / 4096f, 0, parameters.Z / 4096f)
            * Matrix4x4.CreateTranslation(draw.OffsetX, 0, draw.OffsetZ)
            * Matrix4x4.CreateRotationY(draw.Yaw * (MathF.Tau / 4096))
            * Matrix4x4.CreateTranslation(draw.Position.Position);
        DrawGroundShadow(renderer, shadow, shape, 255, view);
    }
}
