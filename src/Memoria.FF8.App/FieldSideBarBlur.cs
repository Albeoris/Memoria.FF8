using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

internal sealed class FieldSideBarBlur : IDisposable
{
    private const int StripWidth = 8;
    private const int StripHeight = 48;
    private static readonly int[] BlurWeights = [1, 4, 6, 4, 1];
    private readonly GraphicsDevice device;
    private readonly BlendState accumulate = new()
    {
        ColorSourceBlend = Blend.One,
        ColorDestinationBlend = Blend.One,
        AlphaSourceBlend = Blend.Zero,
        AlphaDestinationBlend = Blend.One
    };
    private RenderTarget2D? target;

    public FieldSideBarBlur(GraphicsDevice device)
    {
        this.device = device;
        device.DeviceReset += ResetTarget;
    }

    public static (Rectangle Left, Rectangle Right)? PrepareForField(ref FieldSideBarBlur? blur, SpriteBatch batch, Texture2D surface, PixelBounds content, Rectangle target, bool linearSampling)
    {
        if (content.Width <= 0 || content.Height <= 0 || content.Width == surface.Width)
        {
            return null;
        }
        var (left, right) = GetDestinations(content, surface.Width, surface.Height, target, linearSampling);
        if (left.Height == 0 || left.Width == 0 && right.Width == 0)
        {
            return null;
        }
        blur ??= new FieldSideBarBlur(surface.GraphicsDevice);
        blur.Prepare(batch, surface, content, left.Width > 0, right.Width > 0);
        return (left, right);
    }

    public void Prepare(SpriteBatch batch, Texture2D field, PixelBounds content, bool left, bool right)
    {
        target ??= new RenderTarget2D(device, StripWidth * 2, StripHeight);
        RenderTargetBinding[] previous = device.GetRenderTargets();
        Viewport viewport = device.Viewport;
        device.SetRenderTarget(target);
        try
        {
            device.Clear(Color.Black);
            batch.Begin(blendState: accumulate, samplerState: SamplerState.LinearClamp);
            if (left)
            {
                AccumulateStrip(batch, field, content, new Rectangle(0, 0, StripWidth, StripHeight), left: true);
            }
            if (right)
            {
                AccumulateStrip(batch, field, content, new Rectangle(StripWidth, 0, StripWidth, StripHeight), left: false);
            }
            batch.End();
        }
        finally
        {
            device.SetRenderTargets(previous);
            device.Viewport = viewport;
        }
    }

    private static void AccumulateStrip(SpriteBatch batch, Texture2D field, PixelBounds content, Rectangle strip, bool left)
    {
        // Sample only inside the field so black bars never enter the filter.
        // The small target and linear upsampling smooth the weighted edge samples.
        int width = Math.Clamp(content.Height / 8, 1, content.Width);
        int spreadX = Math.Min(content.Height / 12, content.Width - width);
        int spreadY = Math.Min(content.Height / 12, content.Height - 1);
        int edge = left ? content.X : content.X + content.Width - width;
        for (int y = 0; y < BlurWeights.Length; y++)
        {
            int sampleY = content.Y + (spreadY * y + 2) / 4;
            for (int x = 0; x < BlurWeights.Length; x++)
            {
                int shift = (spreadX * x + 2) / 4;
                Rectangle source = new(edge + (left ? shift : -shift), sampleY, width, content.Height - spreadY);
                float weight = BlurWeights[x] * BlurWeights[y] / 256f;
                batch.Draw(field, strip, source, Color.White * weight, 0, Vector2.Zero, SpriteEffects.FlipHorizontally, 0);
            }
        }
    }

    public void Draw(SpriteBatch batch, Rectangle left, Rectangle right)
    {
        // Keep a texel on either side of each strip for bilinear filtering.
        if (left.Width > 0)
        {
            batch.Draw(target, left, new Rectangle(1, 0, StripWidth - 2, StripHeight), Color.White);
        }
        if (right.Width > 0)
        {
            batch.Draw(target, right, new Rectangle(StripWidth + 1, 0, StripWidth - 2, StripHeight), Color.White);
        }
    }

    public static (Rectangle Left, Rectangle Right) GetDestinations(PixelBounds content, int surfaceWidth, int surfaceHeight, Rectangle target, bool linearSampling = false)
    {
        int left;
        int right;
        if (linearSampling)
        {
            // A scaled pixel can sample the first scene texel even when its centre lies in the bar.
            double scale = (double)target.Width / surfaceWidth;
            int leftMargin = content.X;
            int rightMargin = surfaceWidth - content.X - content.Width;
            left = target.Left + Math.Max(0, (int)Math.Floor((leftMargin - 0.5) * scale + 0.5));
            right = target.Right - Math.Max(0, (int)Math.Floor((rightMargin - 0.5) * scale + 0.5));
        }
        else
        {
            left = target.X + MapEdge(content.X, surfaceWidth, target.Width);
            right = target.X + MapEdge(content.X + content.Width, surfaceWidth, target.Width);
        }
        int top = target.Y + MapEdge(content.Y, surfaceHeight, target.Height);
        int bottom = target.Y + MapEdge(content.Y + content.Height, surfaceHeight, target.Height);
        return (new Rectangle(target.X, top, left - target.X, bottom - top), new Rectangle(right, top, target.Right - right, bottom - top));
    }

    private static int MapEdge(int edge, int surfaceSize, int targetSize) => (int)Math.Round((double)edge * targetSize / surfaceSize);

    private void ResetTarget(object? sender, EventArgs args)
    {
        target?.Dispose();
        target = null;
    }

    public void Dispose()
    {
        device.DeviceReset -= ResetTarget;
        target?.Dispose();
        accumulate.Dispose();
    }
}
