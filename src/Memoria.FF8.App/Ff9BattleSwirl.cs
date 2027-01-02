using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

internal sealed class Ff9BattleSwirl(bool random, bool world, bool dialogVisible, bool clockwise) : SceneFeedback
{
    private const int LastFrame = 121;
    private readonly int delay = dialogVisible ? 9 : 2;
    private readonly int rate = world ? Ff9Session.WorldTicksPerSecond : Ff9Session.FieldTicksPerSecond;
    private readonly float turn = (clockwise ? 1 : -1) * MathF.PI / 80;
    private Effect? spiral;
    private int clock;
    private Vector2 pivot;

    public int Frame => clock / Ff9Session.FieldTicksPerSecond - delay;
    public bool Complete => Frame > LastFrame;
    public bool SoundDue => Frame == 0 && clock % Ff9Session.FieldTicksPerSecond < rate;
    public bool MusicDue => Frame * 10 >= rate * 13;

    public void Advance()
    {
        clock += rate;
    }

    public Texture2D Image(GraphicsDevice device, SpriteBatch batch, Texture2D source, System.Numerics.Vector2? anchor)
    {
        Rectangle area = Fit(source.Bounds);
        return AdvanceImage(device, batch, area, Frame, bounds =>
        {
            pivot = anchor is { } actor ? new Vector2((actor.X - area.X) / area.Width, (actor.Y - area.Y) / area.Height) : new Vector2(0.5f);
            if (area.Width > 2 && area.Height > 2)
            {
                bounds.Inflate(-1, -1);
                area.Inflate(-1, -1);
            }
            batch.Begin(samplerState: SamplerState.PointClamp, blendState: BlendState.Opaque);
            batch.Draw(source, bounds, area, Color.White);
            batch.End();
        });
    }

    public static Rectangle Fit(Rectangle bounds)
    {
        float scale = Math.Min(bounds.Width / 320f, bounds.Height / 224f);
        int width = Math.Max(1, (int)(320 * scale));
        int height = Math.Max(1, (int)(224 * scale));
        return new Rectangle(bounds.X + (bounds.Width - width) / 2, bounds.Y + (bounds.Height - height) / 2, width, height);
    }

    protected override void RenderStep(GraphicsDevice device, SpriteBatch batch, Texture2D source, int animationTick)
    {
        int age = animationTick - 1;
        float zoom = 1 + age * (random ? 0.006f : -0.008f);
        float gain = random ? 0.1f : Math.Max(0, 0.1f - 0.002f * Math.Max(0, age - 15));
        spiral ??= EmbeddedEffect.Load(device, "SceneFeedback");
        spiral.Parameters["InverseSize"].SetValue(new Vector2(1f / source.Width, 1f / source.Height));
        spiral.Parameters["SourceFrame"].SetValue(source);
        spiral.Parameters["Pivot"].SetValue(pivot);
        spiral.Parameters["Rush"].SetValue(new Vector4(age * turn, zoom, age * 0.0008f, gain));
        batch.Begin(samplerState: SamplerState.PointClamp, blendState: BlendState.Opaque, effect: spiral);
        batch.Draw(source, source.Bounds, Color.White);
        batch.End();
        spiral.Parameters["SourceFrame"].SetValue((Texture2D?)null);

        if ((animationTick & 1) != 0)
        {
            pivot.X += pivot.X < 0.5f ? 3f / 320 : -3f / 320;
        }
        if ((animationTick & 2) != 0)
        {
            pivot.Y += pivot.Y <= 0.5f ? 3f / 224 : -3f / 224;
        }
        if (!random)
        {
            pivot = Vector2.Lerp(pivot, new Vector2(0.5f), MathF.Sin(MathHelper.ToRadians(14 * animationTick)));
        }
    }

    public override void Dispose()
    {
        spiral?.Dispose();
        base.Dispose();
    }
}
