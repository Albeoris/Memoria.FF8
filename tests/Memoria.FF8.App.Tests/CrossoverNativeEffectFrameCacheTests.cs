using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverNativeEffectFrameCacheTests
{
    [Fact]
    public void Repeated_module_draws_reuse_packets_until_the_draws_or_native_camera_change()
    {
        ImmutableArray<byte> lengths = ImmutableArray.CreateRange(new byte[256]).SetItem(0x62, 3);
        ImmutableArray<uint> handlers = ImmutableArray.CreateRange(new uint[256]);
        CrossoverNativeSpriteRenderer compositor = new(new(lengths, ImmutableArray.CreateRange(new byte[256]), handlers, handlers, handlers.SetItem(0x62, 1)), [], new(0, 0, 1, 0));
        NativeBattleModuleDraw flash = new(NativeBattleModuleDrawKind.Flash, 80);
        CrossoverNativeEffectVisual visual = new(compositor, [flash], NativeBattleEffectTextureState.FromColdProcess(), Matrix4x4.Identity, 1);
        SceneCameraPlacement camera = new(Vector3.Zero, Vector3.UnitZ);
        Capture capture = new();
        OrderingCounter counter = new();
        using NativeBattlePhaseTiming.ObservationScope observation = NativeBattlePhaseTiming.Observe(counter);
        Assert.True(visual.Draw(capture, camera, 320, 240) > 0);
        Assert.Equal(1, counter.Traversals);
        Assert.True(visual.Draw(capture, camera with { }, 640, 360) > 0);
        Assert.Equal(1, counter.Traversals);
        Assert.True(visual.Draw(capture, camera with { FocalLength = 400 }, 640, 360) > 0);
        Assert.Equal(2, counter.Traversals);
        Assert.True((visual with { Draws = [flash with { Intensity = 120 }] }).Draw(capture, camera with { FocalLength = 400 }, 640, 360) > 0);
        Assert.Equal(3, counter.Traversals);
    }

    [Fact]
    public void Repeated_presents_reuse_the_native_ordering_and_submit_with_the_current_viewport_and_material_resolver()
    {
        ImmutableArray<byte> lengths = ImmutableArray.CreateRange(new byte[256]).SetItem(0x24, 7);
        ImmutableArray<uint> emptyHandlers = ImmutableArray.CreateRange(new uint[256]);
        NativeBattlePrimitiveTables tables = new(lengths, ImmutableArray.CreateRange(new byte[256]), emptyHandlers, emptyHandlers.SetItem(0x24, 1), emptyHandlers);
        CrossoverNativeSpriteRenderer compositor = new(tables, [], new(0, 0, 1, 0));
        NativeBattleForeignSurface surface = new(new Material(), [Vector2.Zero, Vector2.UnitX, Vector2.UnitY], [Vector4.One, Vector4.One, Vector4.One]);
        NativeBattlePilotVisualGeometry geometry = new(new(1, 1, 0, 1, 0), default, default, default, default, 3) { ForeignSurface = surface };
        NativeBattleLogicalOrdering ordering = NativeBattleLogicalOrdering.Clear().Prepend(20, new("host-body", 0, 0), [0x07000000, 0x24808080, 20u | (20u << 16), 0, 80u | (20u << 16), 0, 20u | (80u << 16), 0], 1, [100, 100, 100, 0], pilotGeometry: geometry);
        NativeBattlePrimitiveFrame published = new(ordering, [], []);
        NativeBattleEffectTextureState textures = NativeBattleEffectTextureState.FromColdProcess();
        NativeBattleEffectMemory memory = new(null, 0, 0, [], 0, 0, 0, 0) { Textures = textures };
        CrossoverNativeEffectVisual visual = new(compositor, [], textures, Matrix4x4.Identity, 1) { Ordering = ordering, Memory = memory, PublishedFrame = published };
        SceneCameraPlacement camera = new(Vector3.Zero, Vector3.UnitZ);
        Capture capture = new();
        OrderingCounter counter = new();
        using NativeBattlePhaseTiming.ObservationScope observation = NativeBattlePhaseTiming.Observe(counter);

        compositor.ForeignMaterialResolver = _ => new(new(null, Sampler: TriangleSampler.PointClamp), false);
        Assert.Equal(1, visual.Draw(capture, camera, 320, 240));
        Vector2 originalPosition = capture.Position;
        Assert.Equal(TriangleSampler.PointClamp, capture.Sampler);

        compositor.ForeignMaterialResolver = _ => new(new(null, Sampler: TriangleSampler.LinearClamp), false);
        Assert.Equal(1, (visual with { }).Draw(capture, camera, 640, 360));
        Assert.NotEqual(originalPosition, capture.Position);
        Assert.Equal(TriangleSampler.LinearClamp, capture.Sampler);
        Assert.Equal(1, counter.Traversals);

        CrossoverNativeEffectVisual nextFrame = visual with { PublishedFrame = published with { } };
        Assert.Equal(1, nextFrame.Draw(capture, camera, 640, 360));
        Assert.Equal(2, counter.Traversals);

        CrossoverNativeEffectVisual nextMemory = nextFrame with { Memory = memory with { } };
        Assert.Equal(1, nextMemory.Draw(capture, camera, 640, 360));
        Assert.Equal(3, counter.Traversals);

        CrossoverNativeEffectVisual unpublished = nextFrame with { PublishedFrame = null };
        Assert.Equal(1, unpublished.Draw(capture, camera, 640, 360));
        Assert.Equal(1, unpublished.Draw(capture, camera, 640, 360));
        Assert.Equal(5, counter.Traversals);
    }

    [Theory]
    [InlineData(false, 80, 560, 324)]
    [InlineData(true, 0, 640, 360)]
    public void Widescreen_scales_affine_geometry_uniformly_and_preserves_explicit_screen_coverage(bool fullViewport, int left, int right, int bottom)
    {
        ImmutableArray<byte> lengths = ImmutableArray.CreateRange(new byte[256]).SetItem(0x28, 5);
        ImmutableArray<uint> emptyHandlers = ImmutableArray.CreateRange(new uint[256]);
        NativeBattlePrimitiveTables tables = new(lengths, ImmutableArray.CreateRange(new byte[256]), emptyHandlers, emptyHandlers.SetItem(0x28, 1), emptyHandlers);
        CrossoverNativeSpriteRenderer compositor = new(tables, [], new(0, 0, 1, 0));
        NativeBattleLogicalOrdering ordering = NativeBattleLogicalOrdering.Clear().Prepend(20, new("packets", 0, 0), [0x05000000u, 0x28808080u, 0, 320, 216u << 16, (216u << 16) | 320u], 1, [], screenCoverage: fullViewport ? NativeBattleScreenCoverage.Full : null);
        Capture capture = new();

        Assert.Equal(2, compositor.DrawOrdering(capture, ordering, NativeBattleEffectTextureState.FromColdProcess(), 640, 360, 1));
        Assert.Equal(new Vector2(left, 0), capture.MinimumPosition);
        Assert.Equal(new Vector2(right, bottom), capture.MaximumPosition);
    }

    private sealed record Material : INativeBattleForeignMaterial;

    private sealed class Capture : ITriangleRenderer
    {
        public Vector2 Position { get; private set; }
        public Vector2 MinimumPosition { get; private set; } = new(float.PositiveInfinity);
        public Vector2 MaximumPosition { get; private set; } = new(float.NegativeInfinity);
        public TriangleSampler Sampler { get; private set; }

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            Position = a.Position;
            MinimumPosition = Vector2.Min(MinimumPosition, Vector2.Min(a.Position, Vector2.Min(b.Position, c.Position)));
            MaximumPosition = Vector2.Max(MaximumPosition, Vector2.Max(a.Position, Vector2.Max(b.Position, c.Position)));
            Sampler = material.Sampler;
        }

        public void End()
        {
        }
    }

    private sealed class OrderingCounter : INativeBattlePhaseTimingSink
    {
        public bool DetailEnabled => true;
        public int Traversals { get; private set; }

        public void BeginDetail(NativeBattleTimedDetail detail)
        {
            if (detail == NativeBattleTimedDetail.OrderingTraversal)
            {
                Traversals++;
            }
        }

        public void Record(NativeBattleTimedPhase phase, long elapsedTicks)
        {
        }

        public void CompleteCallback()
        {
        }
    }
}
