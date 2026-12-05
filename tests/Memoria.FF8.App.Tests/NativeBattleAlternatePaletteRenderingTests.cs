using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class NativeBattleAlternatePaletteRenderingTests
{
#if !MEMORIA_NATIVE
    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(1, 0, false)]
    [InlineData(0, 8, false)]
    [InlineData(1, 8, false)]
    [InlineData(0, 0, true)]
    [InlineData(1, 0, true)]
    [InlineData(0, 8, true)]
    [InlineData(1, 8, true)]
    public void Point_sampled_device_palette_matches_live_CPU_conversion(byte shift, int msaa, bool compressed)
    {
        using GpuTestDevice device = new();
        VerifyPalette(device.Device, shift, msaa, compressed);
    }
#endif

#if MEMORIA_DX12
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(0, 8)]
    [InlineData(1, 8)]
    public void Direct3D12_point_palette_matches_live_CPU_conversion(byte shift, int msaa)
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("MEMORIA_FF8_GRAPHICS_HOST_TEST") == "1", "Set MEMORIA_FF8_GRAPHICS_HOST_TEST=1 to run this Direct3D 12 graphics host check.");
        using NativePaletteGame game = new(shift, msaa);
        game.Run();
        Assert.True(game.CheckedPalette);
    }

    private sealed class NativePaletteGame : Microsoft.Xna.Framework.Game
    {
        private readonly Microsoft.Xna.Framework.GraphicsDeviceManager manager;
        private readonly byte shift;
        private readonly int msaa;

        internal NativePaletteGame(byte shift, int msaa)
        {
            this.shift = shift;
            this.msaa = msaa;
            manager = new(this) { PreferredBackBufferWidth = 160, PreferredBackBufferHeight = 120, GraphicsProfile = GraphicsProfile.HiDef, SynchronizeWithVerticalRetrace = false };
            IsFixedTimeStep = false;
            InactiveSleepTime = TimeSpan.Zero;
        }

        internal bool CheckedPalette { get; private set; }

        protected override void Draw(Microsoft.Xna.Framework.GameTime gameTime)
        {
            VerifyPalette(GraphicsDevice, shift, msaa, compressed: false);
            GraphicsDevice.Clear(Microsoft.Xna.Framework.Color.Black);
            CheckedPalette = true;
            Exit();
        }
    }
#endif

    private static void VerifyPalette(GraphicsDevice device, byte shift, int msaa, bool compressed)
    {
        using GpuTriangleRenderer gpu = GpuTriangleRenderer.CreateBattleRenderer(device);
        gpu.RequestedMsaaSamples = msaa;
        (PixelImage authored, PixelImage original) = CreateImages(compressed);
        var fixture = Frame(shift);
        using InMemoryResourceSource resources = Source();
        using NativeBattleEffectTextureSource deviceSource = Prepare(resources, authored);
        using NativeBattleEffectTextureSource cpuSource = Prepare(resources, original);
        BattleRenderer hardware = new(137, 103) { TriangleRenderer = gpu };
        BattleRenderer portable = new(137, 103) { TriangleRenderer = new LegacyPaletteBackend(gpu) };

        hardware.RenderNativePrimitiveFrame(fixture.Frame, fixture.Textures, effectTextureSource: deviceSource);
        var direct = GpuTestDevice.Read(gpu.Target);
        long deviceBytes = gpu.FrameTextureUploadBytes;
        portable.RenderNativePrimitiveFrame(fixture.Frame, fixture.Textures, effectTextureSource: cpuSource);
        Assert.Equal(GpuTestDevice.Read(gpu.Target), direct);
        Assert.True(direct.Distinct().Count() > 5);
        if (compressed)
        {
            Assert.False(authored.HasExposedPixels);
            Assert.NotNull(Bc7TextureLevel.Find(authored));
            Assert.True(deviceBytes < gpu.FrameTextureUploadBytes);
        }
        else
        {
            Assert.Equal(4L * authored.Width * authored.Height, deviceBytes);
        }

        hardware.RenderNativePrimitiveFrame(fixture.Frame, fixture.Textures, effectTextureSource: deviceSource);
        Assert.Equal(GpuTestDevice.Read(gpu.Target), direct);
        Assert.Equal(0, gpu.FrameTextureUploadBytes);
    }

    [Fact]
    public void Switching_to_an_unsupported_or_filtering_renderer_resolves_the_converted_image()
    {
        (PixelImage authored, _) = CreateImages(false);
        var fixture = Frame(1);
        using InMemoryResourceSource resources = Source();
        using NativeBattleEffectTextureSource source = Prepare(resources, authored);
        PaletteCapture target = new() { SupportsNativePointAlternatePalette = true };
        BattleRenderer renderer = new(137, 103) { TriangleRenderer = target };

        renderer.RenderNativePrimitiveFrame(fixture.Frame, fixture.Textures, effectTextureSource: source);
        Assert.Same(authored, target.Material.Texture);
        Assert.Equal((byte)1, target.Material.NativeAlternatePaletteShift);
        Assert.Equal(TriangleSampler.PointWrap, target.Material.Sampler);

        target.SupportsNativePointAlternatePalette = false;
        renderer.RenderNativePrimitiveFrame(fixture.Frame, fixture.Textures, effectTextureSource: source);
        Assert.NotSame(authored, target.Material.Texture);
        Assert.Null(target.Material.NativeAlternatePaletteShift);

        target.SupportsNativePointAlternatePalette = true;
        renderer.TextureFiltering = true;
        renderer.RenderNativePrimitiveFrame(fixture.Frame, fixture.Textures, effectTextureSource: source);
        Assert.NotSame(authored, target.Material.Texture);
        Assert.Null(target.Material.NativeAlternatePaletteShift);
    }

    private static (NativeBattlePreparedPrimitiveFrame Frame, NativeBattleEffectTextureState Textures) Frame(byte shift)
    {
        const ushort page = 0x40;
        const ushort clut = 0x4000;
        NativeBattleEffectTextureState textures = NativeBattleEffectTextureState.FromColdProcess();
        NativeBattlePcTextureWindowCache cache = NativeBattlePcTextureWindowCache.Reset4647A0(null).Preprocess462F90(page, clut).Prepare464BD0().Cache;
        NativeBattlePcTextureWindowSelection window = cache.Resolve465CE0(page, clut, 0).Selection;
        NativeBattlePrimitiveDrawMode mode = new(page) { TextureWindowBits = 0, TextureSelection = window, TexturePixelSnapshot = 0 };
        NativeBattleLogicalCommand background = new(new("background", 0, 0), 1, 0x28, [0x28A080F0, 0, 320, 216u << 16, 320u | 216u << 16], 1, [], null) { OrderingBucket = 100 };
        NativeBattleLogicalCommand effect = new(new("effect", 0, 0), 1, 0x2E, [0x2E3060A0, Point(5, 6), (uint)clut << 16, Point(313, 12), (uint)page << 16 | 255, Point(8, 205), 0xFF00, Point(301, 195), 0xFFFF], 1, [], null) { OrderingBucket = 50 };
        NativeBattleLogicalCommand foreground = new(new("foreground", 0, 0), 1, 0x28, [0x28963015, Point(130, 77), Point(178, 77), Point(130, 143), Point(178, 143)], 1, [], null) { OrderingBucket = 30 };
        var frame = new NativeBattlePreparedPrimitiveFrame([new(background, new(0), 1), new(effect, mode, 2), new(foreground, new(0), 1)], [])
        {
            LastDescriptorPerspective = false,
            LastDepthState = NativeBattlePrimitiveDepthState.FromColdProcess(),
            LastColorState = NativeBattlePrimitiveColorState.FromColdProcess() with { AlternatePaletteShift = shift },
            LastTextureSnapshots = [NativeBattlePcTextureWindowPixels.Capture(window.Row, new(0, 0, 256, 256), textures)]
        };
        return (frame, textures);

        static uint Point(int x, int y) => (uint)x | (uint)y << 16;
    }

    private static (PixelImage Authored, PixelImage Original) CreateImages(bool compressed)
    {
        if (compressed)
        {
            return GpuTriangleBlockTextureRenderingTests.CreateBc7Fixture(opaque: false);
        }
        const int size = 16;
        Rgba32[] pixels = new Rgba32[size * size];
        for (int i = 0; i < pixels.Length; i++)
        {
            pixels[i] = new((byte)i, (byte)(i * 13), (byte)(i * 5), (byte)(i % 5 == 0 ? 0 : i));
        }
        return (new(size, size, pixels), new(size, size, pixels.ToArray()));
    }

    private static InMemoryResourceSource Source() => new(new("fixture", GameDataEdition.Remastered, ["demaster-content-upload"]));

    private static NativeBattleEffectTextureSource Prepare(IResourceSource source, PixelImage image)
    {
        ResourceService resources = new(source);
        resources.Prepare(new Replacement(image)).Commit();
        return new(resources);
    }

    private sealed class Replacement(PixelImage image) : ITextureReplacementResolver
    {
        public TextureReplacement? Resolve(TextureBuildContext context) => context.NativeUpload is not null ? new(image, "fixture:alternate", context.LogicalWidth, context.LogicalHeight) : null;
    }

    private sealed class LegacyPaletteBackend(GpuTriangleRenderer gpu) : ITriangleRenderer
    {
        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1) => gpu.Begin(width, height, clearColor, clearDepth);
        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material) => gpu.Draw(a, b, c, material);
        public void End() => gpu.End();
    }

    private sealed class PaletteCapture : ITriangleRenderer
    {
        public bool SupportsNativePointAlternatePalette { get; set; }
        public TriangleMaterial Material { get; private set; }

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            if (material.Texture is not null)
            {
                Material = material;
            }
        }

        public void End()
        {
        }
    }
}
