using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.TitleScene;

internal sealed partial class CrystalRenderer
{
    private readonly record struct Particle(float Side, float Radius, float Phase, float Drift, float Size, float Depth, float Offset);

    private static readonly Particle[] Particles = CreateParticles();

    private static Particle[] CreateParticles()
    {
        Random random = new(9);
        Particle[] particles = new Particle[640];
        for (int i = 0; i < particles.Length; i++)
        {
            float depth = random.NextSingle();
            float spread = (random.NextSingle() + random.NextSingle() - 1f) * (i % 3 == 0 ? 0.058f : 0.017f);
            float radius = i % 4 < 2 ? 0.218f : 0.246f;
            float size = MathF.Pow(depth, 4) * 4f + 2.4f;
            particles[i] = new Particle(i % 2 == 0 ? -1 : 1, radius, random.NextSingle(), 0.028f + 0.033f * depth, size, depth, spread);
        }
        return particles;
    }

    private void DrawMistParticles(Rectangle bounds, double seconds)
    {
        sprites.Begin(SpriteSortMode.Deferred, BlendState.Additive, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone);
        foreach (Particle particle in Particles)
        {
            // Different travel times and depths let the dust overtake the cloud edge.
            double age = particle.Phase + seconds * particle.Drift;
            float progress = (float)(age - Math.Floor(age));
            float arc = progress * MathF.PI;
            float drift = particle.Phase * MathF.Tau + arc * 4;
            float radius = particle.Radius + particle.Offset + MathF.Sin(drift) * 0.006f;
            float u = 0.5f + particle.Side * (0.046f + (radius - 0.046f) * MathF.Sin(arc));
            float v = 0.208f + 0.18f * MathF.Cos(arc) + particle.Offset * 0.6f + MathF.Cos(drift) * 0.007f;
            Vector3 position = new(bounds.X + u * bounds.Width, bounds.Y + v * bounds.Height, 0);
            float twinkle = 0.5f + 0.5f * MathF.Sin(drift * 2.7f + particle.Depth * 31);
            float light = MathF.Sin(arc) * (0.25f + particle.Depth * 0.46f + 0.29f * MathF.Pow(twinkle, 5));
            float size = MathF.Max(2, particle.Size * bounds.Height / 941f);
            DrawGlow(position, new Vector2(size), 0, new Color(1f, 0.79f, 0.46f, light));
            if (particle.Depth > 0.76f)
            {
                DrawGlow(position, new Vector2(size * 4.8f), 0, new Color(1f, 0.52f, 0.12f, light * 0.19f));
            }
        }
        sprites.End();
    }
}
