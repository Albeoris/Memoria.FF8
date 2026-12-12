using System.Numerics;
using System.Reflection;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;
using Color = Microsoft.Xna.Framework.Color;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class GpuWorldRenderingTests
{
    private static readonly Vector3 Position = new(24576, 658, -29406);
    private static readonly Dictionary<int, int> Replacements = new() { [274] = 827, [275] = 828 };

    [Fact]
    public void FirstSoftwareRenderAfterHardwarePreservesBothRenderTargets()
    {
        using WorldAssets assets = new(TestResources.GameDirectory);
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        WorldTerrainRenderer renderer = new(assets, 160, 112) { TriangleRenderer = gpu };
        WorldRenderFrame frame = new(Position, MathF.PI, 0, 0, WorldCamera.Foot(2048, 2048), assets.Skies[0]) { MapDisplayMode = 2 };
        Assert.Empty(renderer.Render(frame, Replacements));
        Color[] hardware = GpuTestDevice.Read(gpu.Target);
        Assert.Empty((byte[])typeof(WorldTerrainRenderer).GetField("pixels", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(renderer)!);
        renderer.TriangleRenderer = null;
        byte[] software = renderer.Render(frame, Replacements).ToArray();
        WorldTerrainRenderer reference = new(assets, 160, 112);
        Assert.Equal(reference.Render(frame, Replacements), software);
        renderer.TriangleRenderer = gpu;
        Assert.Empty(renderer.Render(frame, Replacements));
        Assert.Equal(hardware, GpuTestDevice.Read(gpu.Target));
        renderer.TriangleRenderer = null;
        Assert.Equal(software, renderer.Render(frame, Replacements));
    }

    [Theory]
    [InlineData(160, 112, 192)]
    [InlineData(320, 180, 8)]
    [InlineData(320, 180, 255)]
    public void WorldEntryFadeSubtractsFromTerrainAndRadarAcrossTheViewport(int width, int height, byte strength)
    {
        using WorldAssets assets = new(TestResources.GameDirectory);
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        WorldTerrainRenderer renderer = new(assets, width, height);
        WorldRenderFrame frame = new(Position, MathF.PI, 0, 0, WorldCamera.Foot(2048, 2048), assets.Skies[0]) { MapDisplayMode = 2 };
        WorldRenderFrame faded = frame with { EntryFadeStrength = strength };
        byte[] expected = renderer.Render(frame, Replacements).ToArray();
        SceneFadeComposite.Apply(expected, new NativeFadeDraw(NativeFadeDrawMode.Subtract, strength, strength, strength));
        Assert.Equal(expected, renderer.Render(faded, Replacements));

        renderer.TriangleRenderer = gpu;
        renderer.Render(frame, Replacements);
        Color[] original = GpuTestDevice.Read(gpu.Target);
        renderer.Render(faded, Replacements);
        Color[] actual = GpuTestDevice.Read(gpu.Target);
        for (int index = 0; index < actual.Length; index++)
        {
            Color before = original[index];
            Color after = actual[index];
            Assert.Equal(Math.Max(0, before.R - strength), after.R);
            Assert.Equal(Math.Max(0, before.G - strength), after.G);
            Assert.Equal(Math.Max(0, before.B - strength), after.B);
        }
    }

    [Fact]
    public void NativeSkyGpuTextureRetainsCpuRowColorsWithoutWritingSoftwarePixels()
    {
        RecordingRenderer sink = new();
        WorldTerrainRenderer renderer = new(null!, 96, 64) { TriangleRenderer = sink };
        byte[] software = SoftwarePixels(renderer);
        Array.Fill(software, (byte)73);
        WorldSky sky = new(Vector3.Zero, new Rgba32(7, 48, 101), new Rgba32(43, 92, 151), new Rgba32(115, 178, 224));
        WorldSkyGradient gradient = new(960, sky.Top, sky.Center, sky.Bottom);
        typeof(WorldTerrainRenderer).GetMethod("DrawSky", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(renderer, [sky, gradient]);
        Assert.Equal(2, sink.Materials.Count);
        TriangleMaterial material = sink.Materials[0];
        Assert.Equal(TriangleDepthComparison.Always, material.DepthComparison);
        Assert.False(material.DepthWrite);
        Assert.False(material.DynamicTexture);
        PixelImage texture = Assert.IsType<PixelImage>(material.Texture);
        Assert.Equal(1, texture.Width);
        Assert.Equal(renderer.Height, texture.Height);
        for (int y = 0; y < renderer.Height; y++)
        {
            Assert.Equal(gradient.Sample((y + 0.5) * WorldSkyProjection.LogicalHeight / renderer.Height), texture.Pixels[y]);
        }
        Assert.All(software, value => Assert.Equal((byte)73, value));

        TextureRegionUpdates updates = Assert.IsType<TextureRegionUpdates>(TextureRegionUpdates.Find(texture));
        long revision = updates.Revision;
        MethodInfo drawSky = typeof(WorldTerrainRenderer).GetMethod("DrawSky", BindingFlags.Instance | BindingFlags.NonPublic)!;
        drawSky.Invoke(renderer, [sky with { Position = Vector3.One, Radius = 48 }, gradient]);
        Assert.Same(texture, sink.Materials[^1].Texture);
        Assert.Equal(revision, updates.Revision);

        WorldSkyGradient moved = gradient with { HorizonEighthY = 820 };
        drawSky.Invoke(renderer, [sky, moved]);
        Assert.Same(texture, sink.Materials[^1].Texture);
        Assert.Equal(revision + 1, updates.Revision);
        Assert.Equal(new TexturePixelRegion(0, 0, 1, renderer.Height), Assert.Single(updates.Regions.ToArray()));
        for (int y = 0; y < renderer.Height; y++)
        {
            Assert.Equal(moved.Sample((y + 0.5) * WorldSkyProjection.LogicalHeight / renderer.Height), texture.Pixels[y]);
        }
    }

    [Fact]
    public void InstalledWorldSubmitsPerspectiveGeometryAndBypassesTheSoftwareFrame()
    {
        using WorldAssets assets = new(TestResources.GameDirectory);
        RecordingRenderer sink = new();
        WorldTerrainRenderer renderer = new(assets, 160, 112) { TriangleRenderer = sink };
        byte[] software = SoftwarePixels(renderer);
        Array.Fill(software, (byte)73);
        float[] softwareDepth = (float[])typeof(WorldTerrainRenderer).GetField("depth", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(renderer)!;
        Array.Fill(softwareDepth, 73);
        WorldCamera camera = WorldCamera.Foot(2048, 2048);
        Assert.Empty(renderer.Render(Position, MathF.PI, 0, 0, camera, Replacements));
        Assert.Equal(1, sink.Begins);
        Assert.Equal(1, sink.Ends);
        Assert.Equal(0, sink.ClearDepth);
        Assert.True(renderer.DrawnTriangles > 100);
        Assert.Equal(renderer.DrawnTriangles + 2, sink.Materials.Count);
        Assert.All(software, value => Assert.Equal((byte)73, value));
        Assert.All(softwareDepth, value => Assert.Equal(73, value));
        Assert.All(sink.Materials.Skip(2), material =>
        {
            if (material.DepthComparison == TriangleDepthComparison.Always)
            {
                Assert.Equal(TriangleBlend.Add, material.Blend);
                Assert.False(material.DepthWrite);
                Assert.Equal(0, material.FogEnd);
                return;
            }
            Assert.Equal(TriangleDepthComparison.Greater, material.DepthComparison);
            Assert.Equal(TriangleDepthMapping.Positive, material.DepthMapping);
            Assert.Equal(1, material.DepthScale);
            Assert.Equal(TriangleSampler.PointClamp, material.Sampler);
            Assert.Equal(1 / camera.FarDistance, material.MinimumReciprocalW);
            Assert.Equal(camera.FarDistance * 0.6f, material.FogStart);
            Assert.Equal(camera.FarDistance, material.FogEnd);
            Assert.Equal(material.Blend == TriangleBlend.Replace, material.DepthWrite);
        });
        Assert.All(sink.Vertices.Skip(6), vertex =>
        {
            Assert.True(vertex.ReciprocalW > 0);
            Assert.Equal(vertex.Depth == 0 ? 1 : vertex.Depth, vertex.ReciprocalW);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NativeStaticModelCullsBackFacesFromEitherSide(bool reverseCamera)
    {
        using WorldAssets assets = new(TestResources.GameDirectory);
        WorldStaticModel original = assets.ReadScriptedStaticModel(91);
        WorldStaticFace nativeFace = original.Faces[0];
        PixelImage quadTexture = new(1, 1, [new Rgba32(255, 0, 0, 255)]);
        PixelImage triangleTexture = new(1, 1, [new Rgba32(0, 0, 255, 255)]);
        WorldStaticModel model = original with
        {
            NativeVertices = [Vector3.Zero, new(0, 400, 0), new(400, 0, 0), new(400, 400, 0)],
            Faces =
            [
                nativeFace with { Vertices = [0, 1, 2, 3], TextureCoordinates = new Vector2[4], Palette = 0, Transparent = false },
                nativeFace with { Vertices = [0, 2, 1], TextureCoordinates = new Vector2[3], Palette = 1, Transparent = false }
            ],
            Textures = [quadTexture, triangleTexture]
        };
        RecordingRenderer sink = new();
        WorldTerrainRenderer renderer = new(assets, 160, 112) { TriangleRenderer = sink };
        WorldCamera camera = new(reverseCamera ? MathF.PI : 0, 120, 20, 0, MathF.PI / 3, 900);
        NativeWorldStaticModelDraw draw = new(model, new(Position, new(0, 0, 0)));

        renderer.Render(Position + new Vector3(200, -200, 0), 0, 0, 0, camera, Replacements, avatarVisible: false, staticModels: [draw]);

        Assert.Equal(reverseCamera ? 0 : 2, sink.Materials.Count(material => ReferenceEquals(material.Texture, quadTexture)));
        Assert.Equal(reverseCamera ? 1 : 0, sink.Materials.Count(material => ReferenceEquals(material.Texture, triangleTexture)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InstalledWorldGpuSamplesMatchSoftwareTerrainAndSky(bool nativeCamera)
    {
        using WorldAssets assets = new(TestResources.GameDirectory);
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        const int width = 160;
        const int height = 112;
        WorldTerrainRenderer renderer = new(assets, width, height);
        WorldCamera camera = nativeCamera ? WorldCamera.Foot(2048, 2048) : new WorldCamera(0, 120, 160, 10, MathF.PI / 3, 900);
        byte[] expected = renderer.Render(Position, MathF.PI, 0, 0, camera, Replacements).ToArray();
        renderer.TriangleRenderer = gpu;
        Assert.Empty(renderer.Render(Position, MathF.PI, 0, 0, camera, Replacements));
        Assert.True(renderer.DrawnTriangles > 100);
        Color[] actual = GpuTestDevice.Read(gpu.Target);
        Assert.All(actual, pixel => Assert.Equal(255, pixel.A));
        int samples = 0;
        int matching = 0;
        for (int y = 2; y < height - 2; y += 3)
        {
            for (int x = 2; x < width - 2; x += 3)
            {
                int pixel = y * width + x;
                int offset = pixel * 4;
                int difference = Math.Max(Math.Abs(expected[offset] - actual[pixel].R), Math.Max(Math.Abs(expected[offset + 1] - actual[pixel].G), Math.Abs(expected[offset + 2] - actual[pixel].B)));
                samples++;
                if (difference <= 6)
                {
                    matching++;
                }
            }
        }
        Assert.True(matching >= samples * 0.95, $"Only {matching}/{samples} world RGB samples match within six channel levels (native camera: {nativeCamera}).");
        Assert.True(actual.Distinct().Count() > 32, "The GPU frame must contain textured terrain and models.");
    }

    [Fact]
    public void InstalledWorldGeometryPreparationKeepsWarmAllocationsBelowOneMegabyte()
    {
        using WorldAssets assets = new(TestResources.GameDirectory);
        WorldTerrainRenderer renderer = new(assets, 960, 672) { TriangleRenderer = new DiscardingRenderer() };
        WorldCamera camera = WorldCamera.Foot(512, 2048);
        renderer.Render(Position, MathF.PI, 0, 0, camera, Replacements);
        for (int index = 0; index < 3; index++)
        {
            long started = GC.GetAllocatedBytesForCurrentThread();
            renderer.Render(Position, MathF.PI, 0, 0, camera, Replacements);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - started;
            Assert.True(renderer.DrawnTriangles > 100);
            Assert.True(allocated <= 1_000_000, $"Warm world geometry preparation allocated {allocated} bytes.");
        }
    }

    private delegate void DrawAnimatedModel(WorldTerrainRenderer renderer, FieldModel model, Vector3 position, float heading, int animation, float frame, WorldAnimationBlend? blend, float pitch, float roll);
    private delegate void DrawAnimatedFaces(WorldTerrainRenderer renderer, FieldModel model, ReadOnlySpan<Vector3> worldVertices);

    [Fact]
    public void InstalledRagnarokWorldPoseWorkspacePreservesOrderedPacketsAndDetachedPoses()
    {
        using WorldAssets assets = new(TestResources.GameDirectory);
        FieldModel ship = assets.GetRagnarokModel();
        RecordingRenderer capture = new();
        WorldTerrainRenderer renderer = new(assets, 320, 240) { TriangleRenderer = capture };
        const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(WorldTerrainRenderer).GetField("view", privateInstance)!.SetValue(renderer, Matrix4x4.CreateTranslation(0, 0, -600));
        typeof(WorldTerrainRenderer).GetField("focal", privateInstance)!.SetValue(renderer, 100f);
        DrawAnimatedModel draw = typeof(WorldTerrainRenderer).GetMethod("DrawAvatar", privateInstance)!.CreateDelegate<DrawAnimatedModel>();
        DrawAnimatedFaces drawReference = typeof(WorldTerrainRenderer).GetMethod("DrawAvatarFaces", privateInstance)!.CreateDelegate<DrawAnimatedFaces>();
        Vector3 position = new(40, 60, 120);
        int last = Math.Min(1, ship.Animations[0].Frames.Count - 1);
        WorldAnimationBlend blend = new(0, last, 0.6f);
        Vector3[] captured = WorldModelPose.Pose(ship, 0, 0, 0.25f);
        Vector3[] copy = captured.ToArray();
        TriangleVertex[]? firstPose = null;
        foreach ((float heading, float pitch, float roll, WorldAnimationBlend? animation) in new (float, float, float, WorldAnimationBlend?)[] { (0.25f, 0, 0, null), (0.55f, -0.07f, 0.15f, blend), (0.25f, 0, 0, null) })
        {
            ResetCapture();
            Reference(heading, pitch, roll, animation);
            TriangleVertex[] expectedVertices = capture.Vertices.ToArray();
            TriangleMaterial[] expectedMaterials = capture.Materials.ToArray();
            Assert.NotEmpty(expectedMaterials);
            ResetCapture();
            draw(renderer, ship, position, heading, 0, 0, animation, pitch, roll);
            Assert.Equal(expectedVertices, capture.Vertices);
            Assert.Equal(expectedMaterials, capture.Materials);
            if (firstPose is null)
            {
                firstPose = expectedVertices;
            }
            else if (animation.HasValue)
            {
                Assert.False(firstPose.SequenceEqual(expectedVertices));
            }
            else
            {
                Assert.Equal(firstPose, expectedVertices);
            }
        }
        Assert.Equal(copy, captured);
        Assert.NotSame(captured, WorldModelPose.Pose(ship, 0, 0, 0.25f));
        renderer.TriangleRenderer = new DiscardingRenderer();
        const int draws = 128;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < draws; index++)
        {
            Reference(0.55f, -0.07f, 0.15f, blend);
        }
        long referenceBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        before = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < draws; index++)
        {
            draw(renderer, ship, position, 0.55f, 0, 0, blend, -0.07f, 0.15f);
        }
        long currentBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(referenceBytes - currentBytes >= draws * (64 * ship.Bones.Count + 24 * ship.Vertices.Count), $"Detached ship draw allocated {referenceBytes} bytes and reused draw allocated {currentBytes} bytes.");
        TestContext.Current.TestOutputHelper?.WriteLine($"Installed Ragnarok {ship.Bones.Count} bones, {ship.Vertices.Count} vertices and {ship.Faces.Count} faces: {referenceBytes / draws} -> {currentBytes / draws} managed bytes per animated ship draw.");

        void Reference(float heading, float pitch, float roll, WorldAnimationBlend? animation)
        {
            Vector3[] pose = animation is { } sample ? WorldModelPose.PoseInterpolated(ship, 0, sample.PreviousFrameIndex, sample.CurrentFrameIndex, sample.Blend, heading, pitch, roll) : WorldModelPose.Pose(ship, 0, 0, heading, pitch, roll);
            drawReference(renderer, ship, pose.Select(vertex => vertex / 16 + position / 16).ToArray());
        }

        void ResetCapture()
        {
            capture.Materials.Clear();
            capture.Vertices.Clear();
        }
    }

    [Fact]
    public void InstalledTransparentTerrainSortPreservesTieOrderAcrossCameraAndWrapChangesWithoutAllocating()
    {
        using WorldAssets assets = new(TestResources.GameDirectory);
        List<(WorldTriangle Triangle, Vector3 Offset)> source = [];
        const int center = 506;
        for (int row = -4; row <= 4; row++)
        {
            for (int column = -4; column <= 4; column++)
            {
                int rawColumn = center % 32 + column;
                int rawRow = center / 32 + row;
                int mapId = ((rawRow % 24 + 24) % 24) * 32 + (rawColumn % 32 + 32) % 32;
                Vector3 offset = new(MathF.Floor(rawColumn / 32f) * 16384, 0, MathF.Floor(rawRow / 24f) * 12288);
                foreach (WorldTriangle triangle in assets.GetSegment(mapId).Triangles)
                {
                    if (triangle.Transparent)
                    {
                        source.Add((triangle, offset));
                    }
                }
            }
        }
        Assert.NotEmpty(source);
        var first = source[0];
        source.Add((first.Triangle with { NativePolygonIndex = -1 }, first.Offset));
        source.Add((first.Triangle with { NativePolygonIndex = -2 }, first.Offset));
        source.Add((first.Triangle, first.Offset + new Vector3(-16384, 0, -12288)));
        WorldTerrainRenderer.TransparentTerrainQueue queue = new();
        Vector3[] eyes = [new(5130, 40, 2230), new(5512, 60, 3130), new(-20, 100, -18)];
        foreach (Vector3 eye in eyes)
        {
            var expected = Reference(eye);
            Sort(eye);
            Assert.Equal(expected, Enumerable.Range(0, queue.Count).Select(index => queue[index]));
        }
        const int draws = 32;
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int draw = 0; draw < draws; draw++)
        {
            GC.KeepAlive(Reference(eyes[draw % eyes.Length]));
        }
        long referenceBytes = GC.GetAllocatedBytesForCurrentThread() - start;
        start = GC.GetAllocatedBytesForCurrentThread();
        for (int draw = 0; draw < draws; draw++)
        {
            Sort(eyes[draw % eyes.Length]);
        }
        long queuedBytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.Equal(0L, queuedBytes);
        TestContext.Current.TestOutputHelper?.WriteLine($"{source.Count} original transparent terrain rows with an equal-depth tie: {referenceBytes / draws} -> {queuedBytes / draws} managed bytes per sort.");

        (WorldTriangle Triangle, Vector3 Offset)[] Reference(Vector3 eye)
        {
            return source.OrderByDescending(item => Vector3.DistanceSquared((item.Triangle.A + item.Triangle.B + item.Triangle.C) / 48 + item.Offset, eye)).ToArray();
        }

        void Sort(Vector3 eye)
        {
            queue.Clear();
            foreach ((WorldTriangle triangle, Vector3 offset) in source)
            {
                queue.Add(triangle, offset, eye);
            }
            queue.Sort();
        }
    }

    private sealed class DiscardingRenderer : ITriangleRenderer
    {
        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
        }

        public void End()
        {
        }
    }

    private static byte[] SoftwarePixels(WorldTerrainRenderer renderer)
    {
        typeof(WorldTerrainRenderer).GetMethod("EnsureSoftwareTarget", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(renderer, null);
        return (byte[])typeof(WorldTerrainRenderer).GetField("pixels", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(renderer)!;
    }

    private sealed class RecordingRenderer : ITriangleRenderer
    {
        public int Begins { get; private set; }
        public int Ends { get; private set; }
        public float ClearDepth { get; private set; }
        public List<TriangleMaterial> Materials { get; } = [];
        public List<TriangleVertex> Vertices { get; } = [];

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
            Begins++;
            ClearDepth = clearDepth;
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            Materials.Add(material);
            Vertices.AddRange([a, b, c]);
        }

        public void End()
        {
            Ends++;
        }
    }
}
