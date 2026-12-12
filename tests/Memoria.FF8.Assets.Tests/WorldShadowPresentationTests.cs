using System.Collections;
using System.Collections.Immutable;
using System.Numerics;
using System.Reflection;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;

namespace Memoria.FF8.Assets.Tests;

public sealed class WorldShadowPresentationTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void NativeContactKindsProduceTwoGroundedTextureHalves(short kind)
    {
        NativeWorldShadowDraw draw = new(0, new Vector3(1000, 9999, 2000), 0, 40);
        WorldShadowGeometry geometry = WorldShadowPresentation.Create(draw, new NativeWorldContactShape(128, 64, 300, kind));
        Assert.Equal(12, geometry.TextureMember);
        Assert.Equal(4, geometry.Triangles.Count);
        WorldShadowVertex[] vertices = geometry.Triangles.SelectMany(triangle => new[] { triangle.A, triangle.B, triangle.C }).ToArray();
        Assert.All(vertices, vertex => Assert.Equal(40, vertex.Position.Y));
        Assert.Equal(1968, vertices.Min(vertex => vertex.Position.Z), 3);
        Assert.Equal(2032, vertices.Max(vertex => vertex.Position.Z), 3);
        Assert.Equal(kind == 2 ? 1000 : 936, vertices.Min(vertex => vertex.Position.X), 3);
        Assert.Equal(kind == 2 ? 1128 : 1064, vertices.Max(vertex => vertex.Position.X), 3);
        Assert.Equal(0.5f / 16, geometry.Triangles[0].A.Uv.Y);
        Assert.Equal(7.5f / 16, geometry.Triangles[0].C.Uv.Y);
        Assert.Equal(8.5f / 16, geometry.Triangles[2].A.Uv.Y);
        Assert.Equal(15.5f / 16, geometry.Triangles[2].C.Uv.Y);
        Assert.Equal(13, WorldShadowPresentation.Create(draw with { ShapeId = 73 }, new NativeWorldContactShape(128, 64, 300, kind)).TextureMember);
    }

    [Fact]
    public void NativeScaleAndYawAffectFootprintWithoutUsingAirborneActorHeight()
    {
        NativeWorldShadowDraw draw = new(0, new Vector3(1000, 9999, 2000), 1024, -50, 0.75f);
        WorldShadowGeometry geometry = WorldShadowPresentation.Create(draw, new NativeWorldContactShape(128, 64, 300, 1));
        WorldShadowVertex[] vertices = geometry.Triangles.SelectMany(triangle => new[] { triangle.A, triangle.B, triangle.C }).ToArray();
        Assert.Equal(976, vertices.Min(vertex => vertex.Position.X), 3);
        Assert.Equal(1024, vertices.Max(vertex => vertex.Position.X), 3);
        Assert.Equal(1952, vertices.Min(vertex => vertex.Position.Z), 3);
        Assert.Equal(2048, vertices.Max(vertex => vertex.Position.Z), 3);
        Assert.All(vertices, vertex => Assert.Equal(-50, vertex.Position.Y));
    }

    [Fact]
    public void OriginalShadowFootprintWritesFourDetachedTrianglesWithoutAllocating()
    {
        using WorldAssets assets = new(TestResources.GameDirectory);
        NativeWorldContactShape shape = assets.ReadNativeContactShape(1);
        NativeWorldShadowDraw draw = new(1, new Vector3(185636, 1000, 123325), 1024, -50, 0.75f);
        WorldShadowGeometry retained = WorldShadowPresentation.Create(draw, shape);
        Span<WorldShadowTriangle> buffer = stackalloc WorldShadowTriangle[WorldShadowPresentation.TriangleCount];
        Assert.Equal(retained.TextureMember, WorldShadowPresentation.Write(draw, shape, buffer));
        Assert.Equal(retained.Triangles, buffer.ToArray());
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < 512; index++)
        {
            WorldShadowPresentation.Write(draw with { PresentationYaw = 1024 + index / 16f }, shape, buffer);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.Equal(0, allocated);
        Assert.NotEqual(retained.Triangles[0], buffer[0]);
        Assert.Equal(WorldShadowPresentation.Create(draw, shape).Triangles, retained.Triangles);
    }

    [Fact]
    public void OriginalShadowTextureReachesTheDepthAwareSubtractConsumer()
    {
        using WorldAssets assets = new(TestResources.GameDirectory);
        WorldTerrainRenderer renderer = new(assets, 320, 224);
        CaptureTriangles capture = new();
        renderer.TriangleRenderer = capture;
        Type type = typeof(WorldTerrainRenderer);
        type.GetField("view", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(renderer, Matrix4x4.CreateLookAt(new Vector3(0, 10, 20), Vector3.Zero, Vector3.UnitY));
        type.GetField("focal", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(renderer, 100f);
        type.GetField("far", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(renderer, 1000f);
        NativeWorldShadowDraw[] shadows = [new(0, Vector3.Zero, 0, 0)];
        type.GetMethod("DrawWorldShadows", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(renderer, [shadows, null]);
        Assert.Equal(4, capture.Materials.Count);
        Assert.All(capture.Materials, material =>
        {
            Assert.Equal(TriangleBlend.Subtract, material.Blend);
            Assert.Equal(TriangleDepthComparison.GreaterEqual, material.DepthComparison);
            Assert.False(material.DepthWrite);
            Assert.Equal(0, material.FogEnd);
            Assert.Equal(16, material.Texture!.Width);
            Assert.Equal(16, material.Texture.Height);
        });
    }

    [Theory]
    [InlineData(TriangleBlend.Subtract, 1f, 80, 70, 60)]
    [InlineData(TriangleBlend.HalfAdd, 0f, 60, 65, 70)]
    [InlineData(TriangleBlend.Add, 0f, 120, 130, 140)]
    [InlineData(TriangleBlend.QuarterAdd, 0f, 105, 108, 110)]
    public void CpuNativeBlendsPreserveDepth(TriangleBlend blend, float groundDepth, byte red, byte green, byte blue)
    {
        using WorldAssets assets = new(TestResources.GameDirectory);
        WorldTerrainRenderer renderer = new(assets, 4, 4);
        Type type = typeof(WorldTerrainRenderer);
        type.GetMethod("EnsureSoftwareTarget", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(renderer, null);
        byte[] pixels = (byte[])type.GetField("pixels", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(renderer)!;
        Array.Fill(pixels, (byte)100);
        float[] depth = (float[])type.GetField("depth", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(renderer)!;
        Array.Fill(depth, groundDepth);
        type.GetField("far", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(renderer, 1000f);
        Type screenVertex = type.GetNestedType("ScreenVertex", BindingFlags.NonPublic)!;
        object Vertex(float x, float y)
        {
            return Activator.CreateInstance(screenVertex, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, [x, y, 1f, Vector2.Zero, null, null], null)!;
        }
        PixelImage texture = new(1, 1, [new Rgba32(20, 30, 40, 128)]);
        Type rasterTriangle = type.GetNestedType("RasterTriangle", BindingFlags.NonPublic)!;
        IList queue = (IList)type.GetField("rasterTriangles", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(renderer)!;
        queue.Add(Activator.CreateInstance(rasterTriangle, Vertex(0, 0), Vertex(4, 0), Vertex(0, 4), texture, true, blend, null, null, Vector3.Zero)!);
        type.GetMethod("RasterizeStripes", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(renderer, [3]);
        Assert.Equal(new byte[] { red, green, blue }, pixels.AsSpan(0, 3).ToArray());
        Assert.Equal(new byte[] { 100, 100, 100 }, pixels.AsSpan(15 * 4, 3).ToArray());
        Assert.All(depth, value => Assert.Equal(groundDepth, value));
    }

    [Fact]
    public void TerrainShadowBoundsSkipDisjointSegmentsWithoutChangingSeamClipping()
    {
        const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        const float seam = 16384;
        WorldTerrainRenderer renderer = new(null!, 320, 224);
        Type type = typeof(WorldTerrainRenderer);
        type.GetMethod("EnsureSoftwareTarget", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(renderer, null);
        type.GetField("view", privateInstance)!.SetValue(renderer, Matrix4x4.CreateLookAt(new Vector3(seam, 10, 20), new Vector3(seam, 0, 0), Vector3.UnitY));
        type.GetField("focal", privateInstance)!.SetValue(renderer, 100f);
        type.GetField("far", privateInstance)!.SetValue(renderer, 1000f);
        Type receiverType = type.GetNestedType("TerrainShadowReceiver", BindingFlags.NonPublic)!;
        Type receiverList = typeof(List<>).MakeGenericType(receiverType);
        Type geometryType = type.GetNestedType("TerrainGeometry", BindingFlags.NonPublic)!;
        MethodInfo draw = type.GetMethod("DrawTerrainShadow", privateInstance)!;

        WorldTriangle left = Terrain(seam - 4, 4);
        WorldTriangle right = Terrain(0, 4) with { C = new Vector3(0, 1, 4) * 16 };
        WorldTriangle touching = Terrain(2, 2);
        CountingTriangles disjoint = new(Terrain(20, 4));
        (WorldSegment Segment, Vector3 Offset)[] segments =
        [
            (new(31, 31, 0, [left]), Vector3.Zero),
            (new(0, 0, 0, disjoint), new Vector3(seam, 0, 0)),
            (new(0, 0, 0, [touching]), new Vector3(seam, 0, 0)),
            (new(0, 0, 0, [right with { TextureFlags = 0x10 }, right]), new Vector3(seam, 0, 0))
        ];
        WorldShadowTriangle footprint = new(new(new Vector3(seam - 2, 0, -2) * 16, Vector2.Zero), new(new Vector3(seam + 2, 0, -2) * 16, Vector2.UnitX), new(new Vector3(seam, 0, 2) * 16, Vector2.UnitY));
        PixelImage texture = new(1, 1, [new Rgba32(20, 30, 40, 128)]);

        CaptureTriangles before = Draw(segments, bounded: false);
        Assert.True(disjoint.Reads > 0);
        Assert.Contains(before.Draws, triangle => MathF.Min(triangle.A.Position.X, MathF.Min(triangle.B.Position.X, triangle.C.Position.X)) < 160);
        Assert.Contains(before.Draws, triangle => MathF.Max(triangle.A.Position.X, MathF.Max(triangle.B.Position.X, triangle.C.Position.X)) > 160);
        disjoint.Reads = 0;
        CaptureTriangles bounded = Draw(segments, bounded: true);
        Assert.Equal(0, disjoint.Reads);
        Assert.Equal(before.Draws, bounded.Draws);

        (WorldSegment Segment, Vector3 Offset)[] immutable = segments.Select(entry => (entry.Segment with { Triangles = entry.Segment.Triangles.ToImmutableArray() }, entry.Offset)).ToArray();
        Assert.Equal(before.Draws, Draw(immutable, bounded: true).Draws);
        Assert.Equal(before.Draws, Draw(immutable, bounded: true).Draws);

        byte[] reference = DrawSoftware(segments);
        Assert.Contains(reference, component => component < 100);
        Assert.Equal(reference, DrawSoftware(immutable));
        Assert.Equal(reference, DrawSoftware(immutable));

        WorldSegment replaced = immutable[^1].Segment with { SourceId = 32, Triangles = ImmutableArray.Create(right with { TextureFlags = 0x10 }) };
        immutable[^1] = (replaced, immutable[^1].Offset);
        CaptureTriangles leftOnly = Draw([segments[0]], bounded: false);
        Assert.InRange(leftOnly.Draws.Count, 1, before.Draws.Count - 1);
        Assert.Equal(leftOnly.Draws, Draw(immutable, bounded: true).Draws);

        List<WorldTriangle> mutable = [right with { TextureFlags = 0x10 }];
        (WorldSegment Segment, Vector3 Offset)[] edited = [(new(0, 0, 0, mutable), new Vector3(seam, 0, 0))];
        Assert.Empty(Draw(edited, bounded: false).Draws);
        mutable[0] = right;
        Assert.NotEmpty(Draw(edited, bounded: false).Draws);

        void Submit((WorldSegment Segment, Vector3 Offset)[] entries, bool bounded)
        {
            IList receivers = (IList)Activator.CreateInstance(receiverList)!;
            foreach ((WorldSegment segment, Vector3 offset) in entries)
            {
                (Vector2 Minimum, Vector2 Maximum)? bounds = null;
                if (bounded)
                {
                    object geometry = Activator.CreateInstance(geometryType, segment, new object())!;
                    Vector3 minimum = (Vector3)geometryType.GetField("Minimum")!.GetValue(geometry)! + offset;
                    Vector3 maximum = (Vector3)geometryType.GetField("Maximum")!.GetValue(geometry)! + offset;
                    bounds = (new(minimum.X, minimum.Z), new(maximum.X, maximum.Z));
                }
                receivers.Add(Activator.CreateInstance(receiverType, segment, offset, bounds)!);
            }
            draw.Invoke(renderer, [footprint, texture, receivers]);
        }

        CaptureTriangles Draw((WorldSegment Segment, Vector3 Offset)[] entries, bool bounded)
        {
            CaptureTriangles capture = new();
            renderer.TriangleRenderer = capture;
            Submit(entries, bounded);
            return capture;
        }

        byte[] DrawSoftware((WorldSegment Segment, Vector3 Offset)[] entries)
        {
            renderer.TriangleRenderer = null;
            byte[] pixels = (byte[])type.GetField("pixels", privateInstance)!.GetValue(renderer)!;
            Array.Fill(pixels, (byte)100);
            float[] depth = (float[])type.GetField("depth", privateInstance)!.GetValue(renderer)!;
            Array.Fill(depth, 0f);
            IList queue = (IList)type.GetField("rasterTriangles", privateInstance)!.GetValue(renderer)!;
            queue.Clear();
            Submit(entries, bounded: false);
            type.GetMethod("RasterizeStripes", privateInstance)!.Invoke(renderer, [3]);
            return (byte[])pixels.Clone();
        }

        static WorldTriangle Terrain(float left, float width)
        {
            return new WorldTriangle(new Vector3(left, 0, -4) * 16, new Vector3(left + width, 0, -4) * 16, new Vector3(left + width, 0, 4) * 16, Vector2.Zero, Vector2.UnitX, Vector2.UnitY, 0, 0, 0, 0, 0);
        }
    }

    private sealed class CountingTriangles(WorldTriangle triangle) : IReadOnlyList<WorldTriangle>
    {
        public int Reads { get; set; }
        public int Count => 1;
        public WorldTriangle this[int index]
        {
            get
            {
                Reads++;
                return triangle;
            }
        }
        public IEnumerator<WorldTriangle> GetEnumerator()
        {
            yield return triangle;
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class CaptureTriangles : ITriangleRenderer
    {
        public List<TriangleMaterial> Materials { get; } = [];
        public List<(TriangleVertex A, TriangleVertex B, TriangleVertex C, TriangleMaterial Material)> Draws { get; } = [];
        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
        }
        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            Materials.Add(material);
            Draws.Add((a, b, c, material));
        }
        public void End()
        {
        }
    }
}
