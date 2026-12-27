using System.Numerics;
using System.Runtime.InteropServices;
using Memoria.FF8.Resources;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

/// <summary>Camera dimensions are in WMX/16 units. Caller supplies the researched camera configuration.</summary>
public readonly record struct WorldCamera(float Heading, float Distance, float Height, float TargetHeight, float FieldOfView, float FarDistance, int SkyIndex = 0, bool NativeFoot = false)
{
    public Vector3? TargetPosition { get; init; }
    public WorldCameraFrame? ScriptedFrame { get; init; }
    public int? NativeOffsetZ { get; init; }
    public int? NativeOffsetY { get; init; }
    public short? NativePitch { get; init; }
    public NativeWorldPathProjectionCertificate? ParticleProjection { get; init; }
    public NativeWorldPathProjectionCertificate? PreviousParticleProjection { get; init; }
    public float ParticleProjectionBlend { get; init; } = 1;
    public bool NativeProjection => NativeFoot || ScriptedFrame.HasValue;
    internal WorldOrbitProjection? Orbit { get; init; }

    public static WorldCamera ScriptedPath(NativeWorldPathCamera camera, float farDistance, int skyIndex = 0)
    {
        NativeWorldPathPosition nativeEye = camera.Eye ?? throw new InvalidDataException("Scripted render camera has no executed eye.");
        int dx = unchecked((short)(camera.Target.X - nativeEye.X));
        int dy = unchecked((short)(camera.Target.Y - nativeEye.Y));
        int dz = unchecked((short)(camera.Target.Z - nativeEye.Z));
        long squared = (long)dx * dx + (long)dy * dy + (long)dz * dz;
        long horizontal = (long)dx * dx + (long)dz * dz;
        if (squared is <= 0 or > int.MaxValue || horizontal > int.MaxValue)
        {
            throw new NotSupportedException("Native scripted camera distance exceeds the proved signed square-root contract.");
        }
        int distance = (int)Math.Sqrt(squared);
        if (distance > short.MaxValue)
        {
            throw new NotSupportedException("Native scripted camera distance exceeds its signed WORD.");
        }
        short pitch = unchecked((short)NativeWorldScriptedPathMath.NativeAngle(-dy, (int)Math.Sqrt(horizontal)));
        short yaw = unchecked((short)NativeWorldScriptedPathMath.NativeAngle(dx, dz));
        const float radiansPerUnit = 0.0015339808305725455f;
        Matrix4x4 rotation = Matrix4x4.CreateRotationX(pitch * radiansPerUnit) * Matrix4x4.CreateRotationY(yaw * radiansPerUnit);
        static Vector3 Canonical(Vector3 native) => new(native.X, -native.Y, -native.Z);
        Vector3 target = Canonical(new Vector3(camera.Target.X, camera.Target.Y, camera.Target.Z));
        Vector3 eye = target + Canonical(Vector3.Transform(new Vector3(0, 0, -distance), rotation));
        Vector3 forward = Canonical(Vector3.TransformNormal(Vector3.UnitZ, rotation));
        Vector3 up = -Canonical(Vector3.TransformNormal(Vector3.UnitY, rotation));
        return new WorldCamera(yaw * radiansPerUnit, distance / 16f, 1, 0, 2 * MathF.Atan(112f / 1024), farDistance, skyIndex)
        {
            TargetPosition = target,
            ScriptedFrame = new WorldCameraFrame(eye, forward, up),
            NativeOffsetZ = -distance
        };
    }

    public static WorldCamera Foot(int nativeHeading, float farDistance, int skyIndex = 0, int projectionDistance = 1024)
    {
        if (projectionDistance is < 640 or > 1024)
        {
            throw new ArgumentOutOfRangeException(nameof(projectionDistance));
        }
        return new WorldCamera(nativeHeading * MathF.Tau / 4096, 448, 341f / 16, 16, 2 * MathF.Atan(112f / projectionDistance), farDistance, skyIndex, true);
    }

    public WorldCameraFrame FootFrame(Vector3 playerPosition)
    {
        return FootFrame(playerPosition, NativePitch ?? -112);
    }

    internal WorldCameraFrame FootFrame(Vector3 playerPosition, float pitch)
    {
        Matrix4x4 rotation = Matrix4x4.CreateRotationX(pitch * MathF.Tau / 4096) * Matrix4x4.CreateRotationY(Heading);
        static Vector3 Canonical(Vector3 native) => new(native.X, -native.Y, -native.Z);
        Vector3 target = TargetPosition ?? playerPosition + Vector3.UnitY * 256;
        Vector3 eye = target + Canonical(Vector3.Transform(new Vector3(0, NativeOffsetY ?? -341, NativeOffsetZ ?? -7168), rotation));
        Vector3 forward = Canonical(Vector3.TransformNormal(Vector3.UnitZ, rotation));
        Vector3 up = -Canonical(Vector3.TransformNormal(Vector3.UnitY, rotation));
        return new WorldCameraFrame(eye, forward, up);
    }
}

public readonly record struct WorldCameraFrame(Vector3 Eye, Vector3 Forward, Vector3 Up);

/// <summary>Canonical raw native anchor and proved rail orientation; the renderer divides the anchor by16.</summary>
public readonly record struct NativeWorldStaticModelPose(Vector3 Anchor, NativeWorldPathAngles Angles)
{
    public Matrix4x4? Rotation { get; init; }
}

public readonly record struct NativeWorldStaticModelDraw(WorldStaticModel Model, NativeWorldStaticModelPose Pose)
{
    public WorldRenderObjectId? ObjectId { get; init; }
}

public readonly record struct NativeWorldAnimatedModelDraw(FieldModel Model, Vector3 Position, float Heading, int AnimationId, float AnimationFrame)
{
    public WorldRenderObjectId? ObjectId { get; init; }
    public WorldAnimationBlend? AnimationBlend { get; init; }
    public float NativePitch { get; init; }
    public float NativeRoll { get; init; }
}

/// <summary>Perspective renderer for WMX terrain and world models, with optional retained GPU geometry.</summary>
public sealed partial class WorldTerrainRenderer
{
    private readonly WorldAssets assets;
    private byte[] pixels = [];
    private float[] depth = [];
    private Matrix4x4 view;
    private float focal;
    private float far;
    private Rgba32 fog;
    private bool nativeTerrain;
    private uint? nativeMainLoopCounter;
    private NativeWorldTextureAnimationState? textureAnimation;
    private byte? worldDiscNumber;
    private ushort terrainReplacementMask;
    private readonly record struct Vertex(Vector3 Position, Vector2 Uv, Vector4? Color = null);
    private readonly record struct ScreenVertex(float X, float Y, float ReciprocalZ, Vector2 UvOverZ, Vector4? ColorOverZ = null, float? NativeOrderingReciprocal = null);
    private readonly record struct RasterTriangle(ScreenVertex A, ScreenVertex B, ScreenVertex C, PixelImage Texture, bool Transparent, TriangleBlend? Blend = null, bool? NativeParticlePass = null, WorldGroundTextureSampler? Sampler = null, Vector3 TerrainNormal = default);
    private readonly List<RasterTriangle> rasterTriangles = [];
    private Matrix4x4[] worldModelBones = [];
    private readonly Dictionary<FieldModel, float> avatarHeights = new(ReferenceEqualityComparer.Instance);
    private Vector3[] worldModelVertices = [];
    private readonly TransparentTerrainQueue transparentTerrain = new();
    private readonly record struct StripeTriangle(int TriangleIndex, int Top, int Bottom);
    private List<StripeTriangle>[]? rasterStripes;

    public SceneColorGrade ColorGrade { get; set; }
    public SceneDirectionalLighting SceneSun { get; set; }

    public WorldTerrainRenderer(WorldAssets assets, int width, int height)
    {
        if (width < 1 || height < 1 || width > 8192 || height > 8192)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }
        this.assets = assets;
        Width = width;
        Height = height;
    }

    private void EnsureSoftwareTarget()
    {
        if (pixels.Length != 0)
        {
            return;
        }
        byte[] nextPixels = new byte[checked(Width * Height * 4)];
        float[] nextDepth = new float[Width * Height];
        pixels = nextPixels;
        depth = nextDepth;
    }

    public int Width { get; }
    public int Height { get; }
    /// <summary>Submitted triangles; retained hardware terrain is clipped by the GPU after submission.</summary>
    public int DrawnTriangles { get; private set; }
    public ITriangleRenderer? TriangleRenderer { get; set; }
    internal bool FilterGroundTextures { get; init; }

    public byte[] Render(Vector3 position, float heading, int animationId, float animationFrame, WorldCamera camera, IReadOnlyDictionary<int, int>? replacements = null, WorldSky? skyOverride = null, bool avatarVisible = true, FieldModel? avatarModel = null, IReadOnlyList<NativeWorldStaticModelDraw>? staticModels = null, NativeWorldForestState? forest = null, IReadOnlyList<NativeWorldAnimatedModelDraw>? animatedModels = null)
    {
        terrainReplacementMask = 0;
        return RenderCore(position, heading, animationId, animationFrame, camera, replacements, skyOverride, avatarVisible, avatarModel, staticModels, forest, animatedModels, null, null);
    }

    public byte[] Render(WorldRenderFrame frame, IReadOnlyDictionary<int, int>? replacements = null)
    {
        ArgumentNullException.ThrowIfNull(frame);
        terrainReplacementMask = frame.TerrainReplacementMask;
        return RenderCore(frame.Position, frame.Heading, frame.AnimationId, frame.AnimationFrame, frame.Camera, replacements, frame.Sky, frame.AvatarVisible, frame.AvatarModel, frame.StaticModels, frame.Forest, frame.AnimatedModels, frame.AvatarAnimationBlend, frame.ForestParticles, frame);
    }

    private byte[] RenderCore(Vector3 position, float heading, int animationId, float animationFrame, WorldCamera camera, IReadOnlyDictionary<int, int>? replacements, WorldSky? skyOverride, bool avatarVisible, FieldModel? avatarModel, IReadOnlyList<NativeWorldStaticModelDraw>? staticModels, NativeWorldForestState? forest, IReadOnlyList<NativeWorldAnimatedModelDraw>? animatedModels, WorldAnimationBlend? avatarAnimationBlend, IReadOnlyList<WorldForestParticleFrame>? forestParticles, WorldRenderFrame? presentation = null)
    {
        if (camera.Distance <= 0 || camera.Height <= 0 || camera.FieldOfView <= 0 || camera.FieldOfView >= MathF.PI || camera.FarDistance <= camera.Distance)
        {
            throw new ArgumentOutOfRangeException(nameof(camera));
        }
        if (TriangleRenderer is null)
        {
            EnsureSoftwareTarget();
            Array.Fill(depth, float.NegativeInfinity);
        }
        else
        {
            TriangleRenderer.Begin(Width, Height, new Vector4(0, 0, 0, 1), 0);
        }
        nativeMainLoopCounter = presentation?.NativeMainLoopCounter;
        textureAnimation = presentation?.TextureAnimation;
        worldDiscNumber = presentation?.WorldDiscNumber;
        rasterTriangles.Clear();
        DrawnTriangles = 0;
        WorldSky sky = skyOverride ?? assets.Skies[camera.SkyIndex];
        DrawSky(sky, camera.NativeProjection ? WorldSkyProjection.Native(camera, position, sky) : null);
        DrawWorldClouds(camera, position, sky, presentation?.MapProcessMode ?? 0);
        fog = sky.Center;
        far = camera.FarDistance;
        nativeTerrain = camera.NativeProjection;
        Vector3 center = position / 16;
        Vector3 backward = new(MathF.Sin(camera.Heading), 0, MathF.Cos(camera.Heading));
        Vector3 eye = center - backward * camera.Distance + Vector3.UnitY * camera.Height;
        Vector3 target = center + Vector3.UnitY * camera.TargetHeight;
        if (camera.NativeProjection)
        {
            // Native column Ry(yaw)*Rx(pitch) becomes row Rx*Ry. Keep the optical axis;
            // looking at the orbit target would change the original pitch because offset Y is nonzero.
            WorldCameraFrame frame = camera.ScriptedFrame ?? camera.FootFrame(position);
            eye = frame.Eye / 16;
            view = Matrix4x4.CreateLookAt(eye, eye + frame.Forward, frame.Up);
        }
        else
        {
            view = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY);
        }
        focal = Height / (2 * MathF.Tan(camera.FieldOfView / 2));
        int segment = WorldAssets.SegmentAt(position.X, position.Z);
        int radius = Math.Min(4, (int)MathF.Ceiling(camera.FarDistance / 512));
        transparentTerrain.Clear();
        List<TerrainShadowReceiver>? shadowReceivers = presentation?.Shadows?.Any(shadow => shadow.ShapeId == 1) == true ? new((radius * 2 + 1) * (radius * 2 + 1)) : null;
        for (int row = -radius; row <= radius; row++)
        {
            for (int column = -radius; column <= radius; column++)
            {
                int rawColumn = segment % 32 + column;
                int rawRow = segment / 32 + row;
                int mapId = ((rawRow % 24 + 24) % 24) * 32 + (rawColumn % 32 + 32) % 32;
                Vector3 offset = new(MathF.Floor(rawColumn / 32f) * 16384, 0, MathF.Floor(rawRow / 24f) * 12288);
                WorldSegment terrain = assets.GetSegment(mapId, replacements);
                if (TriangleRenderer is IWorldTerrainRenderer hardware)
                {
                    TerrainGeometry geometry = DrawRetainedTerrain(hardware, terrain, offset, eye);
                    shadowReceivers?.Add(new TerrainShadowReceiver(terrain, offset, (Horizontal(geometry.Minimum + offset), Horizontal(geometry.Maximum + offset))));
                    continue;
                }
                shadowReceivers?.Add(new TerrainShadowReceiver(terrain, offset));
                foreach (WorldTriangle triangle in terrain.Triangles)
                {
                    if (triangle.Transparent)
                    {
                        transparentTerrain.Add(triangle, offset, eye);
                    }
                    else
                    {
                        DrawTerrain(triangle, offset, false);
                    }
                }
            }
        }
        DrawWorldShadows(presentation?.Shadows, shadowReceivers);
        if (avatarVisible)
        {
            if (presentation?.AvatarAppearance is { } mesh)
            {
                DrawGuestAvatar(avatarModel ?? assets.Squall, mesh, position, heading);
            }
            else
            {
                DrawAvatar(avatarModel ?? assets.Squall, position, heading, animationId, animationFrame, avatarAnimationBlend);
            }
        }
        if (animatedModels is not null)
        {
            foreach (NativeWorldAnimatedModelDraw draw in animatedModels)
            {
                DrawAvatar(draw.Model, draw.Position, draw.Heading, draw.AnimationId, draw.AnimationFrame, draw.AnimationBlend, draw.NativePitch, draw.NativeRoll);
            }
        }
        if (staticModels is not null)
        {
            foreach (NativeWorldStaticModelDraw draw in staticModels)
            {
                DrawStaticModel(draw.Model, draw.Pose, eye);
            }
        }
        transparentTerrain.Sort();
        for (int index = 0; index < transparentTerrain.Count; index++)
        {
            var entry = transparentTerrain[index];
            DrawTerrain(entry.Triangle, entry.Offset, true);
        }
        transparentTerrain.Clear();
        if (forest is not null)
        {
            DrawForest(forest, forestParticles, camera);
        }
        FieldFadeSample? fade = presentation is { EntryFadeStrength: > 0 } ? new(NativeFadeDrawMode.Subtract, new Vector3(presentation.EntryFadeStrength)) : null;
        if (TriangleRenderer is not null)
        {
            DrawWorldMapOverlay(presentation);
            SceneFadeComposite.Draw(TriangleRenderer, fade, Width, Height);
            TriangleRenderer.End();
            return [];
        }
        RasterizeStripes(Math.Clamp(Environment.ProcessorCount / 2, 1, Math.Min(8, Height)));
        DrawnTriangles += rasterTriangles.Count;
        DrawWorldMapOverlay(presentation);
        if (fade is not null)
        {
            SceneFadeComposite.Apply(pixels, fade);
        }
        return pixels;
    }

    private void RasterizeStripes(int workers)
    {
        List<StripeTriangle>[] stripes = rasterStripes ??= new List<StripeTriangle>[workers];
        Span<int> boundaries = stackalloc int[workers + 1];
        for (int worker = 0; worker < workers; worker++)
        {
            boundaries[worker] = worker * Height / workers;
            (stripes[worker] ??= []).Clear();
        }
        boundaries[workers] = Height;

        // Traverse the submission queue once. Appending in this order preserves
        // the original stable ordering of overlapping and equal-depth draws.
        ReadOnlySpan<RasterTriangle> triangles = CollectionsMarshal.AsSpan(rasterTriangles);
        for (int index = 0; index < triangles.Length; index++)
        {
            ref readonly RasterTriangle triangle = ref triangles[index];
            int top = Math.Max(0, (int)MathF.Floor(MathF.Min(triangle.A.Y, MathF.Min(triangle.B.Y, triangle.C.Y))));
            int bottom = Math.Min(Height - 1, (int)MathF.Ceiling(MathF.Max(triangle.A.Y, MathF.Max(triangle.B.Y, triangle.C.Y))));
            if (top > bottom)
            {
                continue;
            }
            int firstStripe = ((top + 1) * workers - 1) / Height;
            int lastStripe = ((bottom + 1) * workers - 1) / Height;
            for (int worker = firstStripe; worker <= lastStripe; worker++)
            {
                stripes[worker].Add(new StripeTriangle(index, Math.Max(top, boundaries[worker]), Math.Min(bottom, boundaries[worker + 1] - 1)));
            }
        }

        if (workers == 1)
        {
            RasterStripe(stripes[0]);
            return;
        }
        Parallel.For(0, workers, worker => RasterStripe(stripes[worker]));
    }

    private void RasterStripe(List<StripeTriangle> stripe)
    {
        ReadOnlySpan<RasterTriangle> triangles = CollectionsMarshal.AsSpan(rasterTriangles);
        foreach (StripeTriangle entry in stripe)
        {
            Raster(in triangles[entry.TriangleIndex], entry.Top, entry.Bottom);
        }
    }

    private void DrawSky(WorldSky sky, WorldSkyGradient? nativeGradient)
    {
        if (TriangleRenderer is not null)
        {
            DrawGpuSky(sky, nativeGradient);
            return;
        }
        for (int y = 0; y < Height; y++)
        {
            float fraction = y / (float)Math.Max(1, Height - 1);
            Rgba32 first = fraction < 0.5f ? sky.Top : sky.Center;
            Rgba32 second = fraction < 0.5f ? sky.Center : sky.Bottom;
            float blend = fraction < 0.5f ? fraction * 2 : fraction * 2 - 1;
            Rgba32 color = nativeGradient is WorldSkyGradient gradient ? gradient.Sample((y + 0.5) * WorldSkyProjection.LogicalHeight / Height) : new Rgba32((byte)MathF.Round(first.R + (second.R - first.R) * blend), (byte)MathF.Round(first.G + (second.G - first.G) * blend), (byte)MathF.Round(first.B + (second.B - first.B) * blend), 255);
            color = ColorGrade.Apply(color);
            for (int x = 0; x < Width; x++)
            {
                int index = (y * Width + x) * 4;
                pixels[index] = color.R;
                pixels[index + 1] = color.G;
                pixels[index + 2] = color.B;
                pixels[index + 3] = 255;
            }
        }
    }

    private void DrawTerrain(WorldTriangle triangle, Vector3 offset, bool transparent)
    {
        // Road polygons also carry the water bit, but use the full-height road atlas.
        Vector2 uvScale = triangle.Water && !triangle.Road ? new Vector2(1, 2) : Vector2.One;
        bool filterTexture = FilterGroundTextures && !transparent && !triangle.Water && !triangle.Road;
        Draw(new Vertex(TerrainPoint(triangle.A, offset), triangle.UvA * uvScale), new Vertex(TerrainPoint(triangle.B, offset), triangle.UvB * uvScale), new Vertex(TerrainPoint(triangle.C, offset), triangle.UvC * uvScale), assets.GetTexture(triangle, terrainReplacementMask, textureAnimation), transparent, filterTexture: filterTexture, terrainNormal: TerrainFaceNormal(triangle));
    }

    private Vector3 TerrainPoint(Vector3 raw, Vector3 offset)
    {
        Vector3 point = raw / 16 + offset;
        if (nativeTerrain)
        {
            float cameraDepth = -Vector3.Transform(point, view).Z * 16;
            point.Y = -WorldTerrainCurvature.PresentationHeight(-raw.Y, cameraDepth) / 16;
        }
        return point;
    }

    private static Vector3 TerrainFaceNormal(WorldTriangle triangle)
    {
        Vector3 normal = Vector3.Cross(triangle.B - triangle.A, triangle.C - triangle.A);
        return normal.Y < 0 ? -normal : normal;
    }

    private void DrawAvatar(FieldModel model, Vector3 position, float heading, int animationId, float frame, WorldAnimationBlend? animationBlend, float nativePitch = 0, float nativeRoll = 0)
    {
        if (worldModelBones.Length < model.Bones.Count)
        {
            worldModelBones = new Matrix4x4[model.Bones.Count];
        }
        Span<Vector3> vertices = ModelVertexWorkspace(model.Vertices.Count);
        WorldAnimationBlend blend = animationBlend ?? new((int)frame, (int)frame, 0);
        WorldModelPose.WritePose(model, animationId, blend.PreviousFrameIndex, blend.CurrentFrameIndex, blend.Blend, heading, nativePitch, nativeRoll, worldModelBones, vertices);
        Vector3 origin = position / 16;
        for (int index = 0; index < vertices.Length; index++)
        {
            vertices[index] = vertices[index] / 16 + origin;
        }
        DrawAvatarFaces(model, vertices);
    }

    private void DrawGuestAvatar(FieldModel model, CrossoverActorMesh mesh, Vector3 position, float heading)
    {
        if (!avatarHeights.TryGetValue(model, out float height))
        {
            height = CrossoverActorMesh.Measure(WorldModelPose.Pose(model, 0, 0, 0));
            avatarHeights.Add(model, height);
        }
        Matrix4x4 transform = mesh.Fit(height / 16) * WorldModelPose.BodyRotation(heading) * Matrix4x4.CreateTranslation(position / 16);
        foreach (CrossoverActorPart part in mesh.Parts)
        {
            Vertex Point(int index) => new(Vector3.Transform(part.Positions[index], transform), part.Uvs[index], part.Color(index));
            for (int i = 0; i < part.Indices.Length; i += 3)
            {
                Draw(Point(part.Indices[i]), Point(part.Indices[i + 1]), Point(part.Indices[i + 2]), part.Texture, part.Material.Blend != TriangleBlend.Replace, part.Material.Blend);
            }
        }
    }

    private void DrawAvatarFaces(FieldModel model, ReadOnlySpan<Vector3> vertices)
    {
        foreach (ModelFace face in model.Faces)
        {
            PixelImage texture = model.Textures[face.Texture];
            Vector2 size = ResourceTextureList.LogicalSize(model.Textures, face.Texture);
            Vertex a = new(vertices[face.Vertices[0]], face.TextureCoordinates[0] / size, face.VertexColors?[0]);
            Vertex b = new(vertices[face.Vertices[1]], face.TextureCoordinates[1] / size, face.VertexColors?[1]);
            Vertex c = new(vertices[face.Vertices[2]], face.TextureCoordinates[2] / size, face.VertexColors?[2]);
            bool transparent = model.VisualRig is not null && face.SemiTransparent;
            Draw(a, b, c, texture, transparent);
            if (face.Quad)
            {
                Vertex d = new(vertices[face.Vertices[3]], face.TextureCoordinates[3] / size, face.VertexColors?[3]);
                Draw(c, b, d, texture, transparent);
            }
        }
    }

    private void DrawStaticModel(WorldStaticModel model, NativeWorldStaticModelPose pose, Vector3 eye)
    {
        Matrix4x4 rotation = pose.Rotation ?? WorldStaticModelTransform.CreateRotation(model.ShapeId, pose.Angles);
        Vector3 origin = pose.Anchor / 16;
        Span<Vector3> vertices = ModelVertexWorkspace(model.NativeVertices.Count);
        for (int index = 0; index < vertices.Length; index++)
        {
            Vector3 vertex = Vector3.Transform(model.NativeVertices[index], rotation);
            vertices[index] = new Vector3(vertex.X, -vertex.Y, -vertex.Z) / 16 + origin;
        }
        IReadOnlyList<PixelImage> textures = assets.ReadAnimatedStaticTextures(model, worldDiscNumber, nativeMainLoopCounter);
        foreach (WorldStaticFace face in model.Faces)
        {
            Vector3 first = vertices[face.Vertices[0]];
            Vector3 second = vertices[face.Vertices[1]];
            Vector3 third = vertices[face.Vertices[2]];
            // Native static primitives require positive screen winding on the first three vertices, including quads.
            if (face.CullBackFace && Vector3.Dot(Vector3.Cross(second - first, third - first), first - eye) <= 0)
            {
                continue;
            }
            PixelImage texture = textures[face.Palette];
            Vector2 size = ResourceTextureList.LogicalSize(textures, face.Palette);
            Vertex a = new(first, face.TextureCoordinates[0] / size, face.VertexColors?[0]);
            Vertex b = new(second, face.TextureCoordinates[1] / size, face.VertexColors?[1]);
            Vertex c = new(third, face.TextureCoordinates[2] / size, face.VertexColors?[2]);
            TriangleBlend? blend = face.Transparent && !model.UsesVisualMaterials ? ((model.TexturePage >> 5) & 3) switch
            {
                0 => TriangleBlend.HalfAdd,
                1 => TriangleBlend.Add,
                2 => TriangleBlend.Subtract,
                3 => TriangleBlend.QuarterAdd,
                _ => throw new InvalidOperationException("Native texture-page blend leaves its two-bit field.")
            } : null;
            Draw(a, b, c, texture, face.Transparent, blend);
            if (face.Vertices.Length == 4)
            {
                Vertex d = new(vertices[face.Vertices[3]], face.TextureCoordinates[3] / size, face.VertexColors?[3]);
                Draw(c, b, d, texture, face.Transparent, blend);
            }
        }
    }

    private Span<Vector3> ModelVertexWorkspace(int count)
    {
        if (worldModelVertices.Length < count)
        {
            worldModelVertices = new Vector3[count];
        }
        return worldModelVertices.AsSpan(0, count);
    }

    private void Draw(Vertex a, Vertex b, Vertex c, PixelImage texture, bool transparent, TriangleBlend? blend = null, bool filterTexture = false, Vector3 terrainNormal = default)
    {
        static CameraSpaceVertex CameraVertex(Vertex vertex) => new(vertex.Position, vertex.Uv, vertex.Color);
        ReadOnlySpan<CameraSpaceVertex> input = [CameraVertex(Transform(a)), CameraVertex(Transform(b)), CameraVertex(Transform(c))];
        Span<CameraSpaceVertex> clipped = stackalloc CameraSpaceVertex[4];
        int clippedCount = CameraSpaceTriangleSubmission.ClipNear(input, clipped);
        WorldGroundTextureSampler? sampler = null;
        for (int i = 1; i + 1 < clippedCount; i++)
        {
            ScreenVertex first = Project(clipped[0]);
            ScreenVertex second = Project(clipped[i]);
            ScreenVertex third = Project(clipped[i + 1]);
            if (MathF.Max(first.X, MathF.Max(second.X, third.X)) < 0 || MathF.Min(first.X, MathF.Min(second.X, third.X)) > Width || MathF.Max(first.Y, MathF.Max(second.Y, third.Y)) < 0 || MathF.Min(first.Y, MathF.Min(second.Y, third.Y)) > Height)
            {
                continue;
            }
            if (TriangleRenderer is not null)
            {
                DrawGpuTriangle(first, second, third, texture, transparent, blend, terrainNormal: terrainNormal);
                DrawnTriangles++;
            }
            else
            {
                if (filterTexture)
                {
                    sampler ??= WorldGroundTextureSampler.For(texture);
                }
                rasterTriangles.Add(new RasterTriangle(first, second, third, texture, transparent, blend, Sampler: sampler, TerrainNormal: terrainNormal));
            }
        }
    }

    private Vertex Transform(Vertex vertex)
    {
        Vector3 camera = Vector3.Transform(vertex.Position, view);
        return vertex with { Position = new Vector3(camera.X, camera.Y, -camera.Z) };
    }

    private ScreenVertex Project(CameraSpaceVertex vertex)
    {
        CameraSpaceScreenVertex projected = CameraSpaceTriangleSubmission.Project(vertex, Width, Height, focal);
        return new ScreenVertex(projected.Position.X, projected.Position.Y, projected.ReciprocalZ, projected.UvOverZ, projected.ColorOverZ);
    }

    private void Raster(in RasterTriangle triangle, int top, int bottom)
    {
        var (a, b, c, texture, transparent, blend, nativeParticlePass, sampler, terrainNormal) = triangle;
        SceneColorGrade grade = GradeTerrain(terrainNormal);
        float area = Edge(a.X, a.Y, b.X, b.Y, c.X, c.Y);
        if (MathF.Abs(area) < 0.001f)
        {
            return;
        }
        int left = Math.Max(0, (int)MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X))));
        int right = Math.Min(Width - 1, (int)MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X))));
        if (left > right)
        {
            return;
        }
        float waStep = (c.Y - b.Y) / area;
        float wbStep = (a.Y - c.Y) / area;
        float wcStep = -waStep - wbStep;
        float reciprocalStep = waStep * a.ReciprocalZ + wbStep * b.ReciprocalZ + wcStep * c.ReciprocalZ;
        float uStep = waStep * a.UvOverZ.X + wbStep * b.UvOverZ.X + wcStep * c.UvOverZ.X;
        float vStep = waStep * a.UvOverZ.Y + wbStep * b.UvOverZ.Y + wcStep * c.UvOverZ.Y;
        Vector3 textureStepX = default;
        Vector3 textureStepY = default;
        if (sampler is not null)
        {
            Vector3 aTexture = new(a.UvOverZ, a.ReciprocalZ);
            Vector3 bTexture = new(b.UvOverZ, b.ReciprocalZ);
            Vector3 cTexture = new(c.UvOverZ, c.ReciprocalZ);
            float waStepY = (b.X - c.X) / area;
            float wbStepY = (c.X - a.X) / area;
            textureStepX = new(uStep, vStep, reciprocalStep);
            textureStepY = waStepY * (aTexture - cTexture) + wbStepY * (bTexture - cTexture);
        }
        bool IncludesEdge(ScreenVertex start, ScreenVertex end)
        {
            float dx = (end.X - start.X) * (area < 0 ? 1 : -1);
            float dy = (end.Y - start.Y) * (area < 0 ? 1 : -1);
            return dy < 0 || dy == 0 && dx > 0;
        }
        bool includeA = IncludesEdge(b, c);
        bool includeB = IncludesEdge(c, a);
        bool includeC = IncludesEdge(a, b);
        for (int y = top; y <= bottom; y++)
        {
            float wa = Edge(b.X, b.Y, c.X, c.Y, left + 0.5f, y + 0.5f) / area;
            float wb = Edge(c.X, c.Y, a.X, a.Y, left + 0.5f, y + 0.5f) / area;
            float wc = 1 - wa - wb;
            float reciprocal = wa * a.ReciprocalZ + wb * b.ReciprocalZ + wc * c.ReciprocalZ;
            float uNumerator = wa * a.UvOverZ.X + wb * b.UvOverZ.X + wc * c.UvOverZ.X;
            float vNumerator = wa * a.UvOverZ.Y + wb * b.UvOverZ.Y + wc * c.UvOverZ.Y;
            for (int x = left; x <= right; x++, wa += waStep, wb += wbStep, wc += wcStep, reciprocal += reciprocalStep, uNumerator += uStep, vNumerator += vStep)
            {
                if (wa < 0 || wb < 0 || wc < 0 || blend is not null && (wa == 0 && !includeA || wb == 0 && !includeB || wc == 0 && !includeC))
                {
                    continue;
                }
                int index = y * Width + x;
                float comparisonDepth = a.NativeOrderingReciprocal ?? reciprocal;
                if ((nativeParticlePass is not null || blend == TriangleBlend.Subtract ? comparisonDepth < depth[index] : comparisonDepth <= depth[index]) || comparisonDepth < 1 / far)
                {
                    continue;
                }
                float distance = 1 / reciprocal;
                Vector2 uv = new(uNumerator * distance, vNumerator * distance);
                int u = Math.Clamp((int)(uv.X * texture.Width), 0, texture.Width - 1);
                int v = Math.Clamp((int)(uv.Y * texture.Height), 0, texture.Height - 1);
                Rgba32 color = texture.Pixels[v * texture.Width + u];
                if (sampler is not null && color.A != 0)
                {
                    color = sampler.Sample(uv, distance, textureStepX, textureStepY, color);
                }
                if (a.ColorOverZ is { } first && b.ColorOverZ is { } second && c.ColorOverZ is { } third)
                {
                    Vector4 tint = first / a.ReciprocalZ * wa + second / b.ReciprocalZ * wb + third / c.ReciprocalZ * wc;
                    color = new Rgba32((byte)Math.Clamp(color.R * tint.X, 0, 255), (byte)Math.Clamp(color.G * tint.Y, 0, 255), (byte)Math.Clamp(color.B * tint.Z, 0, 255), (byte)Math.Clamp(color.A * tint.W, 0, 255));
                }
                if (color.A == 0 || nativeParticlePass is bool stpPass && stpPass != (color.A == 128))
                {
                    continue;
                }
                float haze = blend is not null ? 0 : Math.Clamp((distance - far * 0.6f) / (far * 0.4f), 0, 1);
                if (blend is null && grade.Enabled)
                {
                    Vector3 input = new(color.R, color.G, color.B);
                    Vector3 hazeColor = Vector3.Lerp(input, new(fog.R, fog.G, fog.B), haze) / 255;
                    Vector3 graded = grade.Apply(hazeColor) * 255;
                    color = new((byte)MathF.Round(graded.X), (byte)MathF.Round(graded.Y), (byte)MathF.Round(graded.Z), color.A);
                    haze = 0;
                }
                float alpha = transparent ? color.A / 255f * 0.5f : 1;
                int pixel = index * 4;
                if (nativeParticlePass != false && blend is { } nativeBlend)
                {
                    byte NativeChannel(byte background, byte foreground)
                    {
                        float value = nativeBlend switch
                        {
                            TriangleBlend.HalfAdd => (background + foreground) / 2f,
                            TriangleBlend.Add => background + foreground,
                            TriangleBlend.Subtract => background - foreground,
                            TriangleBlend.QuarterAdd => background + foreground / 4f,
                            _ => throw new NotSupportedException($"Unsupported native world primitive blend {nativeBlend}.")
                        };
                        return (byte)Math.Clamp(MathF.Round(value), 0, 255);
                    }
                    pixels[pixel] = NativeChannel(pixels[pixel], color.R);
                    pixels[pixel + 1] = NativeChannel(pixels[pixel + 1], color.G);
                    pixels[pixel + 2] = NativeChannel(pixels[pixel + 2], color.B);
                }
                else if (!transparent && haze == 0)
                {
                    pixels[pixel] = color.R;
                    pixels[pixel + 1] = color.G;
                    pixels[pixel + 2] = color.B;
                }
                else
                {
                    pixels[pixel] = Blend(pixels[pixel], color.R + (fog.R - color.R) * haze, alpha);
                    pixels[pixel + 1] = Blend(pixels[pixel + 1], color.G + (fog.G - color.G) * haze, alpha);
                    pixels[pixel + 2] = Blend(pixels[pixel + 2], color.B + (fog.B - color.B) * haze, alpha);
                }
                if (!transparent)
                {
                    depth[index] = comparisonDepth;
                }
            }
        }
    }

    private static byte Blend(byte background, float foreground, float alpha)
    {
        return (byte)Math.Clamp(MathF.Round(background + (foreground - background) * alpha), 0, 255);
    }

    private static float Edge(float ax, float ay, float bx, float by, float x, float y)
    {
        return (x - ax) * (by - ay) - (y - ay) * (bx - ax);
    }
}
