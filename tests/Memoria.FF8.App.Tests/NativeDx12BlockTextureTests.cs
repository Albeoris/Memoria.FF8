#if MEMORIA_DX12
using System.Buffers.Binary;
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
            CheckStagedBlockRows(gpu);
            const string generated = "generated.dds";
            original = TextureImageDecoder.RetainBc7Levels(file, generated, version)!;
            decoded = TextureImageDecoder.Decode(file, generated);
            DecodedTextureImage alias = TextureImageDecoder.RetainBc7Levels(file, generated, version)!;
            for (int level = 0; level < original.MipLevels.Count; level++)
            {
                PixelImage image = original.MipLevels[level];
                PixelImage reopened = alias.MipLevels[level];
                Color[] expected = CheckBlockPixels(gpu, image, decoded.MipLevels[level]);
                Assert.Equal(expected, GpuBlockTextureFixture.DrawImage(gpu, reopened));
                Assert.Equal(0, gpu.FrameTextureUploadBytes);
                Array.Fill(reopened.Pixels, new Rgba32(0, 255, 0, 255));
                Assert.All(GpuBlockTextureFixture.DrawImage(gpu, reopened), pixel => Assert.Equal(Color.Lime, pixel));
                Assert.Equal((long)reopened.Width * reopened.Height * 4, gpu.FrameTextureUploadBytes);
                Assert.Equal(expected, GpuBlockTextureFixture.DrawImage(gpu, image));
                Assert.Equal(0, gpu.FrameTextureUploadBytes);
            }

            (PixelImage opaque, PixelImage plain) = GpuBlockTextureFixture.CreateBc7Fixture(opaque: true);
            _ = CheckBlockPixels(gpu, opaque, plain);
        }

        private static void CheckStagedBlockRows(GpuTriangleRenderer renderer)
        {
            const int width = 2048;
            const int height = 4096;
            const int transfer = width * height / 2;
            byte[] blocks = new byte[width * height];
            const ulong opaque = 0x40UL | 127UL << 49 | 127UL << 56 | 1UL << 63;
            const ulong red = opaque | 127UL << 7 | 127UL << 14;
            const ulong green = opaque | 127UL << 21 | 127UL << 28;
            for (int offset = 0; offset < blocks.Length; offset += 16)
            {
                BinaryPrimitives.WriteUInt64LittleEndian(blocks.AsSpan(offset), offset < transfer ? red : green);
                blocks[offset + 8] = 1;
            }
            PixelImage image = new Bc7TextureLevel(blocks, width, height, width * 4, blocks.Length, new object(), 0).CreateDeferredImage();
            PixelImage reference = new(16, 16, [.. Enumerable.Repeat(new Rgba32(255, 1, 1, 255), 128), .. Enumerable.Repeat(new Rgba32(1, 255, 1, 255), 128)]);
            Color[] expected = GpuBlockTextureFixture.DrawImage(renderer, reference);
            long cacheBytes = renderer.CachedTextureBytes;

            Assert.False(GpuTriangleRenderer.CanPreloadDx12BlockTexture(image));
            Assert.True(GpuTriangleRenderer.CanPreloadDx12BlockTexture(image, allowMultipleTransfers: true));
            renderer.BeginBattleTexturePreload([image], stageImageCount: 1);
            long uploaded = renderer.FrameTextureUploadBytes;
            renderer.AdvanceBattleTexturePreload();
            Assert.Equal(transfer, renderer.FrameTextureUploadBytes - uploaded);
            Assert.True(renderer.HasBattleStageTexturePreload);
            Assert.False(renderer.ContainsTexture(image));
            Assert.Equal(cacheBytes, renderer.CachedTextureBytes);
            renderer.CancelBattleTexturePreload();
            Assert.False(renderer.HasBattleTexturePreload);
            Assert.False(renderer.ContainsTexture(image));

            renderer.BeginBattleTexturePreload([image], stageImageCount: 1);
            renderer.AdvanceBattleTexturePreload();
            Assert.False(renderer.ContainsTexture(image));
            uploaded = renderer.FrameTextureUploadBytes;
            renderer.AdvanceBattleTexturePreload();
            Assert.Equal(transfer, renderer.FrameTextureUploadBytes - uploaded);
            Assert.False(renderer.HasBattleTexturePreload);
            Assert.True(renderer.ContainsTexture(image));
            Assert.Equal(cacheBytes + blocks.Length, renderer.CachedTextureBytes);
            Assert.Equal(expected, GpuBlockTextureFixture.DrawImage(renderer, image));
            Assert.Equal(0, renderer.FrameTextureUploadBytes);
            Assert.False(image.HasExposedPixels);
        }

        private static Color[] CheckBlockPixels(GpuTriangleRenderer renderer, PixelImage texture, PixelImage decoded)
        {
            int blockBytes = Assert.IsType<Bc7TextureLevel>(Bc7TextureLevel.Find(texture)).Blocks.Length;
            Color[] expected = GpuBlockTextureFixture.DrawImage(renderer, decoded);
            Assert.True(expected.Distinct().Count() > 5);
            Assert.Equal(expected, GpuBlockTextureFixture.DrawImage(renderer, texture));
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
