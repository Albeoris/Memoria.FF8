using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Runtime;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9BattleEffectRenderer
{
    private const int TargetX = 384;
    private const int TargetY = 256;
    private const int TargetWidth = 512;

    // Each concurrent overlay has its own pages. A frame can render into
    // several disjoint areas and sample each result before the next write.
    private sealed class TargetState
    {
        public int Frame = -1;
        public Ff9BattleGroundCapture? Request;
        public CapturedPage? Ground;
        public ScreenSample? DisplayCopy;
        public ScreenSample? Snapshot;
        public CapturedPage? Previous;
        public readonly List<CapturedPage> Writes = [];
        public CapturedPage? Latest => Writes.Count == 0 ? Previous : Writes[^1];
    }

    private readonly Dictionary<BattlePerformance.Playback, TargetState> targets = new(ReferenceEqualityComparer.Instance);
    private BattlePerformance? targetOwner;
    private ITriangleRenderer? offscreen;

    private bool devicePages;

    internal void PrepareCapture(ITriangleRenderer display, Ff9Battle battle, Action<ITriangleRenderer, Ff9BattleGroundCapture, int, float>? drawGround)
    {
        devicePages = display is IFramebufferTextureRenderer;
        if (targetOwner == null)
        {
            return;
        }

        foreach (BattlePerformance.Playback effect in targetOwner.Effects)
        {
            int elapsed = battle.Frame - 1 - effect.Start;
            if ((uint)elapsed >= effect.Frames.Count || targetOwner.Miss && !effect.Overlay)
            {
                targets.Remove(effect);
                continue;
            }

            if (!targets.TryGetValue(effect, out TargetState? state))
            {
                state = new TargetState();
                targets.Add(effect, state);
            }

            // The game clock can advance more than once per presentation.
            // Reconstruct only intervening writes, never the main scene.
            for (int i = state.Frame + 1; i <= elapsed; i++)
            {
                Ff9BattleEffectFrame frame = effect.Frames[i];
                state.Previous = state.Latest;
                state.Writes.Clear();
                if (frame.Ground is { } request && request != state.Request)
                {
                    if (drawGround == null)
                    {
                        state.Ground = new CapturedPage(new PixelImage(256, 256), null);
                    }
                    else
                    {
                        ITriangleRenderer renderer = Offscreen();
                        renderer.Begin(256, 256, new Vector4(new Vector3(7f / 256), 0), 0);
                        try
                        {
                            drawGround(renderer, request, effect.Start + request.Frame + 1, frame.BackgroundIntensity / 128f);
                            state.Ground = ReadTarget(renderer, generated: false);
                        }
                        finally
                        {
                            renderer.End();
                        }
                    }
                    state.Request = request;
                }
                if (frame.WritesArea)
                {
                    ITriangleRenderer renderer = Offscreen();
                    renderer.Begin(TargetWidth, 256, new Vector4(0, 0, 0, 1), 0);
                    try
                    {
                        if (state.Previous != null)
                        {
                            RestoreTarget(renderer, state.Previous);
                        }
                        DrawPackets(renderer, effect.EffectId, frame, Vector2.Zero, 1, state, writing: true);
                    }
                    finally
                    {
                        renderer.End();
                    }
                }
                state.Frame = i;
            }
        }
    }

    private ITriangleRenderer Offscreen()
    {
        offscreen ??= captureFactory?.Invoke() ?? throw new NotSupportedException("This FFIX effect needs an offscreen triangle renderer.");
        if (offscreen is not IFramebufferCaptureRenderer || offscreen is not IDisposable)
        {
            throw new NotSupportedException("The offscreen renderer must support framebuffer readback and disposal.");
        }
        return offscreen;
    }

    private static void RestoreTarget(ITriangleRenderer renderer, CapturedPage page)
    {
        TriangleMaterial material = new(page.Image, TriangleBlend.Replace, TriangleDepthComparison.Always, false, Sampler: TriangleSampler.PointClamp) { Framebuffer = page.Texture };
        TriangleVertex Corner(Vector2 uv) => new(uv * new Vector2(TargetWidth, 256), 0, 1, uv, Vector4.One);
        TriangleVertex a = Corner(Vector2.Zero);
        TriangleVertex b = Corner(Vector2.UnitX);
        TriangleVertex c = Corner(Vector2.UnitY);
        TriangleVertex d = Corner(Vector2.One);
        renderer.Draw(a, b, c, material);
        renderer.Draw(c, b, d, material);
    }

    private CapturedPage ReadTarget(ITriangleRenderer renderer, bool generated)
    {
        int width = generated ? TargetWidth : 256;
        if (devicePages && renderer is IFramebufferTextureRenderer gpu)
        {
            IFramebufferTexture surface = AcquireScreen(gpu, width, 256);
            gpu.CaptureTexture(new PixelBounds(0, 0, width, 256), surface, generated ? FramebufferFormat.Rgb565 : FramebufferFormat.Rgba32, flipY: !generated);
            return new CapturedPage(null, surface);
        }
        if (!((IFramebufferCaptureRenderer)renderer).TryCaptureArgb(out uint[] pixels) || pixels.Length != width * 256)
        {
            throw new InvalidDataException("Unable to read the battle effect render target.");
        }

        PixelImage image = new(width, 256);
        for (int i = 0; i < pixels.Length; i++)
        {
            uint pixel = pixels[i];
            byte r = (byte)(pixel >> 16);
            byte g = (byte)(pixel >> 8);
            byte b = (byte)pixel;
            // The arena camera renders top-down into our surface. Its page
            // is sampled from the bottom. E4 geometry already uses page UVs.
            int destination = generated ? i : i ^ 0xFF00;
            image.Pixels[destination] = generated
                ? new Rgba32((byte)((r & 248) | r >> 5), (byte)((g & 252) | g >> 6), (byte)((b & 248) | b >> 5), 255)
                : new Rgba32(r, g, b, (byte)(pixel >> 24));
        }
        return new CapturedPage(image, null);
    }
}
