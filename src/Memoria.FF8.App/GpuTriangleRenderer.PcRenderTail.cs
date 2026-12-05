using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

public sealed partial class GpuTriangleRenderer
{
    private RenderTarget2D? firstPcCaptureTarget;
    private RenderTarget2D? secondPcCaptureTarget;
    private GpuPcCaptureSource? currentPcCapture;

    private readonly record struct GpuPcTailTexture(Texture2D Texture, Vector4 ChannelMaximum, Vector4 Diffuse);

    public INativeBattlePcFramebufferCaptureSource? TryDrawBattlePcFramebufferTail(INativeBattlePcFramebufferCaptureSource? previous, NativeBattlePcFramebufferCaptureProfile profile, NativeBattlePcRenderViewport viewport, ReadOnlySpan<TriangleVertex> vertices, TriangleBlend blend, uint diffuseArgb)
    {
        if (viewport.X < 0 || viewport.Y < 0 || viewport.Width <= 0 || viewport.Height <= 0 || viewport.X > profile.SurfaceWidth - viewport.Width || viewport.Y > profile.SurfaceHeight - viewport.Height)
        {
            return null;
        }

        PixelBounds source = new(0, 0, width, height);
        ValidateCentreCapture(width, height, source, profile.SurfaceWidth, profile.SurfaceHeight);
        PrepareCentreCaptureEffect();
        const int size = NativeBattlePcFramebufferCaptureState.Size;
        RenderTarget2D captureTarget = firstPcCaptureTarget is not null && ReferenceEquals(currentPcCapture?.Target, firstPcCaptureTarget)
            ? secondPcCaptureTarget ??= new(device, size, size, false, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents)
            : firstPcCaptureTarget ??= new(device, size, size, false, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
        Vector4 sampling = new(viewport.X << 16, viewport.Y << 16, (viewport.Width << 16) / size, (viewport.Height << 16) / size);
        if (!TryRenderCentreCapture(width, height, source, profile.SurfaceWidth, profile.SurfaceHeight, sampling, captureTarget))
        {
            return null;
        }

        if (currentPcCapture is null || !ReferenceEquals(currentPcCapture, previous))
        {
            currentPcCapture?.Detach();
            currentPcCapture = new(this);
        }
        currentPcCapture.Publish(captureTarget, profile.Format);

        NativeBattlePcFramebufferFormat format = profile.Format;
        Vector4 channels = new(ChannelMaximum(format.RedMask), ChannelMaximum(format.GreenMask), ChannelMaximum(format.BlueMask), ChannelMaximum(format.AlphaMask));
        Vector4 diffuse = new((byte)(diffuseArgb >> 16), (byte)(diffuseArgb >> 8), (byte)diffuseArgb, (byte)(diffuseArgb >> 24));
        TriangleMaterial material = new(null, blend, TriangleDepthComparison.LessEqual, false, 0, TriangleSampler.PointClamp);
        Draw(vertices[0], vertices[1], vertices[2], material);
        Draw(vertices[1], vertices[3], vertices[2], material);
        CloseBatch(FlushReason.Capture);
        SubmitStream(new GpuPcTailTexture(captureTarget, channels, diffuse));
        return currentPcCapture;
    }

    private static uint ChannelMaximum(ushort mask)
    {
        return (uint)mask >> System.Numerics.BitOperations.TrailingZeroCount((uint)mask);
    }

    private void DisposeNativePcTail()
    {
        currentPcCapture?.Detach();
        currentPcCapture = null;
        firstPcCaptureTarget?.Dispose();
        firstPcCaptureTarget = null;
        secondPcCaptureTarget?.Dispose();
        secondPcCaptureTarget = null;
    }

    private void ResetNativePcTail(object? sender, EventArgs args)
    {
        DisposeNativePcTail();
    }

    private sealed class GpuPcCaptureSource(GpuTriangleRenderer owner) : INativeBattlePcFramebufferCaptureSource
    {
        private NativeBattlePcFramebufferCaptureState? words;
        private NativeBattlePcFramebufferFormat? format;

        internal RenderTarget2D? Target { get; private set; }

        internal void Publish(RenderTarget2D target, NativeBattlePcFramebufferFormat pixelFormat)
        {
            Target = target;
            format = pixelFormat;
            words = null;
        }

        public NativeBattlePcFramebufferCaptureState ReadPixels(NativeBattlePcFramebufferCaptureState previous)
        {
            if (words is null)
            {
                using BattleRenderTraceTiming.Scope timing = owner.BattleTrace?.Measure(BattleRenderTracePhase.Readback) ?? default;
                words = previous.CaptureSampledArgb<Color>(owner.ReadCentreCapture(Target!), format!, static color => (uint)(color.A << 24 | color.R << 16 | color.G << 8 | color.B));
            }
            return words;
        }

        internal void Detach()
        {
            _ = ReadPixels(NativeBattlePcFramebufferCaptureState.FromColdProcess());
            Target = null;
        }
    }
}
