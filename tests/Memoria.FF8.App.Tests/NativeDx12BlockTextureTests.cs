#if MEMORIA_DX12
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Resources;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class NativeDx12BlockTextureTests
{
    [Fact]
    public void Whole_block_upload_matches_decoded_mips_and_survives_reset()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("MEMORIA_FF8_GRAPHICS_HOST_TEST") == "1", "Set MEMORIA_FF8_GRAPHICS_HOST_TEST=1 to run this Direct3D 12 graphics host check.");
        Assert.SkipUnless(GpuTriangleRenderer.SupportsDx12BlockTextures, "The selected native runtime predates whole BC7 texture uploads.");
        string? fixture = Environment.GetEnvironmentVariable("MEMORIA_FF8_DX12_BC7_FIXTURE");
        using NativeBlockGame game = new(fixture is null ? NativeDx12BattlePreloadProbe.CreateFixture() : File.ReadAllBytes(fixture));
        game.Run();
        Assert.True(game.CheckedReset);
    }

    private sealed class NativeBlockGame : Game
    {
        private readonly GraphicsDeviceManager manager;
        private readonly byte[] file;
        private GpuTriangleRenderer? gpu;
        private DecodedTextureImage? original;
        private DecodedTextureImage? decoded;
        private bool reset;

        internal NativeBlockGame(byte[] file)
        {
            this.file = file;
            manager = new(this) { PreferredBackBufferWidth = 128, PreferredBackBufferHeight = 96, GraphicsProfile = GraphicsProfile.HiDef, SynchronizeWithVerticalRetrace = false };
            IsFixedTimeStep = false;
            InactiveSleepTime = TimeSpan.Zero;
        }

        internal bool CheckedReset { get; private set; }

        protected override void Update(GameTime gameTime)
        {
            if (original is not null && !reset)
            {
                manager.PreferredBackBufferWidth = 160;
                manager.ApplyChanges();
                reset = true;
            }
            base.Update(gameTime);
        }

        protected override void Draw(GameTime gameTime)
        {
            gpu ??= GpuTriangleRenderer.CreateBattleRenderer(GraphicsDevice);
            gpu.RequestedMsaaSamples = 8;
            if (reset)
            {
                Assert.False(gpu.ContainsTexture(original!.Image));
                for (int level = 0; level < original.MipLevels.Count; level++)
                {
                    CheckBlockPixels(gpu, original.MipLevels[level], decoded!.MipLevels[level]);
                }
                GraphicsDevice.Clear(Color.Black);
                CheckedReset = true;
                Exit();
                return;
            }

            object version = new();
            const string generated = "generated.dds";
            original = TextureImageDecoder.RetainBc7Levels(file, generated, version)!;
            decoded = TextureImageDecoder.Decode(file, generated);
            DecodedTextureImage alias = TextureImageDecoder.RetainBc7Levels(file, generated, version)!;
            for (int level = 0; level < original.MipLevels.Count; level++)
            {
                PixelImage image = original.MipLevels[level];
                PixelImage reopened = alias.MipLevels[level];
                Color[] expected = CheckBlockPixels(gpu, image, decoded.MipLevels[level]);
                Assert.Equal(expected, GpuTriangleBlockTextureRenderingTests.DrawImage(gpu, reopened));
                Assert.Equal(0, gpu.FrameTextureUploadBytes);
                Array.Fill(reopened.Pixels, new Rgba32(0, 255, 0, 255));
                Assert.All(GpuTriangleBlockTextureRenderingTests.DrawImage(gpu, reopened), pixel => Assert.Equal(Color.Lime, pixel));
                Assert.Equal((long)reopened.Width * reopened.Height * 4, gpu.FrameTextureUploadBytes);
                Assert.Equal(expected, GpuTriangleBlockTextureRenderingTests.DrawImage(gpu, image));
                Assert.Equal(0, gpu.FrameTextureUploadBytes);
            }

            (PixelImage opaque, PixelImage plain) = GpuTriangleBlockTextureRenderingTests.CreateBc7Fixture(opaque: true);
            _ = CheckBlockPixels(gpu, opaque, plain);
        }

        private static Color[] CheckBlockPixels(GpuTriangleRenderer renderer, PixelImage texture, PixelImage decoded)
        {
            int blockBytes = Assert.IsType<Bc7TextureLevel>(Bc7TextureLevel.Find(texture)).Blocks.Length;
            Color[] expected = GpuTriangleBlockTextureRenderingTests.DrawImage(renderer, decoded);
            Assert.True(expected.Distinct().Count() > 5);
            Assert.Equal(expected, GpuTriangleBlockTextureRenderingTests.DrawImage(renderer, texture));
            Assert.Equal(blockBytes, renderer.FrameTextureUploadBytes);
            Assert.False(texture.HasExposedPixels);
            return expected;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                gpu?.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
#endif
