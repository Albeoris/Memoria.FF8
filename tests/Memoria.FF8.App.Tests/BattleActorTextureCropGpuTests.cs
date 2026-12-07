using System.Buffers.Binary;
using System.Collections.Immutable;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class BattleActorTextureCropGpuTests
{
    private const ushort Page = 0x80;
    private const ushort Clut = 0x4000;
    private const string Actor = "party-0";
    private const int AuthoredDensity = 6;
    private const int NativePageSize = 256;
    private const int CompositeWidth = AuthoredDensity * NativePageSize;

    [Theory]
    [InlineData(16, 17, 30, true)]
    [InlineData(16, 16, 16, false)]
    [InlineData(16, 14, 30, false)]
    [InlineData(0, 0, 0, false)]
    public void Filtered_actor_uses_the_authored_crop_only_with_a_contained_bilinear_footprint(int cropLeft, byte firstU, byte lastU, bool direct)
    {
        using GpuTestDevice device = new();
        using GpuTriangleRenderer optimized = GpuTriangleRenderer.CreateBattleRenderer(device.Device);
        using GpuTriangleRenderer reference = GpuTriangleRenderer.CreateBattleRenderer(device.Device);
        NativeBattleTextureReplacement replacement = Replacement(cropLeft);
        NativeBattlePreparedPresentation frame = Frame(1, 24, firstU, lastU, replacement, translucent: false);

        Color[] expected = Draw(CreateRenderer(reference, 320, 216, allowCrop: false), reference, frame, replacement);
        Color[] actual = Draw(CreateRenderer(optimized, 320, 216, allowCrop: true), optimized, frame, replacement);

        AssertPixelsEqual(expected, actual, 320);
        if (direct)
        {
            Assert.Equal(Color.Black, actual[40 * 320 + 64]);
            Assert.True(actual[140 * 320 + 64].R > 0);
        }
        else
        {
            Assert.Contains(actual, pixel => pixel.B > 0);
        }
        AssertUpload(reference, replacement, direct: false);
        AssertUpload(optimized, replacement, direct);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(4, true)]
    public void Authored_crop_preserves_interpolated_actor_pixels_through_target_resize(int samples, bool translucent)
    {
        using GpuTestDevice device = new(samples);
        using GpuTriangleRenderer optimized = GpuTriangleRenderer.CreateBattleRenderer(device.Device);
        using GpuTriangleRenderer reference = GpuTriangleRenderer.CreateBattleRenderer(device.Device);
        optimized.RequestedMsaaSamples = reference.RequestedMsaaSamples = samples;
        NativeBattleTextureReplacement replacement = Replacement(16);
        NativeBattlePreparedPresentation earlier = Frame(1, 24, 17, 30, replacement, translucent);
        NativeBattlePreparedPresentation later = Frame(2, 88, 17, 30, replacement, translucent);
        Compare(320, 216, firstDraw: true);
        Compare(64, 43, firstDraw: false);

        void Compare(int width, int height, bool firstDraw)
        {
            BattleRenderer oldScene = CreateRenderer(reference, width, height, allowCrop: false);
            BattleRenderer newScene = CreateRenderer(optimized, width, height, allowCrop: true);
            Assert.True(newScene.CanSampleNativePilotInterval(earlier, later), newScene.LastPilotFallbackReason);
            Color[] expected = Draw(oldScene, reference, earlier, replacement, later);
            Color[] actual = Draw(newScene, optimized, earlier, replacement, later);

            AssertPixelsEqual(expected, actual, width);
            Assert.Equal((width, height), (optimized.Target.Width, optimized.Target.Height));
            Assert.Equal(reference.Target.MultiSampleCount, optimized.Target.MultiSampleCount);
            PixelImage positioned = BattlePositionedTexture.TryGetOrCreate(replacement)!;
            Assert.True(optimized.ContainsTexture(positioned));
            Assert.False(reference.ContainsTexture(positioned));
            if (firstDraw)
            {
                AssertUpload(reference, replacement, direct: false);
                AssertUpload(optimized, replacement, direct: true);
            }

            Color[] endpoint = Draw(newScene, optimized, earlier, replacement);
            Assert.False(endpoint.AsSpan().SequenceEqual(actual));
            Color[] repeated = Draw(newScene, optimized, earlier, replacement, later);
            AssertPixelsEqual(actual, repeated, width);
            Assert.Equal(0, optimized.FrameTextureUploadBytes);
        }
    }

    private static BattleRenderer CreateRenderer(GpuTriangleRenderer gpu, int width, int height, bool allowCrop)
    {
        return new(width, height)
        {
            TextureFiltering = true,
            AllowLinearModelCrops = allowCrop,
            TriangleRenderer = gpu
        };
    }

    private static Color[] Draw(BattleRenderer renderer, GpuTriangleRenderer gpu, NativeBattlePreparedPresentation frame, NativeBattleTextureReplacement replacement, NativeBattlePreparedPresentation? later = null)
    {
        if (later is null)
        {
            renderer.RenderNativePrimitiveFrame(frame.Primitives, frame.Textures, replacements: [replacement]);
        }
        else
        {
            renderer.RenderNativePilotPrimitiveFrame(frame, later, 0.5f, replacements: [replacement]);
        }
        return GpuTestDevice.Read(gpu.Target);
    }

    private static NativeBattlePreparedPresentation Frame(long callback, int x, byte firstU, byte lastU, NativeBattleTextureReplacement replacement, bool translucent)
    {
        byte opcode = translucent ? (byte)0x2E : (byte)0x2C;
        byte pass = translucent ? (byte)2 : (byte)1;
        NativeBattlePilotVisualIdentity identity = new(0, 0x502D40, 11, 3, 0);
        NativeBattlePilotVisualGeometry pilot = new(identity, new(x, 32, 100), new(x + 120, 32, 100), new(x, 160, 100), new(x + 120, 160, 100), 4, true) { ScreenSpace = true };
        uint[] words = [(uint)opcode << 24 | 0x808080, Point(x, 32), (uint)Clut << 16 | Uv(firstU, 17), Point(x + 120, 32), (uint)Page << 16 | Uv(lastU, 17), Point(x, 160), Uv(firstU, 22), Point(x + 120, 160), Uv(lastU, 22)];
        NativeBattleLogicalCommand command = new(new("actor", 0, 0), 1, opcode, words.ToImmutableArray(), 1, [], null)
        {
            OrderingBucket = 50,
            Pilot = pilot,
            PresentationActorId = Actor,
            ModelTextureOwner = new(Actor)
        };
        byte[] allWords = new byte[NativePageSize * NativePageSize];
        Array.Fill(allWords, (byte)1);
        NativeBattleEffectTextureState actorTextures = NativeBattleEffectTextureState.FromColdProcess().Upload45BD30(0, 0, 128, NativePageSize, allWords).Upload45BD30(0, 256, 256, 1, replacement.PaletteWords.AsSpan());
        NativeBattlePcTextureWindowCache cache = NativeBattlePcTextureWindowCache.Reset4647A0(null).Preprocess462F90(Page, Clut).Prepare464BD0().Cache;
        var binding = cache.Resolve465CE0(Page, Clut, 0);
        NativeBattlePcTextureWindowPixels snapshot = NativeBattlePcTextureWindowPixels.Capture(binding.Selection.Row, new(0, 0, NativePageSize, NativePageSize), actorTextures);
        NativeBattleEffectTextureState textures = NativeBattleEffectTextureState.FromColdProcess().WithPresentationTexture(Actor, new(actorTextures, binding.Cache));
        NativeBattlePrimitiveDrawMode mode = new(Page) { TextureWindowBits = 0, TextureSelection = binding.Selection, TexturePixelSnapshot = 0 };
        NativeBattlePreparedPrimitiveFrame primitives = new([new(command, mode, pass)], [])
        {
            LastDescriptorPerspective = false,
            LastDepthState = NativeBattlePrimitiveDepthState.FromColdProcess(),
            LastColorState = NativeBattlePrimitiveColorState.FromColdProcess(),
            LastTextureSnapshots = [snapshot]
        };
        NativeBattleCameraPose camera = new(new(0, 0, 0), new(0, 0, 100), 100, 0);
        return new(callback, callback, callback, false, primitives, textures, null, null, camera, [], null, null, [], null)
        {
            SceneMotion = true,
            PilotCamera = camera,
            PilotProjection = new(NativeBattleCuragaMatrices.Identity8DD770(), 100, 160, 108)
        };
    }

    private static NativeBattleTextureReplacement Replacement(int x)
    {
        PixelImage image = new(16 * AuthoredDensity, 8 * AuthoredDensity);
        for (int row = 0; row < image.Height; row++)
        {
            for (int column = 0; column < image.Width; column++)
            {
                byte alpha = row < image.Height / 2 ? (byte)0 : (byte)255;
                image[column, row] = new((byte)(160 + column / 4), (byte)(48 + row / 2), 0, alpha);
            }
        }
        byte[] palette = new byte[512];
        BinaryPrimitives.WriteUInt16LittleEndian(palette.AsSpan(2), 0x7C00);
        return new(Page, Clut, x, 16, 16, 8, image, 8, [.. Enumerable.Repeat((byte)1, 128)], palette.ToImmutableArray()) { ActorId = Actor };
    }

    private static void AssertUpload(GpuTriangleRenderer gpu, NativeBattleTextureReplacement replacement, bool direct)
    {
        PixelImage positioned = BattlePositionedTexture.TryGetOrCreate(replacement)!;
        Assert.Equal(direct, gpu.ContainsTexture(positioned));
        Assert.Equal(4L * (direct ? replacement.Image.Width * replacement.Image.Height : CompositeWidth * CompositeWidth), gpu.FrameTextureUploadBytes);
        Assert.Equal(4L * CompositeWidth * CompositeWidth, gpu.CachedTextureBytes);
        Assert.False(positioned.HasExposedPixels);
    }

    private static void AssertPixelsEqual(Color[] expected, Color[] actual, int width)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int pixel = 0; pixel < expected.Length; pixel++)
        {
            if (expected[pixel] != actual[pixel])
            {
                Assert.Fail($"Pixel ({pixel % width}, {pixel / width}) expected {expected[pixel]}, actual {actual[pixel]}.");
            }
        }
    }

    private static uint Point(int x, int y) => (ushort)x | unchecked((uint)y << 16);

    private static uint Uv(byte u, byte v) => u | ((uint)v << 8);
}
