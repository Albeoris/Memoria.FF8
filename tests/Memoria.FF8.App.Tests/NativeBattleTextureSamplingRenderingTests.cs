using System.Buffers.Binary;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeBattleTextureSamplingRenderingTests
{
    private const ushort Clut = 0x4000;

    [Fact]
    public void BattleSamplerDistinguishesRepeatClampToEdgeAndLegacyClamp()
    {
        PixelImage texture = new(2, 1, [new(255, 0, 0), new(0, 0, 255)]);

        Assert.Equal(new Vector4(0.5f, 0, 0.5f, 1), BattleTextureSampling.Sample(texture, new(0, 0.5f), TriangleSampler.LinearWrap));
        Assert.Equal(new Vector4(1, 0, 0, 1), BattleTextureSampling.Sample(texture, new(0, 0.5f), TriangleSampler.LinearClamp));
        Assert.Equal(new Vector4(0.5f, 0, 0, 0.5f), BattleTextureSampling.Sample(texture, new(0, 0.5f), TriangleSampler.LinearLegacyClamp));
        Assert.Equal(new Vector4(0, 0, 0.25f, 0.25f), BattleTextureSampling.Sample(texture, new(1.25f, -0.5f), TriangleSampler.LinearLegacyClamp));
        Assert.Equal(new Vector4(0, 0, 1, 1), BattleTextureSampling.Sample(texture, new(-0.25f, 0.5f), TriangleSampler.PointWrap));
    }

    [Fact]
    public void OrderedBattleDrawsChangeTheSamplerForTheSameIndexedTexture()
    {
        NativeBattlePrimitiveFrame frame = CreateFrame();
        NativeBattleEffectTextureState textures = CreateTextures();
        TriangleCapture capture = new();
        BattleRenderer renderer = new(320, 216) { TriangleRenderer = capture };

        renderer.RenderNativePrimitiveFrame(frame, textures);
        Assert.Equal(8, capture.Materials.Count);
        Assert.All(capture.Materials, material => Assert.Equal(TriangleSampler.PointWrap, material.Sampler));

        renderer.TextureFiltering = true;
        renderer.RenderNativePrimitiveFrame(frame, textures);
        Assert.Equal(8, capture.Materials.Count);
        Assert.Equal(TriangleSampler.LinearWrap, capture.Materials[0].Sampler);
        Assert.Equal(TriangleSampler.LinearWrap, capture.Materials[2].Sampler);
        Assert.Equal(TriangleSampler.PointWrap, capture.Materials[4].Sampler);
        Assert.Equal(TriangleSampler.PointWrap, capture.Materials[6].Sampler);
        Assert.Same(capture.Materials[2].Texture, capture.Materials[6].Texture);
        Assert.Equal(capture.Materials[2].Blend, capture.Materials[6].Blend);
    }

    [Fact]
    public void SoftwareBattleDrawUsesTheSameOrderedSamplerSelection()
    {
        NativeBattlePrimitiveFrame frame = CreateFrame();
        NativeBattleEffectTextureState textures = CreateTextures();
        BattleRenderer renderer = new(320, 216);
        byte[] point = renderer.RenderNativePrimitiveFrame(frame, textures).ToArray();

        renderer.TextureFiltering = true;
        byte[] filtered = renderer.RenderNativePrimitiveFrame(frame, textures);

        Assert.False(Strip(point, 10).SequenceEqual(Strip(filtered, 10)));
        Assert.False(Strip(point, 40).SequenceEqual(Strip(filtered, 40)));
        Assert.True(Strip(point, 120).SequenceEqual(Strip(filtered, 120)));

        static ReadOnlySpan<byte> Strip(byte[] image, int x)
        {
            return image.AsSpan((20 * 320 + x) * 4, 20 * 4);
        }
    }

    [Theory]
    [InlineData(false, TriangleSampler.LinearLegacyClamp)]
    [InlineData(true, TriangleSampler.LinearWrap)]
    public void BattleDrawUsesTheAllocationTransformOrTheLatePrimaryBinding(bool rebind, TriangleSampler expectedSampler)
    {
        NativeBattlePrimitiveFrame frame = CreateFrame();
        frame = frame with { LastCommands = [frame.LastCommands[1]] };
        NativeBattleEffectTextureState textures = CreateTextures();
        TriangleCapture capture = new();
        PixelImage atlas = new(8, 8);
        NativeBattleSamplerBinding binding = NativeBattleSamplerBinding.ForVram(NativeBattleSamplerAllocation.BattleAtlas, 0x0B, 13, true) with
        {
            LowHalfSize = rebind ? 999u : 1000u,
            PrimaryHandlePresent = true
        };
        AtlasSource source = new(new(atlas, binding, 0.5f, 0.5f, 0.25f, 0.25f));

        BattleRenderer renderer = new(320, 216) { TextureFiltering = true, TriangleRenderer = capture };
        renderer.RenderNativePrimitiveFrame(frame, textures, effectTextureSource: source);

        Assert.Equal(2, capture.Materials.Count);
        Assert.All(capture.Materials, material => Assert.Equal(expectedSampler, material.Sampler));
        if (rebind)
        {
            Assert.NotSame(atlas, capture.Materials[0].Texture);
            Assert.Equal(Vector2.Zero, capture.FirstUv[0]);
        }
        else
        {
            Assert.Same(atlas, capture.Materials[0].Texture);
            Assert.Equal(new Vector2(0.25f), capture.FirstUv[0]);
        }
    }

    private static NativeBattlePrimitiveFrame CreateFrame()
    {
        NativeBattlePcTextureWindowCache cache = NativeBattlePcTextureWindowCache.Reset4647A0(null).Preprocess462F90(0, Clut).Prepare464BD0().Cache;
        NativeBattlePrimitiveDrawMode mode = new(0)
        {
            TextureWindowBits = 0,
            TextureSelection = cache.Resolve465CE0(0, Clut, 0).Selection,
            SpriteFilter = new(0, uint.MaxValue),
            NormalViewport = new(1, 1, 0.125f, 0.125f, 0, -0.5f, -0.5f),
            ViewportInputs = new(320, 216, 0, 0)
        };
        NativeBattleLogicalCommand clear = new(new("sprite", 0, 0), 1, 0x66, [0x66808080, Point(80, 10), (uint)Clut << 16, Point(8, 8)], 1, [], null) { OrderingBucket = 50 };
        return new(NativeBattleLogicalOrdering.Clear(), [Quad(10, 0x2C, 1, mode), Quad(40, 0x2E, 2, mode), new(clear, mode with { TexturePage = 0x20 }, 2), Quad(120, 0x2E, 2, mode)], [])
        {
            LastDescriptorPerspective = false,
            LastDepthState = NativeBattlePrimitiveDepthState.FromColdProcess(),
            LastColorState = NativeBattlePrimitiveColorState.FromColdProcess()
        };
    }

    private static NativeBattleLogicalResolvedCommand Quad(int x, byte opcode, byte pass, NativeBattlePrimitiveDrawMode mode)
    {
        NativeBattleLogicalCommand command = new(new("quad", 0, x * 4), 1, opcode, [(uint)opcode << 24 | 0x808080, Point(x, 10), (uint)Clut << 16, Point(x + 20, 10), 7, Point(x, 30), 7 << 8, Point(x + 20, 30), 7 << 8 | 7], 1, [], null) { OrderingBucket = 50 };
        return new(command, mode, pass);
    }

    private static uint Point(int x, int y)
    {
        return (ushort)x | unchecked((uint)y << 16);
    }

    private static NativeBattleEffectTextureState CreateTextures()
    {
        byte[] palette = new byte[32];
        BinaryPrimitives.WriteUInt16LittleEndian(palette.AsSpan(2), 0x001F);
        BinaryPrimitives.WriteUInt16LittleEndian(palette.AsSpan(4), 0x7C00);
        return NativeBattleEffectTextureState.FromColdProcess()
            .Upload45BD30(0, 0, 2, 8, Enumerable.Repeat((byte)0x21, 32).ToArray())
            .Upload45BD30(0, 256, 16, 1, palette);
    }

    private sealed class TriangleCapture : ITriangleRenderer
    {
        public List<TriangleMaterial> Materials { get; } = [];
        public List<Vector2> FirstUv { get; } = [];

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
            Materials.Clear();
            FirstUv.Clear();
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            Materials.Add(material);
            FirstUv.Add(a.Uv);
        }

        public void End()
        {
        }
    }

    private sealed class AtlasSource(NativeBattleSamplerTexture texture) : INativeBattleEffectTextureSource
    {
        public long Generation => 0;

        public NativeBattleSamplerTexture? TrySelectNativeBinding(NativeBattleEffectTextureState state, ushort page, ushort clut, int u, int v, int width, int height, NativeBattlePcTextureWindowPixels? retainedPixels, byte? alternatePaletteShift, NativeBattlePcDirectTextureFormat? directTextureFormat, TexturePrimitiveSample sample)
        {
            return texture;
        }

        public PixelImage Apply(PixelImage original, NativeBattleEffectTextureState state, ushort page, ushort clut, int u, int v, int width, int height, NativeBattlePcTextureWindowPixels? retainedPixels = null, byte? alternatePaletteShift = null, NativeBattlePcDirectTextureFormat? directTextureFormat = null)
        {
            throw new InvalidOperationException("The selected allocation and the late indexed page bypass compositing.");
        }
    }
}
