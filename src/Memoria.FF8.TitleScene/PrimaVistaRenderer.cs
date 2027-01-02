using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.TitleScene;

internal sealed class PrimaVistaRenderer : IDisposable
{
    // Hull texture coordinates, excluding the transparent margins.
    private static readonly Vector2 HullOrigin = new(668f, 585f);
    private const float HullScale = 176f / 1024f;
    private static readonly Rotor[] Rotors =
    [
        new(new(246, 410), -84f, 31f, 1.65, -0.57f),
        new(new(458, 280), -70f, 21f, -1.32, 0.63f),
        new(new(725, 235), -84f, 28f, 1.51, 0.44f),
        new(new(972, 375), -70f, 28f, -1.46, -0.38f)
    ];

    private static readonly Color Iron = new(11, 18, 35);
    private static readonly Color Bronze = new(109, 81, 57);
    private static readonly Color Brass = new(248, 197, 118);
    private const int VerticesPerBand = 3 * 6;
    private const int BandsPerRotor = 4 * 3 + 9;
    private readonly VertexPositionColor[] vertices = new VertexPositionColor[Rotors.Length * BandsPerRotor * VerticesPerBand];
    private readonly GraphicsDevice graphicsDevice;
    private readonly Texture2D hull;
    private readonly SpriteBatch sprites;
    private readonly BasicEffect effect;
    private readonly DynamicVertexBuffer buffer;
    private int vertexCount;
    private float feather;

    public PrimaVistaRenderer(GraphicsDevice graphicsDevice)
    {
        this.graphicsDevice = graphicsDevice;
        hull = TitleSceneRenderer.LoadArtwork(graphicsDevice, "PrimaVista");
        sprites = new SpriteBatch(graphicsDevice);
        effect = new BasicEffect(graphicsDevice) { VertexColorEnabled = true };
        buffer = new DynamicVertexBuffer(graphicsDevice, VertexPositionColor.VertexDeclaration, vertices.Length, BufferUsage.WriteOnly);
    }

    public void Draw(Rectangle bounds, double seconds)
    {
        float scale = MathF.Min(bounds.Height / 941f, bounds.Width / 760f);
        float centreX = bounds.X + MathF.Max(0.145f * bounds.Width, 115f * scale);

        // Both lift and pitch come from the same moving wave as the mist at the waterline.
        float stern = PrimaVistaMotion.WaveHeight(-64f, seconds);
        float bow = PrimaVistaMotion.WaveHeight(64f, seconds);
        float pitch = MathF.Atan2(bow - stern, 128f);
        float centreY = bounds.Y + 0.338f * bounds.Height + (stern + bow) * 0.5f * scale;
        Matrix world = Matrix.CreateScale(scale, scale, 1f) * Matrix.CreateRotationZ(pitch) * Matrix.CreateTranslation(centreX, centreY, 0f);

        sprites.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone, transformMatrix: world);
        sprites.Draw(hull, Vector2.Zero, null, Color.White, 0f, HullOrigin, HullScale, SpriteEffects.None, 0f);
        sprites.End();

        vertexCount = 0;
        feather = Math.Clamp(0.9f / scale, 0.35f, 1.5f);
        foreach (Rotor rotor in Rotors)
        {
            AddRotor(rotor, seconds);
        }

        effect.World = world;
        effect.Projection = Matrix.CreateOrthographicOffCenter(0f, graphicsDevice.Viewport.Width, graphicsDevice.Viewport.Height, 0f, -1f, 1f);
        buffer.SetData(vertices, 0, vertexCount, SetDataOptions.Discard);
        graphicsDevice.SetVertexBuffer(buffer);
        foreach (EffectPass pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            graphicsDevice.DrawPrimitives(PrimitiveType.TriangleList, 0, vertexCount / 3);
        }
        graphicsDevice.SetVertexBuffer(null);
    }

    private void AddRotor(Rotor rotor, double seconds)
    {
        Vector2 foot = (rotor.Finial - HullOrigin) * HullScale;
        Vector2 hub = new(foot.X, rotor.HubY);
        Section shaft = Slice(foot, Vector2.UnitX, 0.78f, Iron, Bronze);
        Section neck = Slice(hub, Vector2.UnitX, 0.53f, Iron, Bronze);
        AddBand(shaft, neck);

        float phase = rotor.Phase + (float)(Math.Tau * (seconds % rotor.Period / rotor.Period));
        for (int blade = 0; blade < 4; blade++)
        {
            AddBlade(hub, rotor.Radius, phase + blade * MathHelper.PiOver2, Math.Sign(rotor.Period));
        }

        // Brass cap, bearing and collar over the blade roots.
        Section Cap(float y, float halfWidth, Color rim)
        {
            return Slice(hub + new Vector2(0f, y), Vector2.UnitX, halfWidth, Iron, rim);
        }

        Section pin = Cap(-8f, 0.4f, Brass);
        Section crown = Cap(-7f, 1.6f, Brass);
        Section taper = Cap(-5.6f, 0.7f, Bronze);
        Section top = Cap(-1.6f, 1f, Bronze);
        Section ring = Cap(-0.9f, 2.6f, Brass);
        Section bearing = Cap(1f, 2.4f, Bronze);
        Section bottom = Cap(2f, 0.9f, Bronze);
        Section collar = Cap(5f, 1.5f, Brass);
        Section stem = Cap(6f, 0.75f, Bronze);
        AddBand(pin, crown);
        AddBand(crown, taper);
        AddBand(taper, top);
        AddBand(top, ring);
        AddBand(ring, bearing);
        AddBand(bearing, bottom);
        AddBand(bottom, collar);
        AddBand(collar, stem);
    }

    private void AddBlade(Vector2 hub, float radius, float angle, int direction)
    {
        // Orthographic projection of a horizontal rotor seen just below its disc.
        // The chord is pitched relative to the disc, so its projected width and glint change through a turn.
        const float elevation = 0.235f;
        (float sin, float cos) = MathF.SinCos(angle);
        Vector2 span = new(cos, sin * elevation);
        Vector2 chord = new(-sin, cos * elevation);
        Vector2 normal = Vector2.Normalize(new Vector2(-span.Y, span.X)) * direction;
        Vector2 pitchedChord = chord * (0.9f * direction) + new Vector2(0f, 0.42f);
        float width = Math.Abs(Vector2.Dot(pitchedChord, normal));
        float highlight = MathF.Pow(MathF.Max(0f, 0.76f * cos - 0.65f * sin), 6f);
        Color rim = Color.Lerp(new Color(132, 112, 90), new Color(255, 231, 173), highlight);
        Color face = Color.Lerp(Iron, Bronze, width * 0.55f);
        Vector2 tip = hub + span * radius;
        Section root = Slice(hub, normal, 0.45f, Iron, Bronze);
        Section shoulder = Slice(hub + span * (0.72f * radius), normal, 0.42f + 1.66f * width, face, rim);
        Section end = Slice(tip - span * 1.5f, normal, 0.36f + width, face, rim);
        Section edge = Slice(tip, normal, 0.24f, Color.Transparent, Color.Transparent);
        AddBand(root, shoulder);
        AddBand(shoulder, end);
        AddBand(end, edge);
    }

    // Fade the two outer strips over about one pixel, including on single-sampled targets.
    private Section Slice(Vector2 centre, Vector2 normal, float halfWidth, Color shadow, Color light)
    {
        Vector2 inner = normal * MathF.Max(0.08f, halfWidth - feather * 0.35f);
        Vector2 outer = normal * (halfWidth + feather * 0.65f);
        VertexPositionColor left = new(new Vector3(centre - outer, 0f), Color.Transparent);
        VertexPositionColor dark = new(new Vector3(centre - inner, 0f), shadow);
        VertexPositionColor bright = new(new Vector3(centre + inner, 0f), light);
        VertexPositionColor right = new(new Vector3(centre + outer, 0f), Color.Transparent);
        return new Section(left, dark, bright, right);
    }

    private void AddBand(Section from, Section to)
    {
        AddQuad(from.Left, from.Shadow, to.Left, to.Shadow);
        AddQuad(from.Shadow, from.Light, to.Shadow, to.Light);
        AddQuad(from.Light, from.Right, to.Light, to.Right);
    }

    private void AddQuad(VertexPositionColor a, VertexPositionColor b, VertexPositionColor c, VertexPositionColor d)
    {
        vertices[vertexCount++] = a;
        vertices[vertexCount++] = b;
        vertices[vertexCount++] = c;
        vertices[vertexCount++] = c;
        vertices[vertexCount++] = b;
        vertices[vertexCount++] = d;
    }

    public void Dispose()
    {
        buffer.Dispose();
        effect.Dispose();
        sprites.Dispose();
        hull.Dispose();
    }

    private readonly record struct Rotor(Vector2 Finial, float HubY, float Radius, double Period, float Phase);
    private readonly record struct Section(VertexPositionColor Left, VertexPositionColor Shadow, VertexPositionColor Light, VertexPositionColor Right);
}
