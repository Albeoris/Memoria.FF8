using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.TitleScene;

internal sealed partial class CrystalRenderer : IDisposable
{
    private static readonly Vector3[] Inclusions =
    [
        new(641, 25, 16), new(592, 128, 95), new(730, 195, 66), new(471, 215, 25),
        new(812, 268, 90), new(606, 302, 190), new(901, 298, 20), new(404, 329, 56),
        new(792, 370, 130), new(671, 391, 208), new(440, 448, 120), new(733, 464, 187),
        new(775, 498, 131), new(514, 519, 175), new(556, 553, 214), new(484, 566, 108),
        new(584, 606, 191), new(650, 613, 176), new(662, 667, 161), new(640, 728, 140),
        new(602, 767, 134), new(606, 880, 97), new(613, 927, 89), new(608, 1214, 10)
    ];

    // Follow the gold vein through the lower facets, from the tip back up to the table.
    private static readonly Vector3[] Vein =
    [
        new(608, 808, 118), new(647, 763, 130), new(663, 712, 144), new(635, 672, 162),
        new(586, 626, 185), new(590, 575, 190), new(638, 520, 195), new(733, 464, 187)
    ];

    private const float GlowSize = 64f;
    private static readonly Vector2 GlowOrigin = new(GlowSize * 0.5f);
    private readonly GraphicsDevice graphicsDevice;
    private readonly Texture2D crystal;
    private readonly Texture2D glow;
    private readonly BasicEffect effect;
    private readonly SpriteBatch sprites;
    private readonly VertexPositionColorTexture[] vertices = new VertexPositionColorTexture[CrystalMesh.Triangles.Length * 3];
    private readonly DynamicVertexBuffer buffer;

    public CrystalRenderer(GraphicsDevice graphicsDevice)
    {
        this.graphicsDevice = graphicsDevice;
        crystal = TitleSceneRenderer.LoadArtwork(graphicsDevice, "Crystal");
        effect = new BasicEffect(graphicsDevice)
        {
            VertexColorEnabled = true,
            TextureEnabled = true,
            Texture = crystal,
            DiffuseColor = new Vector3(1.5f)
        };
        buffer = new DynamicVertexBuffer(graphicsDevice, VertexPositionColorTexture.VertexDeclaration, vertices.Length, BufferUsage.WriteOnly);
        sprites = new SpriteBatch(graphicsDevice);
        glow = CreateGlow(graphicsDevice);
    }

    public void Draw(Rectangle bounds, double seconds)
    {
        DrawMistParticles(bounds, seconds);
        float rise = (float)Math.Sin(seconds * Math.Tau / 6.4);
        float yaw = 0.115f * (float)Math.Sin(seconds * Math.Tau / 11.6);
        float pitch = 0.035f * (float)Math.Sin(seconds * Math.Tau / 8.3);
        float roll = 0.009f * (float)Math.Sin(seconds * Math.Tau / 9.7);
        Matrix rotation = Matrix.CreateFromYawPitchRoll(yaw, pitch, roll);
        float scale = Math.Min(bounds.Height * 0.422f / 1206f, bounds.Width * 0.8f / 670f);
        Vector3 center = new(bounds.X + bounds.Width * 0.5f, bounds.Y + bounds.Height * (0.293f - rise * 0.006f), 0);
        Matrix world = Matrix.CreateTranslation(-608f, -619f, -85f) * rotation * Matrix.CreateScale(scale) * Matrix.CreateTranslation(center);

        LightFacets(rotation, seconds);
        effect.World = world;
        effect.Projection = Matrix.CreateOrthographicOffCenter(0, graphicsDevice.Viewport.Width, graphicsDevice.Viewport.Height, 0, -bounds.Height, bounds.Height);
        graphicsDevice.BlendState = BlendState.AlphaBlend;
        graphicsDevice.DepthStencilState = DepthStencilState.None;
        graphicsDevice.RasterizerState = RasterizerState.CullNone;
        graphicsDevice.SamplerStates[0] = SamplerState.LinearClamp;
        buffer.SetData(vertices, 0, vertices.Length, SetDataOptions.Discard);
        graphicsDevice.SetVertexBuffer(buffer);
        effect.CurrentTechnique.Passes[0].Apply();
        graphicsDevice.DrawPrimitives(PrimitiveType.TriangleList, 0, CrystalMesh.Triangles.Length);
        graphicsDevice.SetVertexBuffer(null);

        DrawGlints(world, scale, seconds);
    }

    private void LightFacets(Matrix rotation, double seconds)
    {
        // The highlight is constant across a polished face. Light transmitted through the cut varies along the edges.
        Vector3 light = Vector3.Normalize(new Vector3(0.95f * (float)Math.Cos(seconds * 0.87), 0.7f * (float)Math.Sin(seconds * 1.16) - 0.3f, 0.62f));
        Vector3 halfVector = Vector3.Normalize(light + Vector3.UnitZ);
        float phase = (float)(seconds * 1.45 % Math.Tau);
        int index = 0;
        foreach (var (a, b, c) in CrystalMesh.Triangles)
        {
            Vector3 first = CrystalMesh.Points[a];
            Vector3 second = CrystalMesh.Points[b];
            Vector3 third = CrystalMesh.Points[c];
            Vector3 normal = Vector3.Normalize(Vector3.TransformNormal(Vector3.Cross(second - first, third - first), rotation));
            float specular = MathF.Pow(Math.Max(0, Vector3.Dot(normal, halfVector)), 28);
            float brightness = 0.91f + 0.09f * Vector3.Dot(normal, light) + 0.38f * specular;
            vertices[index++] = Shade(first, brightness, phase);
            vertices[index++] = Shade(second, brightness, phase);
            vertices[index++] = Shade(third, brightness, phase);
        }
    }

    private VertexPositionColorTexture Shade(Vector3 point, float brightness, float phase)
    {
        float wave = 0.5f + 0.5f * MathF.Sin(point.Y * 0.011f - point.X * 0.006f + phase);
        float transmission = wave * wave * 0.17f;
        Vector3 color = new(brightness + transmission, brightness + transmission * 0.75f, brightness + transmission * 0.45f);
        return new VertexPositionColorTexture(point, new Color(color / 1.5f), new Vector2(point.X / crystal.Width, point.Y / crystal.Height));
    }

    private void DrawGlints(Matrix world, float scale, double seconds)
    {
        sprites.Begin(SpriteSortMode.Deferred, BlendState.Additive, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone);
        float pulse = 0.5f + 0.5f * (float)Math.Sin(seconds * 1.93);
        Vector3 star = Vector3.Transform(CrystalMesh.Points[17], world);
        DrawGlow(star, new Vector2(740, 670) * scale, 0, new Color(1f, 0.47f, 0.08f, 0.10f + pulse * 0.05f));
        DrawGlow(star, new Vector2(800, 17) * scale, 0.08f, new Color(1f, 0.78f, 0.37f, 0.12f + pulse * 0.26f));
        DrawSpark(star, scale * (245f + 80f * pulse), 0.22f, 0.6f + pulse * 0.4f);

        for (int i = 0; i < Inclusions.Length; i++)
        {
            float twinkle = (float)Math.Sin(seconds * (0.95 + i % 5 * 0.14) + i * 2.4);
            float energy = MathF.Pow(twinkle, 12);
            if (energy > 0.01f)
            {
                Vector3 position = Vector3.Transform(Inclusions[i], world);
                DrawSpark(position, scale * (51 + i % 4 * 13), 0.22f + i * 0.87f, energy);
            }
        }

        for (int i = 0; i < 12; i++)
        {
            double cycle = seconds / 4.8 + i / 12d;
            float progress = (float)(cycle - Math.Floor(cycle));
            float distance = progress * (Vein.Length - 1);
            int segment = Math.Min((int)distance, Vein.Length - 2);
            Vector3 point = Vector3.CatmullRom(Vein[Math.Max(0, segment - 1)], Vein[segment], Vein[segment + 1], Vein[Math.Min(Vein.Length - 1, segment + 2)], distance - segment);
            float energy = MathF.Sin(progress * MathF.PI);
            point.X += 11f * (float)Math.Sin(seconds * 3.2 + i * 2.5);
            Vector3 position = Vector3.Transform(point, world);
            if (i % 4 == 0)
            {
                DrawGlow(position, new Vector2(112f * scale), 0, new Color(1f, 0.55f, 0.04f, energy * 0.5f));
                DrawSpark(position, 71f * scale, 0.17f, energy);
            }
            DrawGlow(position, new Vector2(22f * scale), 0, new Color(1f, 0.8f, 0.3f, energy));
        }
        sprites.End();
    }

    private void DrawSpark(Vector3 position, float size, float angle, float energy)
    {
        Color light = new(1f, 0.96f, 0.77f, energy);
        DrawGlow(position, new Vector2(size * 0.65f), 0, new Color(1f, 0.62f, 0.18f, energy * 0.65f));
        DrawGlow(position, new Vector2(size, Math.Max(2, size * 0.064f)), angle, light);
        DrawGlow(position, new Vector2(Math.Max(2, size * 0.064f), size), angle, light);
    }

    private void DrawGlow(Vector3 position, Vector2 size, float angle, Color color)
    {
        sprites.Draw(glow, new Vector2(position.X, position.Y), null, color, angle, GlowOrigin, size / GlowSize, SpriteEffects.None, 0);
    }

    private static Texture2D CreateGlow(GraphicsDevice device)
    {
        int side = (int)GlowSize;
        Color[] pixels = new Color[side * side];
        for (int y = 0; y < side; y++)
        {
            for (int x = 0; x < side; x++)
            {
                Vector2 offset = (new Vector2(x + 0.5f, y + 0.5f) - GlowOrigin) * (2f / side);
                float attenuation = Math.Max(0, 1 - offset.Length());
                pixels[y * side + x] = new Color(1f, 1f, 1f, attenuation * attenuation);
            }
        }
        Texture2D texture = new(device, side, side);
        texture.SetData(pixels);
        return texture;
    }

    public void Dispose()
    {
        glow.Dispose();
        sprites.Dispose();
        buffer.Dispose();
        effect.Dispose();
        crystal.Dispose();
    }
}
