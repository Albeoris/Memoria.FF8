using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverUnsupportedVisualTests
{
    private static readonly SceneCameraPlacement Camera = new(Vector3.Zero, Vector3.UnitZ);

    [Theory]
    [InlineData(0x40)]
    [InlineData(0x48)]
    public void Ordinary_ordering_keeps_triangles_on_both_sides_of_an_unsupported_packet(int opcode)
    {
        CrossoverNativeEffectVisual visual = Effect(WithNeighbors([0x03000000, (uint)opcode << 24 | 0x00808080, Point(40, 20), Point(60, 20)]));
        TriangleCapture capture = new();

        Assert.Equal(2, visual.Draw(capture, Camera, 320, 240));
        AssertNeighbors(capture);
        Assert.ThrowsAny<NotSupportedException>(() => (visual with { SkipUnsupportedVisualOperations = false }).Draw(new TriangleCapture(), Camera, 320, 240));
    }

    [Fact]
    public void Unavailable_foreign_material_skips_its_packet_and_malformed_attributes_still_throw()
    {
        using CrossoverArenaSurfaceCapture materials = new(() => throw new InvalidOperationException("The unknown material must never allocate an offscreen renderer."));
        NativeBattleForeignSurface surface = new(new UnavailableMaterial(), [Vector2.Zero, Vector2.UnitX, Vector2.UnitY], [Vector4.One, Vector4.One, Vector4.One]);
        CrossoverNativeEffectVisual visual = WithForeignMaterial(surface);
        visual.Renderer.ForeignMaterialResolver = materials.Resolve;
        TriangleCapture capture = new();

        materials.Prepare(visual);
        Assert.Equal(2, visual.Draw(capture, Camera, 320, 240));
        AssertNeighbors(capture);
        Assert.ThrowsAny<NotSupportedException>(() => materials.Prepare(visual with { SkipUnsupportedVisualOperations = false }));

        CrossoverNativeEffectVisual malformed = WithForeignMaterial(surface with { Uv = [Vector2.Zero] });
        malformed.Renderer.ForeignMaterialResolver = materials.Resolve;
        materials.Prepare(malformed);
        Assert.Throws<InvalidDataException>(() => malformed.Draw(new TriangleCapture(), Camera, 320, 240));
    }

    [Fact]
    public void Ordinary_modules_draw_supported_flash_packets_around_unsupported_supplementary_draws()
    {
        CrossoverNativeSpriteRenderer renderer = CreateRenderer();
        CrossoverNativeEffectVisual visual = new(renderer, [new(NativeBattleModuleDrawKind.Flash, 80), new(NativeBattleModuleDrawKind.Defensive, 0), new(NativeBattleModuleDrawKind.Impact570860, 0), new(NativeBattleModuleDrawKind.Flash, 120)], NativeBattleEffectTextureState.FromColdProcess(), Matrix4x4.Identity, 1)
        {
            SkipUnsupportedVisualOperations = true
        };

        Assert.Equal(4, visual.Draw(new TriangleCapture(), Camera, 320, 240));
        Assert.ThrowsAny<NotSupportedException>(() => (visual with { SkipUnsupportedVisualOperations = false }).Draw(new TriangleCapture(), Camera, 320, 240));
    }

    [Fact]
    public void Ordinary_defensive_draw_uses_the_installed_emitter_and_loads_its_resource_only_on_demand()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        int reads = 0;
        CrossoverNativeSpriteRenderer renderer = new(assets.ReadNativePrimitiveTables(), [], new(0, 0, 1, 0), () =>
        {
            reads++;
            return game.ReadNativeBattleDefensiveResources();
        });
        NativeBattleModuleDraw flash = new(NativeBattleModuleDrawKind.Flash, 80);
        NativeBattleModuleDraw defensive = new(NativeBattleModuleDrawKind.Defensive, 0) { Phase = 2, Variant = 0, Scale = 4096, Anchor = new(0, 0, 0, 0) };
        CrossoverNativeEffectVisual visual = new(renderer, [flash, flash], NativeBattleEffectTextureState.FromColdProcess(), Matrix4x4.Identity, 1)
        {
            SkipUnsupportedVisualOperations = true
        };
        SceneCameraPlacement camera = new(new(0, 0, -20000), Vector3.Zero) { FocalLength = 216 };

        TriangleCapture flashCapture = new();
        Assert.Equal(4, visual.Draw(flashCapture, camera, 320, 240));
        Assert.Equal(0, reads);

        CrossoverNativeEffectVisual withDefensive = visual with { Draws = [flash, defensive, flash] };
        TriangleCapture defensiveCapture = new();
        Assert.True(withDefensive.Draw(defensiveCapture, camera, 320, 240) > 4);
        Assert.True(defensiveCapture.Positions.Count > flashCapture.Positions.Count);
        Assert.Equal(1, reads);
        Assert.True(withDefensive.Draw(new TriangleCapture(), camera, 320, 240) > 4);
        Assert.Equal(1, reads);
    }

    private static CrossoverNativeEffectVisual WithForeignMaterial(NativeBattleForeignSurface surface)
    {
        NativeBattlePilotVisualGeometry geometry = new(new(1, 1, 0, 1, 0), default, default, default, default, 3) { ForeignSurface = surface };
        return Effect(WithNeighbors([0x07000000, 0x24808080, Point(40, 20), 0, Point(60, 20), 0, Point(40, 50), 0], geometry));
    }

    private static CrossoverNativeEffectVisual Effect(NativeBattleLogicalOrdering ordering)
    {
        NativeBattleEffectTextureState textures = NativeBattleEffectTextureState.FromColdProcess();
        NativeBattleEffectMemory memory = new(null, 0, 0, [], 0, 0, 0, 0) { Textures = textures };
        return new(CreateRenderer(), [], textures, Matrix4x4.Identity, 1)
        {
            Ordering = ordering,
            Memory = memory,
            PublishedFrame = new(ordering, [], []),
            SkipUnsupportedVisualOperations = true
        };
    }

    private static CrossoverNativeSpriteRenderer CreateRenderer()
    {
        ImmutableArray<byte> bytes = ImmutableArray.CreateRange(new byte[256]);
        ImmutableArray<uint> handlers = ImmutableArray.CreateRange(new uint[256]);
        ImmutableArray<byte> lengths = bytes.SetItem(0x20, 4).SetItem(0x24, 7).SetItem(0x40, 3).SetItem(0x48, 3).SetItem(0x62, 3);
        ImmutableArray<uint> first = handlers.SetItem(0x20, 1).SetItem(0x24, 1).SetItem(0x40, 1).SetItem(0x48, 1);
        return new(new(lengths, bytes, handlers, first, handlers.SetItem(0x62, 1)), [], new(0, 0, 1, 0));
    }

    private static NativeBattleLogicalOrdering WithNeighbors(ImmutableArray<uint> middle, NativeBattlePilotVisualGeometry? geometry = null)
    {
        return NativeBattleLogicalOrdering.Clear()
            .Prepend(20, new("packets", 0, 0), Triangle(80), 1, [])
            .Prepend(20, new("packets", 0, 64), middle, 1, [], pilotGeometry: geometry)
            .Prepend(20, new("packets", 0, 128), Triangle(10), 1, []);
    }

    private static ImmutableArray<uint> Triangle(uint x) => [0x04000000, 0x20808080, Point(x, 20), Point(x + 20, 20), Point(x, 50)];

    private static uint Point(uint x, uint y) => x | y << 16;

    private static void AssertNeighbors(TriangleCapture capture)
    {
        Assert.Collection(capture.Positions,
            first => Assert.InRange(first.X, 0, 30),
            second => Assert.InRange(second.X, 70, 100));
    }

    private sealed record UnavailableMaterial : INativeBattleForeignMaterial;

    private sealed class TriangleCapture : ITriangleRenderer
    {
        public List<Vector2> Positions { get; } = [];

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            Positions.Add(a.Position);
        }

        public void End()
        {
        }
    }
}
