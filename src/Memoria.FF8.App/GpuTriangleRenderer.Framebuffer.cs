using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

public sealed partial class GpuTriangleRenderer
{
    private sealed class FramebufferTexture(RenderTarget2D target) : IFramebufferTexture
    {
        internal RenderTarget2D Target { get; } = target;
        public int Width => Target.Width;
        public int Height => Target.Height;

        public void Dispose()
        {
            Target.Dispose();
        }
    }

    public IFramebufferTexture CreateFramebufferTexture(int width, int height)
    {
        return new FramebufferTexture(new RenderTarget2D(device, width, height, false, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents));
    }

    public void CaptureTexture(PixelBounds source, IFramebufferTexture destination, FramebufferFormat format = FramebufferFormat.Rgba32, bool flipY = false)
    {
        RenderTarget2D target = GetTarget(destination);
        ValidateCentreCapture(width, height, source, target.Width, target.Height);
        PrepareCentreCaptureEffect();
        if (!TryRenderCentreCapture(width, height, source, target.Width, target.Height, null, target, format: format, flipY: flipY))
        {
            throw new InvalidOperationException("Unable to capture the active framebuffer.");
        }
    }

    private RenderTarget2D GetTarget(IFramebufferTexture surface)
    {
        if (surface is not FramebufferTexture texture || texture.Target.GraphicsDevice != device)
        {
            throw new ArgumentException("Framebuffer textures must belong to this graphics device.", nameof(surface));
        }
        ObjectDisposedException.ThrowIf(texture.Target.IsDisposed, texture);
        return texture.Target;
    }

    private void BindFramebuffer(Texture2D target)
    {
        effect.Parameters[TextureNames[0]].SetValue(target);
        effect.Parameters[TextureSizeNames[0]].SetValue(new Vector2(target.Width, target.Height));
    }
}
