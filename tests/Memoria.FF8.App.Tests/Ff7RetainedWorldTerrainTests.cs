using System.Diagnostics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Rendering;
using Color = Microsoft.Xna.Framework.Color;
using Matrix4x4 = System.Numerics.Matrix4x4;
using Vector3 = System.Numerics.Vector3;
using Vector4 = System.Numerics.Vector4;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff7RetainedWorldTerrainTests(ITestOutputHelper output)
{
    [Fact]
    public void UnderwaterVertexLayoutUsesTheFarthestCornerWhenTheCameraMoves()
    {
        using GpuTestDevice device = new();
        using GpuTriangleRenderer renderer = new(device.Device);
        Vector3 a = new(-1000, -1000, 15000);
        Vector3 b = new(1000, -1000, 15400);
        Vector3 c = new(0, 1000, 17536);
        WorldTerrainMesh mesh = new([new(a, default, Vector3.UnitY), new(b, default, Vector3.UnitY), new(c, default, Vector3.UnitY)])
        {
            Ff7Triangles = new Ff7WorldTriangleMetadata[] { new(b, c, 0), new(c, a, 1), new(a, b, 2) }
        };
        PixelImage white = new(1, 1, [new Rgba32(255, 255, 255, 255)]);
        TriangleMaterial material = new(white, TriangleBlend.Replace, TriangleDepthComparison.GreaterEqual) { DepthMapping = TriangleDepthMapping.Positive, DepthScale = 1 };
        foreach (int offset in new[] { 0, 2048 })
        {
            WorldTerrainView view = new(Matrix4x4.CreateTranslation(0, 0, offset), Vector3.Zero, 400, false) { Ff7 = new(32, int.MaxValue, null, Underwater: true) };
            renderer.Begin(64, 64, Vector4.UnitW, 0);
            renderer.DrawTerrain(mesh, view, material);
            renderer.End();
            Assert.Equal(offset == 0 ? 1 : 0, renderer.FrameTerrainUploads);
            Color center = GpuTestDevice.Read(renderer.Target)[32 * 64 + 32];
            Vector4 expected = Ff7WorldUnderwaterTerrain.Color(Vector3.UnitY, new(a.Z + offset, b.Z + offset, c.Z + offset), 0);
            Assert.InRange(Math.Abs(center.R - expected.X * 255), 0, 1);
            Assert.InRange(Math.Abs(center.G - expected.Y * 255), 0, 1);
            Assert.InRange(Math.Abs(center.B - expected.Z * 255), 0, 1);
        }
    }

    [Fact]
    public void SnowWorldDrawsItsFourBlockTerrainMarkerAndBothOriginalWindLayers()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original FFVII resources for snow-world rendering.");
        using GpuTestDevice device = new();
        using GpuTriangleRenderer renderer = new(device.Device);
        Ff7Installation installation = Ff7Installation.Discover(root!);
        using Ff7WorldResources resources = Ff7WorldResources.Load(installation, 3);
        Assert.Equal(4, resources.Map.BlockCount);
        int ground = (int)resources.Map.ReadMesh(0, 0).Vertices.Average(vertex => vertex.Y);
        Ff7WorldPresentation scene = new(installation, resources);
        Ff7WorldRenderFrame frame = new(0, true, 1, 0, 0, 0, 0, 0, new(0, 1500, 10000, ground, 0, 400), [new(0, new(4096, ground, 4096), 0, 0, 0, 2), new(21, new(4296, ground, 4096), 0, 0, 0, 2)], []) { ResourceArea = 12 };
        scene.Render(renderer, 640, 480, frame);
        Color[] ordinary = GpuTestDevice.Read(renderer.Target);
        Assert.True(ordinary.Count(pixel => pixel != Color.Black) > 100);
        scene.Render(renderer, 640, 480, frame with { SnowLayers = [new(1, 128, 64, 32), new(2, 64, 32, 64)] });
        Assert.Equal(0, renderer.FrameTerrainUploads);
        Color[] snow = GpuTestDevice.Read(renderer.Target);
        Assert.True(ordinary.Zip(snow).Count(pair => pair.First != pair.Second) > 100);
    }

    [Fact]
    public void WideSteepCameraExtendsTheOriginalLowerSkyBehindTheCurvedFarTerrain()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original FFVII resources for the wide steep world camera.");
        using GpuTestDevice device = new();
        using GpuTriangleRenderer renderer = new(device.Device);
        Ff7Installation installation = Ff7Installation.Discover(root!);
        using Ff7WorldResources resources = Ff7WorldResources.Load(installation);
        Ff7WorldPresentation scene = new(installation, resources);
        Ff7WorldRenderFrame frame = new(0, true, 1, 2, 0, 0, 0, 0, new(3712, 1660, 7000, 308, 0, 400), [new(0, new(185636, 308, 123325), 330, 0, 0, 2)], [new(0, 185636, 123325, 1, 10, 10, new(0, 0, 65), new(145, 255, 190))]);
        scene.Render(renderer, 1720, 667, frame);
        Color[] pixels = GpuTestDevice.Read(renderer.Target);
        Assert.Equal(new Color(145, 255, 190), pixels[20 * 1720 + 1600]);
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_WORLD_RENDER_OUTPUT");
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
            using FileStream image = File.Create(Path.Combine(directory, "wide-steep-sky.png"));
            renderer.Target.SaveAsPng(image, 1720, 667);
        }
    }

    [Theory]
    [InlineData(15000)]
    [InlineData(16000)]
    [InlineData(16512)]
    [InlineData(24192)]
    public void UnderwaterTriangleFogMatchesOriginalPaletteAndRetainsGpuGeometry(int depth)
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original FFVII resources for underwater palette rendering.");
        using GpuTestDevice device = new();
        using GpuTriangleRenderer renderer = new(device.Device);
        Ff7Installation installation = Ff7Installation.Discover(root!);
        using Ff7WorldResources resources = Ff7WorldResources.Load(installation, 2);
        Ff7WorldTextureResources textures = new(installation, resources);
        Ff7WorldTextureDescriptor descriptor = textures.Descriptors[0];
        PcWorldTriangle triangle = new(0, 1, 2, 0, new(descriptor.UOffset, descriptor.VOffset), new(descriptor.UOffset + 15, descriptor.VOffset), new(descriptor.UOffset, descriptor.VOffset + 15), 0);
        PcWorldMesh mesh = new(0, 0, [new(-1000, -1000, depth), new(1000, -1000, depth + 50), new(0, 1000, depth + 100)], [new(0, 4096, 0), new(0, 4096, 0), new(0, 4096, 0)], [triangle]);
        Ff7WorldView view = new(Matrix4x4.Identity, Matrix4x4.Identity, 400, 640, 480, 240);
        Ff7WorldTerrainReference reference = new(textures, underwater: true);
        Ff7WorldTerrainAdapter retained = new(textures, underwater: true);
        renderer.Begin(640, 480, Vector4.UnitW, 0);
        reference.DrawNative(renderer, mesh, Vector3.Zero, view, _ => 0, int.MaxValue);
        renderer.End();
        Color[] expected = GpuTestDevice.Read(renderer.Target);
        Assert.True(expected.Count(pixel => pixel != Color.Black) > 200);
        renderer.Begin(640, 480, Vector4.UnitW, 0);
        retained.DrawRetained(renderer, mesh, Vector3.Zero, view, _ => 0, int.MaxValue);
        renderer.End();
        Assert.Equal(1, renderer.FrameTerrainUploads);
        AssertSimilar(expected, GpuTestDevice.Read(renderer.Target));
        renderer.Begin(640, 480, Vector4.UnitW, 0);
        retained.DrawRetained(renderer, mesh, Vector3.Zero, view, _ => 0, int.MaxValue);
        renderer.End();
        Assert.Equal(0, renderer.FrameTerrainUploads);
        AssertSimilar(expected, GpuTestDevice.Read(renderer.Target));
    }

    [Fact]
    public void WideSurfaceCameraMatchesClippedOriginalTerrain()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original FFVII resources for wide world terrain checks.");
        using GpuTestDevice device = new();
        using GpuTriangleRenderer renderer = new(device.Device);
        Ff7Installation installation = Ff7Installation.Discover(root!);
        using Ff7WorldResources resources = Ff7WorldResources.Load(installation);
        Ff7WorldPresentationData data = Ff7PcExecutableData.LoadWorldPresentation(installation, resources);
        Ff7WorldVisibility visibility = new(data);
        Vector3 focus = new(185636, 307, 123325);
        Ff7WorldView view = new Ff7WorldCameraProjection(data).Create(focus, 3936, 1795, 7029, 307, 0, 400, 1720, 667, 2);
        IReadOnlyList<Ff7WorldChunkPlacement> native = visibility.RequiredChunks((int)focus.X, (int)focus.Z, 3936);
        float depth = native.SelectMany(chunk => resources.Map.ReadMesh(chunk.BlockIndex, chunk.MeshIndex).Vertices.Select(vertex => Vector3.Transform(vertex + chunk.Origin, view.NativeView).Z)).Max();
        IReadOnlyList<Ff7WorldChunkPlacement> chunks = Ff7WorldViewportChunks.Extend(native, focus, view, depth);
        Ff7WorldTextureResources textures = new(installation, resources);
        Ff7WorldTerrainReference reference = new(textures);
        Ff7WorldTerrainAdapter retained = new(textures);
        (PcWorldMesh Mesh, Vector3 Origin)[] meshes = chunks.Select(chunk => (resources.Map.ReadMesh(chunk.BlockIndex, chunk.MeshIndex), chunk.Origin)).ToArray();
        renderer.Begin(view.Width, view.Height, new(1, 0, 1, 1), 0);
        foreach ((PcWorldMesh mesh, Vector3 origin) in meshes)
        {
            reference.DrawNative(renderer, mesh, origin, view, _ => 0);
        }
        renderer.End();
        Color[] expected = GpuTestDevice.Read(renderer.Target);
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_WORLD_RENDER_OUTPUT");
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
            using FileStream image = File.Create(Path.Combine(directory, "wide-reference.png"));
            renderer.Target.SaveAsPng(image, view.Width, view.Height);
        }
        renderer.Begin(view.Width, view.Height, new(1, 0, 1, 1), 0);
        foreach ((PcWorldMesh mesh, Vector3 origin) in meshes)
        {
            retained.DrawRetained(renderer, mesh, origin, view, _ => 0, 5000);
        }
        renderer.End();
        Color[] actual = GpuTestDevice.Read(renderer.Target);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            using FileStream image = File.Create(Path.Combine(directory, "wide-retained.png"));
            renderer.Target.SaveAsPng(image, view.Width, view.Height);
        }
        output.WriteLine($"Native {native.Count}, wide {chunks.Count}; reference coverage {expected.Count(pixel => pixel != Color.Magenta)}, retained coverage {actual.Count(pixel => pixel != Color.Magenta)}.");
        AssertSimilar(expected, actual);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(3)]
    public void ViewportFarDepthMatchesFullScanOnMovingOriginalWorldCameras(int worldId)
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original FFVII resources for the exact world depth comparison.");
        Ff7Installation installation = Ff7Installation.Discover(root!);
        using Ff7WorldResources resources = Ff7WorldResources.Load(installation, worldId);
        Ff7WorldPresentationData data = Ff7PcExecutableData.LoadWorldPresentation(installation, resources);
        Ff7WorldPresentation scene = new(installation, resources);
        Ff7WorldVisibility visibility = new(data);
        Ff7WorldCameraProjection camera = new(data);
        bool underwater = worldId == 2;
        bool snow = worldId == 3;
        Vector3[] landmarks = worldId switch
        {
            2 => [new(164668, -4000, 141000), new(0, -4000, 0), new(0x47FFF, -4000, 0x37FFF)],
            3 => [new(4096, 0, 4096), new(0, 0, 0), new(0x47FFF, 0, 0x37FFF)],
            _ => [new(185636, 308, 123325), new(0, 0, 0), new(0x47FFF, 0, 0x37FFF), new(180224, 308, 180224)]
        };
        (int Width, int Height)[] formats = [(640, 480), (960, 540), (1720, 667)];
        Dictionary<(int Block, int Mesh), PcWorldMesh> meshes = [];
        PcWorldMesh ReadMesh(Ff7WorldChunkPlacement chunk)
        {
            var key = (chunk.BlockIndex, chunk.MeshIndex);
            if (!meshes.TryGetValue(key, out PcWorldMesh? mesh))
            {
                mesh = resources.Map.ReadMesh(chunk.BlockIndex, chunk.MeshIndex);
                meshes.Add(key, mesh);
            }
            return mesh;
        }

        List<(IReadOnlyList<Ff7WorldChunkPlacement> Chunks, Ff7WorldView View)> moving = [];
        int allVertices = 0;
        int selectedVertices = 0;
        int bounds = 0;
        bool sawSeam = false;
        bool sawVariant = false;
        for (int step = 0; step < 48; step++)
        {
            foreach (Vector3 landmark in landmarks)
            {
                int x = ((int)landmark.X + step * 183) % 0x48000;
                int z = ((int)landmark.Z + step * 319) % 0x38000;
                Vector3 focus = new(x, landmark.Y, z);
                int heading = step * 113 & 4095;
                int pitch = 1500 + step * 17 % 400;
                int roll = step * 7 - 160;
                int state = worldId == 0 ? step % 5 : 0;
                IReadOnlyList<Ff7WorldChunkPlacement> native = visibility.RequiredChunks(x, z, heading, state, underwater, snow);
                sawSeam |= native.Any(chunk => chunk.Origin.X < 0 || chunk.Origin.X >= 0x48000 || chunk.Origin.Z < 0 || chunk.Origin.Z >= 0x38000);
                sawVariant |= native.Any(chunk => chunk.BlockIndex >= 63);
                foreach ((int width, int height) in formats)
                {
                    Ff7WorldView view = camera.Create(focus, heading, pitch, 10000 - step * 83, (int)landmark.Y, roll, 400, width, height, step % 4, step % 3 - 1, step % 5 - 2);
                    float expected = ReferenceDepth(native, view, ReadMesh);
                    float actual = scene.ReadFarDepth(native, view, out int vertices);
                    Assert.Equal(BitConverter.SingleToInt32Bits(expected), BitConverter.SingleToInt32Bits(actual));
                    Assert.Equal(Ff7WorldViewportChunks.Extend(native, focus, view, expected, state, underwater, snow), Ff7WorldViewportChunks.Extend(native, focus, view, actual, state, underwater, snow));
                    if (width * 3 <= height * 4)
                    {
                        Assert.Equal(0, vertices);
                    }
                    else
                    {
                        moving.Add((native, view));
                        allVertices += native.Sum(chunk => ReadMesh(chunk).Vertices.Count);
                        selectedVertices += vertices;
                        bounds += native.Count;
                    }
                }
            }
        }
        Assert.True(sawSeam);
        Assert.Equal(worldId == 0, sawVariant);
        Assert.True(selectedVertices + bounds < allVertices / 2, $"Only avoided {allVertices - selectedVertices - bounds} of {allVertices} transforms.");

        double[] referenceTimes = new double[moving.Count];
        double[] retainedTimes = new double[moving.Count];
        for (int i = 0; i < moving.Count; i++)
        {
            (IReadOnlyList<Ff7WorldChunkPlacement> chunks, Ff7WorldView view) = moving[i];
            long start = Stopwatch.GetTimestamp();
            float baseline = ReferenceDepth(chunks, view, ReadMesh);
            referenceTimes[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            start = Stopwatch.GetTimestamp();
            float retained = scene.ReadFarDepth(chunks, view, out _);
            retainedTimes[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            Assert.Equal(baseline, retained);
        }
        Array.Sort(referenceTimes);
        Array.Sort(retainedTimes);
        int p99 = (int)Math.Ceiling(moving.Count * 0.99) - 1;
        output.WriteLine($"World {worldId}, {moving.Count} moving widescreen views: {allVertices} full-depth transforms vs {selectedVertices} actual vertices plus {bounds} bounds, CPU p99 {referenceTimes[p99]:F5} -> {retainedTimes[p99]:F5} ms.");
        if (worldId == 0)
        {
            Vector3 foot = landmarks[0];
            Ff7WorldView view = camera.Create(foot, 0, 1500, 10000, 308, 0, 400, 1720, 667, 0);
            IReadOnlyList<Ff7WorldChunkPlacement> native = visibility.RequiredChunks((int)foot.X, (int)foot.Z, 0);
            Assert.Equal(ReferenceDepth(native, view, ReadMesh), scene.ReadFarDepth(native, view, out int vertices));
            output.WriteLine($"Surface foot reference X{foot.X}/Z{foot.Z}: {native.Sum(chunk => ReadMesh(chunk).Vertices.Count)} transforms vs {vertices} actual vertices plus {native.Count} bounds.");
        }
    }

    [Theory]
    [InlineData(640, 480)]
    [InlineData(960, 540)]
    [InlineData(1720, 667)]
    public void ViewportDepthPreservesExactRetainedTerrainPixels(int width, int height)
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original FFVII resources for the world depth pixel comparison.");
        Ff7Installation installation = Ff7Installation.Discover(root!);
        using Ff7WorldResources resources = Ff7WorldResources.Load(installation);
        Ff7WorldPresentationData data = Ff7PcExecutableData.LoadWorldPresentation(installation, resources);
        Ff7WorldCameraProjection camera = new(data);
        Ff7WorldVisibility visibility = new(data);
        Ff7WorldPresentation scene = new(installation, resources);
        Ff7WorldTerrainAdapter terrain = new(new Ff7WorldTextureResources(installation, resources));
        using GpuTestDevice device = new();
        using GpuTriangleRenderer renderer = new(device.Device);
        Dictionary<(int Block, int Mesh), PcWorldMesh> meshes = [];
        PcWorldMesh ReadMesh(Ff7WorldChunkPlacement placement)
        {
            var key = (placement.BlockIndex, placement.MeshIndex);
            if (!meshes.TryGetValue(key, out PcWorldMesh? mesh))
            {
                mesh = resources.Map.ReadMesh(placement.BlockIndex, placement.MeshIndex);
                meshes.Add(key, mesh);
            }
            return mesh;
        }
        (Vector3 Focus, int Heading, int State)[] positions =
        [
            (new(185636, 308, 123325), 3712, 0),
            (new(0x47FF0, 250, 0x37FF0), 3936, 0),
            (new(16, 250, 16), 0, 0),
            (new(180224, 308, 180224), 778, 3)
        ];
        bool drewTerrain = false;
        foreach ((Vector3 focus, int heading, int state) in positions)
        {
            Ff7WorldView view = camera.Create(focus, heading, 1660, 7000, (int)focus.Y, 29, 400, width, height, 2);
            IReadOnlyList<Ff7WorldChunkPlacement> native = visibility.RequiredChunks((int)focus.X, (int)focus.Z, heading, state);
            IReadOnlyList<Ff7WorldChunkPlacement> expected = Ff7WorldViewportChunks.Extend(native, focus, view, ReferenceDepth(native, view, ReadMesh), state);
            IReadOnlyList<Ff7WorldChunkPlacement> actual = Ff7WorldViewportChunks.Extend(native, focus, view, scene.ReadFarDepth(native, view, out _), state);
            Color[] reference = Draw(expected);
            drewTerrain |= reference.Any(color => color != Color.Black);
            Assert.True(reference.AsSpan().SequenceEqual(Draw(actual)), $"World pixels changed at {focus}, {width}×{height}.");

            Color[] Draw(IReadOnlyList<Ff7WorldChunkPlacement> chunks)
            {
                renderer.Begin(width, height, Vector4.UnitW, 0);
                foreach (Ff7WorldChunkPlacement placement in chunks)
                {
                    terrain.DrawRetained(renderer, ReadMesh(placement), placement.Origin, view, _ => 0, 5000);
                }
                renderer.End();
                return GpuTestDevice.Read(renderer.Target);
            }
        }
        Assert.True(drewTerrain);
    }

    private static float ReferenceDepth(IReadOnlyList<Ff7WorldChunkPlacement> chunks, Ff7WorldView view, Func<Ff7WorldChunkPlacement, PcWorldMesh> readMesh)
    {
        float depth = 1;
        if (view.Width * 3L > view.Height * 4L)
        {
            foreach (Ff7WorldChunkPlacement chunk in chunks)
            {
                foreach (Vector3 vertex in readMesh(chunk).Vertices)
                {
                    depth = MathF.Max(depth, Vector3.Transform(vertex + chunk.Origin, view.NativeView).Z);
                }
            }
        }
        return depth;
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    public void OriginalBridgeAndCurvedTerrainMatchTheCpuReference(int bridgeIndex, bool acrossSeam)
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original FFVII resources for retained terrain checks.");
        using GpuTestDevice device = new();
        using GpuTriangleRenderer renderer = new(device.Device);
        Ff7Installation installation = Ff7Installation.Discover(root!);
        using Ff7WorldResources resources = Ff7WorldResources.Load(installation);
        Ff7WorldPresentationData data = Ff7PcExecutableData.LoadWorldPresentation(installation, resources);
        var definitions = Ff7PcExecutableData.LoadWorldBridges(installation);
        Ff7WorldBridgeGeometry bridges = new(definitions, new(data));
        Assert.Equal(3, definitions.Count);
        Ff7WorldBridgeDefinition bridge = definitions[bridgeIndex];
        int block = (bridge.ChunkZ >> 2) * 9 + (bridge.ChunkX >> 2);
        int meshIndex = (bridge.ChunkZ & 3) * 4 + (bridge.ChunkX & 3);
        PcWorldMesh mesh = resources.Map.ReadMesh(block, meshIndex);
        Ff7WorldTextureResources textures = new(installation, resources);
        Ff7WorldTerrainAdapter terrain = new(textures);
        Ff7WorldTerrainReference referenceTerrain = new(textures);
        Ff7WorldTextureAnimationResources cycles = new(installation, resources, textures.Descriptors);
        Vector3 origin = acrossSeam ? new(0x48000, 0, -0x38000) : Vector3.Zero;
        Matrix4x4 rotation = Matrix4x4.CreateRotationX(MathF.PI / 4);
        float centerY = mesh.Vertices.Average(position => position.Y);
        Matrix4x4 camera = Matrix4x4.CreateTranslation(-origin.X - 4096, -centerY, -origin.Z - 4096) * rotation * Matrix4x4.CreateTranslation(0, 0, 20000);
        Ff7WorldView view = new(camera, rotation, 400, 640, 480, acrossSeam ? 312 : 320) { OffsetX = acrossSeam ? 4 : 0 };

        for (int i = 0; i < 2; i++)
        {
            Ff7WorldBridgeDeformation deformation = new(bridge.Index, 7 + i * 11);
            uint counter = i == 0 ? 0u : 18u;
            int Frame(int texture) => cycles.Frame(texture, counter);
            Vector3 Deform(int vertex, Vector3 position) => bridges.Vertex(bridge.ChunkX, bridge.ChunkZ, vertex, position, deformation);
            void Reference()
            {
                renderer.Begin(view.Width, view.Height, Vector4.UnitW, 0);
                referenceTerrain.DrawNative(renderer, mesh, origin, view, Frame, deformVertex: Deform);
                renderer.End();
            }
            void Retained()
            {
                renderer.Begin(view.Width, view.Height, Vector4.UnitW, 0);
                terrain.DrawRetained(renderer, mesh, origin, view, Frame, 5000, bridge, bridges.RotationAxis(bridge, deformation));
                renderer.End();
            }
            Reference();
            Color[] expected = GpuTestDevice.Read(renderer.Target);
            Assert.True(expected.Count(pixel => pixel != Color.Black) > 200);
            Retained();
            Assert.Equal(i == 0 ? 1 : 0, renderer.FrameTerrainUploads);
            Color[] actual = GpuTestDevice.Read(renderer.Target);
            AssertSimilar(expected, actual);
            if (i == 1 && !acrossSeam)
            {
                for (int warmup = 0; warmup < 8; warmup++)
                {
                    Reference();
                    Retained();
                }
                var reference = Measure(Reference, Retained);
                Assert.Equal(0, renderer.FrameTerrainUploads);
                output.WriteLine($"25 frames: reference {reference.ReferenceMilliseconds:F3} ms/{reference.ReferenceBytes} managed bytes, retained {reference.RetainedMilliseconds:F3} ms/{reference.RetainedBytes} managed bytes, {renderer.CachedTerrainBytes} retained terrain bytes.");
            }
        }
    }

    [Fact]
    public void TextureFrameChangesDoNotUploadGeometry()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original FFVII resources for retained animated terrain checks.");
        using GpuTestDevice device = new();
        using GpuTriangleRenderer renderer = new(device.Device);
        Ff7Installation installation = Ff7Installation.Discover(root!);
        using Ff7WorldResources resources = Ff7WorldResources.Load(installation);
        Ff7WorldTextureResources textures = new(installation, resources);
        Ff7WorldTextureAnimationResources cycles = new(installation, resources, textures.Descriptors);
        Ff7WorldTextureCycle cycle = cycles.Cycles.First(candidate => candidate.FrameCount > 1);
        Ff7WorldTextureDescriptor descriptor = textures.Descriptors[cycle.TextureIndex];
        PcWorldTriangle triangle = new(0, 1, 2, 0, new(descriptor.UOffset, descriptor.VOffset), new(descriptor.UOffset + 15, descriptor.VOffset), new(descriptor.UOffset, descriptor.VOffset + 15), checked((ushort)cycle.TextureIndex));
        PcWorldMesh mesh = new(0, 0, [new(-200, -100, 1000), new(200, -100, 1000), new(0, 100, 1000)], [new(0, 4096, 0), new(0, 4096, 0), new(0, 4096, 0)], [triangle]);
        Ff7WorldTerrainAdapter terrain = new(textures);
        Ff7WorldTerrainReference reference = new(textures);
        Ff7WorldView view = new(Matrix4x4.Identity, Matrix4x4.Identity, 400, 640, 480, 240);
        Color[]? first = null;
        for (uint counter = 0; counter <= cycle.Divisor; counter += (uint)cycle.Divisor)
        {
            int Frame(int texture) => cycles.Frame(texture, counter);
            renderer.Begin(view.Width, view.Height, Vector4.UnitW, 0);
            reference.DrawNative(renderer, mesh, Vector3.Zero, view, Frame);
            renderer.End();
            Color[] expected = GpuTestDevice.Read(renderer.Target);
            Assert.True(expected.Count(pixel => pixel != Color.Black) > 200);
            renderer.Begin(view.Width, view.Height, Vector4.UnitW, 0);
            terrain.DrawRetained(renderer, mesh, Vector3.Zero, view, Frame, 5000);
            renderer.End();
            Assert.Equal(counter == 0 ? 1 : 0, renderer.FrameTerrainUploads);
            Color[] actual = GpuTestDevice.Read(renderer.Target);
            AssertSimilar(expected, actual);
            if (first is null)
            {
                first = actual;
            }
            else
            {
                Assert.False(first.SequenceEqual(actual));
            }
        }
    }

    [Fact]
    public void UnderwaterFrameDrawsOriginalTerrainAndVehicleModels()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original FFVII resources for underwater rendering checks.");
        using GpuTestDevice device = new();
        using GpuTriangleRenderer renderer = new(device.Device);
        Ff7Installation installation = Ff7Installation.Discover(root!);
        using Ff7WorldResources resources = Ff7WorldResources.Load(installation, 2);
        Ff7WorldCharacterDescriptor submarine = Ff7PcExecutableData.LoadWorldCharacterDescriptor(installation, 13, 2, 6);
        Ff7WorldCharacterDescriptor emerald = Ff7PcExecutableData.LoadWorldCharacterDescriptor(installation, 30, 2);
        Assert.Equal("ddd.hrc", submarine.HrcName, ignoreCase: true);
        Assert.Equal(((short)-17, (short)-15, (short)10), submarine.ColorOffset);
        Assert.Equal("bud.hrc", emerald.HrcName, ignoreCase: true);
        Assert.Equal(2, emerald.Load(resources).Animations.Count);
        Ff7WorldPresentation scene = new(installation, resources);
        Ff7WorldRenderFrame frame = new(13, true, 1, 2, 0, 0, 0, 0, new(0, 1800, 7000, -4000, 0, 400),
            [new(13, new(164668, -4000, 141000), 0, 0, 0, 2), new(30, new(164668, -4250, 139764), 0, 0, 0, 2)], [])
        {
            SubmarineTint = 6
        };
        scene.Render(renderer, 640, 480, frame);
        Assert.True(renderer.FrameTerrainUploads > 0);
        Assert.True(GpuTestDevice.Read(renderer.Target).Count(pixel => pixel != Color.Black) > 100);
    }

    private static void AssertSimilar(Color[] expected, Color[] actual)
    {
        int count = expected.Zip(actual).Count(pair => Math.Max(Math.Abs(pair.First.R - pair.Second.R), Math.Max(Math.Abs(pair.First.G - pair.Second.G), Math.Abs(pair.First.B - pair.Second.B))) > 3);
        Assert.True(count <= expected.Length / 100, $"{count} pixels exceeded the channel tolerance.");
    }

    private static (double ReferenceMilliseconds, long ReferenceBytes, double RetainedMilliseconds, long RetainedBytes) Measure(Action reference, Action retained)
    {
        TimeSpan referenceTime = TimeSpan.Zero;
        TimeSpan retainedTime = TimeSpan.Zero;
        long referenceBytes = 0;
        long retainedBytes = 0;
        for (int i = 0; i < 25; i++)
        {
            if ((i & 1) == 0)
            {
                MeasureFrame(reference, ref referenceTime, ref referenceBytes);
                MeasureFrame(retained, ref retainedTime, ref retainedBytes);
            }
            else
            {
                MeasureFrame(retained, ref retainedTime, ref retainedBytes);
                MeasureFrame(reference, ref referenceTime, ref referenceBytes);
            }
        }
        return (referenceTime.TotalMilliseconds, referenceBytes, retainedTime.TotalMilliseconds, retainedBytes);
    }

    private static void MeasureFrame(Action render, ref TimeSpan elapsed, ref long bytes)
    {
        long allocation = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        render();
        elapsed += Stopwatch.GetElapsedTime(start);
        bytes += GC.GetAllocatedBytesForCurrentThread() - allocation;
    }
}
