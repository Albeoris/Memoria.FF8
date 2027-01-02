using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

/// <summary>Retain the source image and apply each simulation step once, independent of presentation cadence.</summary>
internal abstract class SceneFeedback : IDisposable
{
    private RenderTarget2D? previous;
    private RenderTarget2D? next;
    private int renderedTicks;

    protected Texture2D AdvanceImage(GraphicsDevice device, SpriteBatch batch, Rectangle bounds, int animationTick, Action<Rectangle> drawSource)
    {
        if (previous is null || renderedTicks < animationTick)
        {
            RenderTargetBinding[] output = device.GetRenderTargets();
            Viewport viewport = device.Viewport;
            Rectangle scissor = device.ScissorRectangle;
            try
            {
                if (previous is null)
                {
                    previous = new(device, bounds.Width, bounds.Height, false, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
                    next = new(device, bounds.Width, bounds.Height, false, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
                    device.SetRenderTarget(previous);
                    device.Clear(Color.Black);
                    drawSource(previous.Bounds);
                }

                while (renderedTicks < animationTick)
                {
                    device.SetRenderTarget(next);
                    RenderStep(device, batch, previous!, ++renderedTicks);
                    (previous, next) = (next, previous);
                }
            }
            finally
            {
                device.SetRenderTargets(output);
                device.Viewport = viewport;
                device.ScissorRectangle = scissor;
            }
        }
        return previous!;
    }

    protected abstract void RenderStep(GraphicsDevice device, SpriteBatch batch, Texture2D source, int animationTick);

    public virtual void Dispose()
    {
        previous?.Dispose();
        next?.Dispose();
    }
}
