using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public readonly record struct BattleCamera(Vector3 Eye, Vector3 Target, float FieldOfView = 0.8f, float VerticalCenter = 0.5f)
{
    public Matrix4x4 ViewMatrix
    {
        get
        {
            Matrix4x4 roll = Matrix4x4.CreateRotationZ(-NativeRoll * (2 * MathF.PI / 4096));
            return roll * Matrix4x4.CreateLookAt(Vector3.Transform(Eye, roll), Vector3.Transform(Target, roll), Vector3.UnitY);
        }
    }

    public Matrix4x4 NativeViewMatrix => Matrix4x4.CreateScale(0.01f, -0.01f, -0.01f) * ViewMatrix;
    public short NativeRoll { get; init; }
    public float HorizontalCenter { get; init; } = 0.5f;
    // Original B8B7F0/B8B800 bootstrap tuple,500541/500560 focal512,500900 projection center(160,108).
    // The live scene selects its installed introduction endpoint instead of this bootstrap view.
    public static BattleCamera NativeInitial => FromNative(new BattleStageCamera(new Vector3(10000, -3000, 5000), new Vector3(0, -500, 0), 512));

    public static BattleCamera FromNative(BattleStageCamera camera, short roll = 0)
    {
        return FromNative(camera.NativeEye, camera.NativeTarget, camera.FocalLength, roll);
    }

    public static BattleCamera FromNative(Vector3 eye, Vector3 target, int focalLength, short roll)
    {
        if (focalLength <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(focalLength));
        }
        // Native50CBA0/50F900 use positive-down Y and positive-forward Z. A half-turn about X
        // reconciles that camera basis with CreateLookAt without reversing projected winding.
        Vector3 World(Vector3 native) => new Vector3(native.X, -native.Y, -native.Z) / 100f;
        return new BattleCamera(World(eye), World(target), 2 * MathF.Atan(120f / focalLength), 108f / 240) { NativeRoll = roll };
    }
}

public sealed record BattleActorDraw(BattleModel Model, Vector3 Position, float Facing = 0, int Animation = 0, float Frame = 0, Vector3 AttackOffset = default, bool Visible = true, float Opacity = 1, float GroundOffset = 0, bool LoopAnimation = true)
{
    public string? ActorId { get; init; }
    public NativeBattleDecodedPose? NativePose { get; init; }
    public uint MeshMask { get; init; } = uint.MaxValue;
    public NativeBattleModelTextureBinding? NativeTextureBinding { get; init; }
    public NativeBattleEffectTextureState? NativeTextures { get; init; }
}

/// <summary>Perspective-correct battle renderer for original stage and skeletal DAT assets.</summary>
public sealed partial class BattleRenderer
{
    private byte[] pixels;
    private float[] depth;
    private Matrix4x4 view;
    private float focal;
    private float centerX;
    private float centerY;
    private bool sceneProjectionReady;
    private readonly record struct Vertex(Vector3 Position, Vector2 Uv, Vector4 Color);
    private readonly record struct Screen(float X, float Y, float InverseZ, Vector2 UvOverZ, Vector4 ColorOverZ);

    public BattleRenderer(int width, int height, PixelBounds? projectionBounds = null)
        : this(width, height, projectionBounds, null, null)
    {
    }

    private BattleRenderer(int width, int height, PixelBounds? projectionBounds, byte[]? replayPixels, float[]? replayDepth, bool opaqueModelPreview = false, List<NativeRasterTriangle>? replayTriangles = null)
    {
        if (width < 1 || height < 1 || (!opaqueModelPreview && (width > 4096 || height > 4096)))
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }
        this.opaqueModelPreview = opaqueModelPreview;
        Width = width;
        Height = height;
        ProjectionBounds = projectionBounds ?? new PixelBounds(0, 0, width, height);
        if (ProjectionBounds.Width <= 0 || ProjectionBounds.Height <= 0 || ProjectionBounds.X < 0 || ProjectionBounds.Y < 0 || ProjectionBounds.Width > width - ProjectionBounds.X || ProjectionBounds.Height > height - ProjectionBounds.Y)
        {
            throw new ArgumentOutOfRangeException(nameof(projectionBounds));
        }
        pixels = replayPixels ?? [];
        depth = replayDepth ?? [];
        nativeTriangles = replayTriangles ?? [];
    }

    public ITriangleRenderer? TriangleRenderer { get; set; }
    internal bool ExternalTargetOwnsOutput { get; init; }

    public int Width { get; }
    public int Height { get; }
    public PixelBounds ProjectionBounds { get; }
    public int DrawnTriangles { get; private set; }

    public bool TryProject(Vector3 position, out Vector2 screen)
    {
        if (!sceneProjectionReady)
        {
            screen = default;
            return false;
        }
        Vector3 transformed = Vector3.Transform(position, view);
        if (transformed.Z >= -0.25f)
        {
            screen = default;
            return false;
        }
        screen = new Vector2(centerX - transformed.X * focal / transformed.Z, centerY + transformed.Y * focal / transformed.Z);
        return float.IsFinite(screen.X) && float.IsFinite(screen.Y);
    }

    public byte[] Render(BattleStage stage, IReadOnlyList<BattleActorDraw> actors, BattleCamera? camera = null, TimeSpan? animationClock = null, NativeBattlePreparedPrimitiveFrame? effect = null, NativeBattleEffectTextureState? effectTextures = null, INativeBattleEffectTextureSource? effectTextureSource = null, bool drawStage = true, NativeBattleStageColor stageColor = default, NativeBattleSummonColors? stageColorRules = null)
    {
        Begin(camera ?? BattleCamera.NativeInitial);
        TriangleRenderer?.Begin(Width, Height, new Vector4(17f / 255, 20f / 255, 29f / 255, 1), 0);
        if (drawStage)
        {
            foreach (BattleMesh mesh in stage.Meshes)
            {
                Draw(mesh, mesh.Vertices.Select(vertex => vertex.Position).ToArray(), stage.Textures, 1, stagePages: stage.NativePages, animationClock: animationClock, stageColor: stageColor, stageColorRules: stageColorRules);
            }
        }
        foreach (BattleActorDraw actor in actors.Where(actor => actor.Visible))
        {
            DrawActor(actor);
        }
        if (effect is { LastCommands.IsEmpty: false })
        {
            ITriangleRenderer? host = TriangleRenderer;
            try
            {
                if (host is not null)
                {
                    TriangleRenderer = new EffectOverlayPass(host);
                }
                RenderNativePrimitiveFrame(effect, effectTextures, capabilities: NativeBattlePrimitiveCapabilities.PrimaryRgba8(), effectTextureSource: effectTextureSource, overlay: true);
            }
            finally
            {
                TriangleRenderer = host;
            }
        }
        TriangleRenderer?.End();
        return RenderOutput();
    }

    internal sealed class EffectOverlayPass(ITriangleRenderer host) : ITriangleRenderer
    {
        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
        }

        public void End()
        {
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            host.Draw(a, b, c, material with { DepthComparison = TriangleDepthComparison.Always, DepthWrite = false });
        }
    }

    private void Begin(BattleCamera camera, bool transparentBackground = false)
    {
        sceneProjectionReady = true;
        actorBounds.Clear();
        if (camera.Eye == camera.Target || camera.FieldOfView <= 0 || camera.FieldOfView >= MathF.PI || camera.VerticalCenter is <= 0 or >= 1 || !float.IsFinite(camera.HorizontalCenter))
        {
            throw new ArgumentOutOfRangeException(nameof(camera));
        }
        //5033E0 first rotates both native eye/target around Z, then composes the look-at matrix with that rotation.
        //The renderer's half-turn about X reverses the native Z rotation angle.
        view = camera.ViewMatrix;
        focal = ProjectionBounds.Height / (2 * MathF.Tan(camera.FieldOfView / 2));
        centerX = ProjectionBounds.X + ProjectionBounds.Width * camera.HorizontalCenter;
        centerY = ProjectionBounds.Y + ProjectionBounds.Height * camera.VerticalCenter;
        if (TriangleRenderer is null)
        {
            EnsureSoftwareBuffers();
            Array.Clear(pixels);
            Array.Fill(depth, float.NegativeInfinity);
        }
        DrawnTriangles = 0;
        for (int index = 0; !transparentBackground && TriangleRenderer is null && index < pixels.Length; index += 4)
        {
            pixels[index] = 17;
            pixels[index + 1] = 20;
            pixels[index + 2] = 29;
            pixels[index + 3] = 255;
        }
    }

    private void EnsureSoftwareBuffers()
    {
        _ = EnsureSoftwarePixels();
        if (depth.Length == 0)
        {
            depth = new float[checked(Width * Height)];
        }
    }

    private byte[] EnsureSoftwarePixels()
    {
        if (pixels.Length == 0)
        {
            pixels = new byte[checked(Width * Height * 4)];
        }
        return pixels;
    }

    private byte[] RenderOutput() => TriangleRenderer is not null && ExternalTargetOwnsOutput ? [] : EnsureSoftwarePixels();

    private void DrawActor(BattleActorDraw actor)
    {
        bool edited = actor.Model.EditableOverride is not null || actor.Model.VisualRig is not null;
        if (!edited && actor.NativeTextures is not null && actor.NativeTextureBinding is null)
        {
            throw new NotSupportedException("Native actor VRAM sampling requires its original507400 allocation binding.");
        }
        IReadOnlyList<Vector3[]> pose = !edited && actor.NativePose is { } native ? actor.Model.PoseNative(native) : actor.Model.Pose(actor.Animation, actor.Frame, actor.LoopAnimation);
        IReadOnlyList<NativeBattleTextureReplacement>? replacements = !edited && actor.NativeTextureBinding is { } binding ? NativeBattleTextureReplacements.Bind(actor.Model, binding, actor.Model.NativeWeaponTexturePack is not null) : null;
        Dictionary<(ushort Page, ushort Clut), PixelImage> replacementPages = [];
        Matrix4x4 transform = Matrix4x4.CreateRotationY(actor.Facing) * Matrix4x4.CreateTranslation(actor.Position + actor.AttackOffset - Vector3.UnitY * actor.GroundOffset);
        for (int mesh = 0; mesh < actor.Model.PresentationMeshes.Count; mesh++)
        {
            if (actor.Model.VisualRig is null ? (actor.MeshMask & (1u << (mesh & 31))) == 0 : actor.MeshMask == 0)
            {
                continue;
            }
            Vector3[] vertices = pose[mesh].Select(position => Vector3.Transform(position, transform)).ToArray();
            if (actor.ActorId is string actorId && actor.Opacity > 0)
            {
                foreach (Vector3 vertex in vertices)
                {
                    if (TryProject(vertex, out Vector2 screen))
                    {
                        ObserveActorPoint(actorId, screen);
                    }
                }
            }
            Draw(actor.Model.PresentationMeshes[mesh], vertices, actor.Model.PresentationTextures, actor.Opacity, edited ? null : actor.NativeTextureBinding, edited ? null : actor.NativeTextures, replacements, replacementPages);
        }
    }

    private void Draw(BattleMesh mesh, Vector3[] positions, IReadOnlyList<PixelImage> textures, float opacity, NativeBattleModelTextureBinding? nativeBinding = null, NativeBattleEffectTextureState? nativeTextures = null, IReadOnlyList<NativeBattleTextureReplacement>? replacements = null, Dictionary<(ushort Page, ushort Clut), PixelImage>? replacementPages = null, IReadOnlyDictionary<(ushort Page, ushort Clut), Memoria.FF8.Resources.AssetHandle<Memoria.FF8.Resources.TextureValue>>? stagePages = null, TimeSpan? animationClock = null, NativeBattleStageColor stageColor = default, NativeBattleSummonColors? stageColorRules = null)
    {
        Vector3[] transformed = positions.Select(position => Vector3.Transform(position, view)).ToArray();
        foreach (BattleFace face in mesh.Faces)
        {
            NativeBattleFaceMaterialView? material = nativeBinding is null ? null : NativeBattleFaceMaterialBinding.Read507550(face.NativeMaterial ?? throw new NotSupportedException("Native actor VRAM rendering requires the original polygon CLUT/page/UV fields."), nativeBinding);
            PixelImage texture = material is { } bound ? BattleActorTexturePages.GetNative(nativeTextures ?? throw new NotSupportedException("Native actor material requires its retained original VRAM owner."), bound.TexturePage, bound.Clut) : textures[face.Texture];
            if (stagePages is not null && face.NativeMaterial is { } originalMaterial && stagePages.TryGetValue(((ushort)(originalMaterial.TexturePage & 0x19F), (ushort)(originalMaterial.Clut & 0x7FFF)), out var handle) && handle.Value.IsReplacement)
            {
                material = new NativeBattleFaceMaterialView(originalMaterial);
                texture = handle.Value.Animation?.At(animationClock ?? TimeSpan.Zero) ?? handle.Value.Image;
            }
            if (material is { } selectedMaterial && replacements is { Count: > 0 })
            {
                var key = (selectedMaterial.TexturePage, selectedMaterial.Clut);
                if (!replacementPages!.TryGetValue(key, out PixelImage? selected))
                {
                    selected = NativeBattleEffectTextureReader.ApplyModelReplacements(texture, nativeTextures!, selectedMaterial.TexturePage, selectedMaterial.Clut, 0, 0, null, replacements);
                    replacementPages.Add(key, selected);
                }
                texture = selected;
            }
            Vector2 textureScale = material is null ? ResourceTextureList.PhysicalScale(textures, face.Texture) : new Vector2(texture.Width / 256f, texture.Height / 256f);
            Vertex At(int index)
            {
                Vector4 color = face.VertexColors?[index] ?? Vector4.One;
                if (stageColorRules is not null)
                {
                    uint rgb = (uint)MathF.Round(255 * color.X) | ((uint)MathF.Round(255 * color.Y) << 8) | ((uint)MathF.Round(255 * color.Z) << 16);
                    uint tinted = stageColorRules.Interpolate(rgb, stageColor.Depth, stageColor.TargetRgb);
                    color = new((byte)tinted / 255f, (byte)(tinted >> 8) / 255f, (byte)(tinted >> 16) / 255f, color.W);
                }
                return new(transformed[face.Vertices[index]], (material?.ReadUv(index) ?? face.Uv[index]) * textureScale, color);
            }
            // Native50FDF0/510680 accepts positive projected winding for both triangles and quads.
            // The camera-space plane test is equivalent before near clipping; use the original first three corners.
            Vector3 first = At(0).Position;
            Vector3 second = At(1).Position;
            Vector3 third = At(2).Position;
            if (Vector3.Dot(Vector3.Cross(second - first, third - first), first) <= 0)
            {
                continue;
            }
            Triangle(At(0), At(1), At(face.Vertices.Length == 4 ? 3 : 2), texture, face.Color, opacity, face.VertexColors is not null);
            if (face.Vertices.Length == 4)
            {
                Triangle(At(3), At(2), At(0), texture, face.Color, opacity, face.VertexColors is not null);
            }
        }
    }

    private void Triangle(Vertex a, Vertex b, Vertex c, PixelImage texture, Rgba32 color, float opacity, bool vertexColors)
    {
        const float near = 0.25f;
        Span<Vertex> input = stackalloc Vertex[3] { a, b, c };
        Span<Vertex> clipped = stackalloc Vertex[5];
        int count = 0;
        for (int index = 0; index < 3; index++)
        {
            Vertex current = input[index];
            Vertex previous = input[(index + 2) % 3];
            bool inside = current.Position.Z <= -near;
            bool previousInside = previous.Position.Z <= -near;
            if (inside != previousInside)
            {
                float amount = (-near - previous.Position.Z) / (current.Position.Z - previous.Position.Z);
                clipped[count++] = new Vertex(Vector3.Lerp(previous.Position, current.Position, amount), Vector2.Lerp(previous.Uv, current.Uv, amount), Vector4.Lerp(previous.Color, current.Color, amount));
            }
            if (inside)
            {
                clipped[count++] = current;
            }
        }
        for (int index = 1; index + 1 < count; index++)
        {
            Raster(Project(clipped[0]), Project(clipped[index]), Project(clipped[index + 1]), texture, color, opacity, vertexColors);
        }
    }

    private Screen Project(Vertex vertex)
    {
        float inverse = -1 / vertex.Position.Z;
        return new Screen(centerX + vertex.Position.X * focal * inverse, centerY - vertex.Position.Y * focal * inverse, inverse, vertex.Uv * inverse, vertex.Color * inverse);
    }

    private static float Edge(Screen a, Screen b, float x, float y) => (b.X - a.X) * (y - a.Y) - (b.Y - a.Y) * (x - a.X);

    private void Raster(Screen a, Screen b, Screen c, PixelImage texture, Rgba32 color, float opacity, bool vertexColors)
    {
        float area = Edge(a, b, c.X, c.Y);
        if (Math.Abs(area) < 0.001f)
        {
            return;
        }
        if (TriangleRenderer is { } renderer)
        {
            if (opacity <= 0)
            {
                return;
            }
            Vector4 tint = new(color.R / 128f, color.G / 128f, color.B / 128f, opacity);
            TriangleVertex Convert(Screen vertex) => new(new Vector2(vertex.X, vertex.Y), vertex.InverseZ, vertex.InverseZ, vertex.UvOverZ / vertex.InverseZ / new Vector2(texture.Width, texture.Height), vertexColors ? tint * vertex.ColorOverZ / vertex.InverseZ : tint);
            TriangleMaterial material = new(texture, TriangleBlend.Replace, TriangleDepthComparison.Greater, true, 1f / 255, TriangleSampler.PointClamp)
            {
                DepthMapping = TriangleDepthMapping.Positive,
                DepthScale = 0.25f,
                TextureSelectsAlpha = false,
                PreserveTargetAlpha = false,
                ActorOpacityReplacesAlpha = opaqueModelPreview
            };
            renderer.Draw(Convert(a), Convert(b), Convert(c), material);
            DrawnTriangles++;
            return;
        }
        int left = Math.Clamp((int)MathF.Floor(Math.Min(a.X, Math.Min(b.X, c.X))), 0, Width - 1);
        int right = Math.Clamp((int)MathF.Ceiling(Math.Max(a.X, Math.Max(b.X, c.X))), 0, Width - 1);
        int top = Math.Clamp((int)MathF.Floor(Math.Min(a.Y, Math.Min(b.Y, c.Y))), 0, Height - 1);
        int bottom = Math.Clamp((int)MathF.Ceiling(Math.Max(a.Y, Math.Max(b.Y, c.Y))), 0, Height - 1);
        DrawnTriangles++;
        for (int y = top; y <= bottom; y++)
        {
            for (int x = left; x <= right; x++)
            {
                float wa = Edge(b, c, x + 0.5f, y + 0.5f) / area;
                float wb = Edge(c, a, x + 0.5f, y + 0.5f) / area;
                float wc = 1 - wa - wb;
                if (wa < 0 || wb < 0 || wc < 0)
                {
                    continue;
                }
                float inverse = wa * a.InverseZ + wb * b.InverseZ + wc * c.InverseZ;
                int index = y * Width + x;
                if (inverse <= depth[index])
                {
                    continue;
                }
                Vector2 uv = (a.UvOverZ * wa + b.UvOverZ * wb + c.UvOverZ * wc) / inverse;
                Rgba32 texel = texture[Math.Clamp((int)uv.X, 0, texture.Width - 1), Math.Clamp((int)uv.Y, 0, texture.Height - 1)];
                if (texel.A == 0 || opacity <= 0)
                {
                    continue;
                }
                int pixel = index * 4;
                if (vertexColors)
                {
                    Vector4 tint = a.ColorOverZ / a.InverseZ * wa + b.ColorOverZ / b.InverseZ * wb + c.ColorOverZ / c.InverseZ * wc;
                    pixels[pixel] = (byte)Math.Clamp(texel.R * color.R / 128f * tint.X, 0, 255);
                    pixels[pixel + 1] = (byte)Math.Clamp(texel.G * color.G / 128f * tint.Y, 0, 255);
                    pixels[pixel + 2] = (byte)Math.Clamp(texel.B * color.B / 128f * tint.Z, 0, 255);
                    pixels[pixel + 3] = (byte)Math.Clamp(texel.A * opacity * tint.W, 0, 255);
                    depth[index] = inverse;
                    continue;
                }
                pixels[pixel] = (byte)Math.Clamp(texel.R * color.R / 128, 0, 255);
                pixels[pixel + 1] = (byte)Math.Clamp(texel.G * color.G / 128, 0, 255);
                pixels[pixel + 2] = (byte)Math.Clamp(texel.B * color.B / 128, 0, 255);
                pixels[pixel + 3] = (byte)Math.Clamp((int)(texel.A * opacity), 0, 255);
                depth[index] = inverse;
            }
        }
    }
}
