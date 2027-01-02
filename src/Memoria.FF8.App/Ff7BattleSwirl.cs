using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

internal sealed class Ff7BattleSwirl : SceneFeedback
{
    private const int SetupTicks = 3;
    private const int AnimationTicks = 78;
    private const int BlackTick = SetupTicks + AnimationTicks + 1;
    private const int TicksPerSecond = 30;
    private const int FixedUnit = 4096;
    private const int TrailAlpha = 64;

    private double elapsedTicks;
    private int tick;
    private int angle;
    private int zoom = 4160;
    private int zoomVelocity = 4;

    public bool Complete => tick > BlackTick;

    public bool Advance(TimeSpan elapsed)
    {
        int before = tick;
        elapsedTicks += Math.Min(elapsed.TotalSeconds, 0.25) * TicksPerSecond;
        tick = before < BlackTick ? Math.Min((int)elapsedTicks, BlackTick) : (int)elapsedTicks;
        return before < SetupTicks && tick >= SetupTicks;
    }

    public void Draw(GraphicsDevice device, SpriteBatch batch, Rectangle bounds, Action<Rectangle> drawSource)
    {
        if (tick >= BlackTick)
        {
            device.Clear(Color.Black);
            return;
        }

        int animationTick = tick - SetupTicks;
        Texture2D image = AdvanceImage(device, batch, bounds, animationTick, drawSource);
        batch.Begin(samplerState: SamplerState.LinearClamp, blendState: BlendState.Opaque);
        batch.Draw(image, bounds, Color.White);
        batch.End();
    }

    protected override void RenderStep(GraphicsDevice device, SpriteBatch batch, Texture2D source, int animationTick)
    {
        batch.Begin(samplerState: SamplerState.LinearClamp, blendState: BlendState.Opaque);
        batch.Draw(source, source.Bounds, Color.White);
        batch.End();

        // The native capture is mapped through the logical 320x240 viewport with a pivot at (185, 145).
        float x = source.Width / 320f;
        float y = source.Height / 240f;
        float rotation = angle * (MathHelper.TwoPi / FixedUnit);
        Matrix transform = Matrix.CreateScale(1 / x, 1 / y, 1) * Matrix.CreateTranslation(-185, -145, 0) * Matrix.CreateScale(zoom / (float)FixedUnit, zoom / (float)FixedUnit, 1)
            * Matrix.CreateRotationZ(rotation) * Matrix.CreateTranslation(185, 145, 0) * Matrix.CreateScale(x, y, 1);
        int brightness = 128 - 4 * Math.Max(0, animationTick - 46);
        int channel = TrailAlpha * Math.Min(255, brightness * 2) / 255;
        batch.Begin(samplerState: SamplerState.LinearClamp, blendState: BlendState.AlphaBlend, transformMatrix: transform);
        batch.Draw(source, source.Bounds, new Color(channel, channel, channel, TrailAlpha));
        batch.End();

        angle -= (3 * animationTick + 20) / 4;
        zoom += zoomVelocity;
        zoomVelocity += animationTick / 10 + 8;
    }
}
