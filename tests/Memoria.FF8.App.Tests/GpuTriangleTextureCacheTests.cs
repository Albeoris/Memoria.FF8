using System.Buffers.Binary;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Rendering;
using Memoria.FF8.Resources;
using Microsoft.Xna.Framework.Graphics;
using Color = Microsoft.Xna.Framework.Color;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class GpuTriangleTextureCacheTests
{
#if MEMORIA_DX12
    private static int LevelBytes => GpuTriangleRenderer.SupportsDx12BlockTextures ? 64 : 256;
#else
    private const int LevelBytes = 256;
#endif

    [Fact]
    public void AuthoredMipmapsValidateTheEntireChainBeforePublication()
    {
        PixelImage image = new(7, 2);
        Assert.Throws<ArgumentException>(() => TextureMipmaps.Attach(image, [new(3, 1)]));
        Assert.Throws<ArgumentException>(() => TextureMipmaps.Attach(image, [new(4, 1), new(1, 1)]));
        Assert.Empty(TextureMipmaps.Get(image));
        TextureMipmaps.Attach(image, [new(3, 1), new(1, 1)]);
        Assert.Equal(72, TextureMipmaps.RgbaBytes(image));
    }

    [Theory]
    [InlineData("draw")]
    [InlineData("battle")]
    [InlineData("field")]
    [InlineData("publication")]
    public void AuthoredMipmapsSurviveUploadAndUseTheSelectedFilter(string path)
    {
        using GpuTestDevice device = new();
        using GpuTriangleRenderer renderer = new(device.Device, 2, 88);
        PixelImage image = new(4, 4);
        PixelImage green = new(2, 2);
        Array.Fill(image.Pixels, new Rgba32(255, 0, 0, 255));
        Array.Fill(green.Pixels, new Rgba32(0, 255, 0, 255));
        TextureMipmaps.Attach(image, [green, Image(0, 0, 255)]);
        switch (path)
        {
            case "battle":
                renderer.BeginBattleTexturePreload([image]);
                renderer.AdvanceBattleTexturePreload();
                break;
            case "field":
                renderer.BeginFieldBackgroundPreload([image]);
                Assert.Equal(84, renderer.AdvanceFieldBackgroundPreload());
                break;
            case "publication":
                using (TexturePublication publication = renderer.PrepareTexturePublication([image]))
                {
                    publication.Commit();
                }
                break;
        }

        TriangleMaterial material = new(image, Sampler: TriangleSampler.BilinearWrap);
        DrawScaled(renderer, material, 1);
        Assert.Equal(path == "draw" ? 84 : 0, renderer.FrameTextureUploadBytes);
        Assert.Equal(84, renderer.CachedTextureBytes);
        Assert.All(GpuTestDevice.Read(renderer.Target), color => Assert.Equal(Color.Red, color));
        DrawScaled(renderer, material, 2.5f);
        Assert.All(GpuTestDevice.Read(renderer.Target), color => Assert.Equal(Color.Lime, color));
        DrawScaled(renderer, material with { Sampler = TriangleSampler.LinearWrap }, 2.5f);
        Assert.All(GpuTestDevice.Read(renderer.Target), color =>
        {
            Assert.Equal(0, color.R);
            Assert.InRange(color.B, 52, 110);
            Assert.InRange(color.G + color.B, 254, 256);
        });
        DrawScaled(renderer, material with { Sampler = TriangleSampler.BilinearClamp }, 4);
        Assert.All(GpuTestDevice.Read(renderer.Target), color => Assert.Equal(Color.Blue, color));
        TriangleDetail detail = new(image, new Vector2(2.5f), Vector2.Zero, 1, 1, 1) { Sampler = TriangleSampler.BilinearWrap };
        DrawScaled(renderer, new TriangleMaterial(Image(255, 255, 255)) { Detail = detail }, 1);
        Assert.All(GpuTestDevice.Read(renderer.Target), color => Assert.Equal(Color.Lime, color));
        Assert.Equal(88, renderer.CachedTextureBytes);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FullSizeBaseLevelKeepsTheTexturePrivateUntilItsMipTailFits(bool field)
    {
        using GpuTestDevice device = new();
        using GpuTriangleRenderer renderer = new(device.Device);
        PixelImage image = new(1024, 1024);
        PixelImage[] levels = Enumerable.Range(1, 10).Select(i => new PixelImage(1024 >> i, 1024 >> i)).ToArray();
        levels[^1].Pixels[0] = new Rgba32(0, 0, 255, 255);
        TextureMipmaps.Attach(image, levels);
        long bytes = TextureMipmaps.RgbaBytes(image);
        if (field)
        {
            renderer.BeginFieldBackgroundPreload([image]);
            Assert.Equal(4 * 1024 * 1024, renderer.AdvanceFieldBackgroundPreload());
            Assert.False(renderer.ContainsTexture(image));
            Assert.Equal(bytes - 4 * 1024 * 1024, renderer.AdvanceFieldBackgroundPreload());
        }
        else
        {
            renderer.BeginBattleTexturePreload([image]);
            renderer.AdvanceBattleTexturePreload();
            Assert.False(renderer.ContainsTexture(image));
            renderer.AdvanceBattleTexturePreload();
        }
        Assert.True(renderer.ContainsTexture(image));
        Assert.Equal(bytes, renderer.CachedTextureBytes);
        DrawScaled(renderer, new TriangleMaterial(image, Sampler: TriangleSampler.BilinearWrap), 4);
        Assert.Equal(0, renderer.FrameTextureUploads);
        Assert.All(GpuTestDevice.Read(renderer.Target), color => Assert.Equal(Color.Blue, color));
    }

    private static void DrawScaled(GpuTriangleRenderer renderer, TriangleMaterial material, float texelsPerPixel)
    {
        renderer.Begin(16, 16, new Vector4(0, 0, 0, 1));
        TriangleVertex a = new(Vector2.Zero, 0.5f, 1, Vector2.Zero, Vector4.One);
        TriangleVertex b = new(new(32, 0), 0.5f, 1, new(8 * texelsPerPixel, 0), Vector4.One);
        TriangleVertex c = new(new(0, 32), 0.5f, 1, new(0, 8 * texelsPerPixel), Vector4.One);
        renderer.Draw(a, b, c, material);
        renderer.End();
    }

    [Fact]
    public void BattleBlockTextureSurvivesItsCpuImageAndRespectsMipVersionAndWritableAccess()
    {
        using GpuTestDevice device = new();
        using GpuTriangleRenderer renderer = GpuTriangleRenderer.CreateBattleRenderer(device.Device);
        object fileVersion = new();
        WeakReference<PixelImage> old = RenderVersion(renderer, fileVersion);
        Frame(renderer);
        CollectImages();
        Assert.False(IsAlive(old));

        DecodedTextureImage rebuilt = VersionedBc7(fileVersion);
        Assert.True(renderer.ContainsTexture(rebuilt.Image));
        renderer.BeginBattleTexturePreload([rebuilt.Image]);
        renderer.AdvanceBattleTexturePreload();
        Assert.False(renderer.HasBattleTexturePreload);
        Assert.Equal(0, renderer.FrameTextureUploads);
        Frame(renderer, new TriangleMaterial(rebuilt.Image));
        Assert.Equal(0, renderer.FrameTextureUploads);

        Frame(renderer, new TriangleMaterial(rebuilt.MipLevels[1]));
        Assert.Equal(LevelBytes / 4, renderer.FrameTextureUploadBytes);
        Frame(renderer, new TriangleMaterial(VersionedBc7(new object()).Image));
        Assert.Equal(LevelBytes, renderer.FrameTextureUploadBytes);

        Array.Fill(rebuilt.Image.Pixels, new Rgba32(0, 255, 0));
        Assert.False(renderer.ContainsTexture(rebuilt.Image));
        Frame(renderer, new TriangleMaterial(rebuilt.Image));
        Assert.Equal(256, renderer.FrameTextureUploadBytes);
        Assert.All(GpuTestDevice.Read(renderer.Target), color => Assert.Equal(Color.Lime, color));
        Frame(renderer, new TriangleMaterial(VersionedBc7(fileVersion).Image));
        Assert.Equal(0, renderer.FrameTextureUploads);
    }

    [Fact]
    public void ImmutableBlocksShareExistingBattleTextureBoundsWithMutableTextures()
    {
        using GpuTestDevice device = new();
        using GpuTriangleRenderer renderer = new(device.Device, 4, 16 * LevelBytes, retainVersionedBlocks: true);
        PixelImage[] blocks = [VersionedBc7(new object()).Image, VersionedBc7(new object()).Image, VersionedBc7(new object()).Image, VersionedBc7(new object()).Image];
        foreach (PixelImage block in blocks[..3])
        {
            Frame(renderer, new TriangleMaterial(block));
            Assert.Equal(LevelBytes, renderer.FrameTextureUploadBytes);
        }

        PixelImage old = Image(255, 0, 0);
        PixelImage recent = Image(0, 255, 0);
        Frame(renderer, new TriangleMaterial(old));
        Frame(renderer, new TriangleMaterial(recent));
        Assert.False(renderer.ContainsTexture(old));
        Assert.All(blocks[..3], block => Assert.True(renderer.ContainsTexture(block)));
        Frame(renderer, new TriangleMaterial(blocks[3]));
        Assert.False(renderer.ContainsTexture(blocks[0]));
        Assert.True(renderer.ContainsTexture(recent));
        Assert.Equal(3 * LevelBytes + 4, renderer.CachedTextureBytes);
    }

    [Fact]
    public void BlockBytePressureKeepsRoomForOrdinaryBattleTextures()
    {
        using GpuTestDevice device = new();
        using GpuTriangleRenderer renderer = new(device.Device, 8, 2 * LevelBytes, retainVersionedBlocks: true);
        PixelImage first = VersionedBc7(new object()).Image;
        PixelImage second = VersionedBc7(new object()).Image;
        PixelImage ordinary = new(4, 2);
        Frame(renderer, new TriangleMaterial(first));
        Frame(renderer, new TriangleMaterial(ordinary));
        Frame(renderer, new TriangleMaterial(second));
        Assert.False(renderer.ContainsTexture(first));
        Assert.True(renderer.ContainsTexture(ordinary));
        Assert.True(renderer.ContainsTexture(second));
        Assert.Equal(LevelBytes + 32, renderer.CachedTextureBytes);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<PixelImage> RenderVersion(GpuTriangleRenderer renderer, object fileVersion)
    {
        PixelImage image = VersionedBc7(fileVersion).Image;
        Frame(renderer, new TriangleMaterial(image));
        Assert.Equal(LevelBytes, renderer.FrameTextureUploadBytes);
        Assert.False(image.HasExposedPixels);
        return new(image);
    }

    private static DecodedTextureImage VersionedBc7(object fileVersion)
    {
        byte[] bytes = new byte[148 + 64 + 16];
        foreach ((int offset, uint value) in new (int, uint)[] { (0, 0x20534444), (4, 124), (12, 8), (16, 8), (28, 2), (76, 32), (80, 4), (84, 0x30315844), (128, 99), (132, 3), (140, 1) })
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), value);
        }
        for (int offset = 148; offset < bytes.Length; offset += 16)
        {
            bytes[offset] = 0x40;
        }
        return Assert.IsType<DecodedTextureImage>(TextureImageDecoder.RetainBc7Levels(bytes, "versioned.dds", fileVersion));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BattlePreloadPublishesOnlyCompleteImages(bool finishPreload)
    {
        using GpuTestDevice device = new();
        using GpuTriangleRenderer renderer = GpuTriangleRenderer.CreateBattleRenderer(device.Device);
        PixelImage image = new(1024, 1025);
        Array.Fill(image.Pixels, new Rgba32(12, 34, 56, 255));
        renderer.BeginBattleTexturePreload([image]);
        renderer.AdvanceBattleTexturePreload();
        Assert.True(renderer.HasBattleTexturePreload);
        Assert.False(renderer.ContainsTexture(image));
        Assert.Equal(4 * 1024 * 1024, renderer.FrameTextureUploadBytes);

        if (finishPreload)
        {
            renderer.AdvanceBattleTexturePreload();
            Assert.True(renderer.ContainsTexture(image));
        }
        else
        {
            renderer.CancelBattleTexturePreload();
            Assert.False(renderer.ContainsTexture(image));
        }

        Assert.False(renderer.HasBattleTexturePreload);
        Frame(renderer, new TriangleMaterial(image));
        Assert.Equal(finishPreload ? 0 : 1, renderer.FrameTextureUploads);
        Assert.All(GpuTestDevice.Read(renderer.Target), color => Assert.Equal(new Color(12, 34, 56), color));
    }

    [Fact]
    public void DeadCpuImagesLeaveUnboundGpuStorageWithinTheCacheBudget()
    {
        using GpuTestDevice device = new();
        AssertDeadCpuImageStorage(device.Device);
    }

    internal static void AssertDeadCpuImageStorage(GraphicsDevice device)
    {
        using GpuTriangleRenderer renderer = new(device);
        (WeakReference<PixelImage> image, Texture2D texture) = RenderTemporaryImage(renderer);
        CollectImages();
        Assert.False(IsAlive(image));
        Assert.False(texture.IsDisposed);

        Frame(renderer, new TriangleMaterial(null));
        Assert.False(texture.IsDisposed);
        Assert.Null(device.Textures[0]);
        Assert.Equal(4L, (long)typeof(GpuTriangleRenderer).GetField("cachedTextureBytes", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(renderer)!);
        Frame(renderer, new TriangleMaterial(null));
        Assert.All(GpuTestDevice.Read(renderer.Target), pixel => Assert.Equal(Color.White, pixel));
    }

    [Fact]
    public void SameSizedOrphanStorageIsFullyUploadedBeforeReuse()
    {
        using GpuTestDevice device = new();
        AssertSameSizedStorageReuse(device.Device);
    }

    internal static void AssertSameSizedStorageReuse(GraphicsDevice device)
    {
        using GpuTriangleRenderer renderer = new(device);
        (WeakReference<PixelImage> image, Texture2D texture) = RenderTemporaryImage(renderer);
        CollectImages();
        Assert.False(IsAlive(image));
        Frame(renderer);
        PixelImage replacement = Image(0, 255, 0);
        Frame(renderer, new TriangleMaterial(replacement));
        Assert.Same(texture, LastTexture(renderer));
        Assert.False(texture.IsDisposed);
        Assert.Equal(1, renderer.FrameTextureUploads);
        Assert.All(GpuTestDevice.Read(renderer.Target), pixel => Assert.Equal(Color.Lime, pixel));
        Frame(renderer, new TriangleMaterial(replacement));
        Assert.Equal(0, renderer.FrameTextureUploads);
        renderer.InvalidateTexture(replacement);
        Assert.True(texture.IsDisposed);
        Assert.Null(device.Textures[0]);
        GC.KeepAlive(replacement);
    }

    [Fact]
    public void EqualByteSizeWithDifferentDimensionsDoesNotReuseOrphanStorage()
    {
        using GpuTestDevice device = new();
        AssertDimensionMismatch(device.Device);
    }

    internal static void AssertDimensionMismatch(GraphicsDevice device)
    {
        using GpuTriangleRenderer renderer = new(device);
        (WeakReference<PixelImage> image, Texture2D texture) = RenderTemporaryImage(renderer, 2, 1);
        CollectImages();
        Assert.False(IsAlive(image));
        Frame(renderer);
        PixelImage replacement = new(1, 2, [new Rgba32(0, 0, 255, 255), new Rgba32(0, 0, 255, 255)]);
        Frame(renderer, new TriangleMaterial(replacement));
        Assert.NotSame(texture, LastTexture(renderer));
        Assert.False(texture.IsDisposed);
        Assert.Equal(1, renderer.FrameTextureUploads);
        Assert.All(GpuTestDevice.Read(renderer.Target), pixel => Assert.Equal(Color.Blue, pixel));
        GC.KeepAlive(replacement);
    }

    [Theory]
    [InlineData(2, 1024)]
    [InlineData(8, 12)]
    public void OrphanStorageIsEvictedBeforeAnOlderLiveImageWhenBudgetsRequireSpace(int entries, long bytes)
    {
        using GpuTestDevice device = new();
        AssertOrphanFirstEviction(device.Device, entries, bytes);
    }

    internal static void AssertOrphanFirstEviction(GraphicsDevice device, int entries, long bytes)
    {
        using GpuTriangleRenderer renderer = new(device, entries, bytes);
        PixelImage live = Image(0, 255, 0);
        Frame(renderer, new TriangleMaterial(live));
        Texture2D liveTexture = LastTexture(renderer);
        (WeakReference<PixelImage> image, Texture2D orphan) = RenderTemporaryImage(renderer, 2, 1);
        CollectImages();
        Assert.False(IsAlive(image));
        Frame(renderer);
        PixelImage replacement = new(1, 2, [new Rgba32(0, 0, 255, 255), new Rgba32(0, 0, 255, 255)]);
        Frame(renderer, new TriangleMaterial(replacement));
        Assert.True(orphan.IsDisposed);
        Assert.False(liveTexture.IsDisposed);
        Frame(renderer, new TriangleMaterial(live));
        Assert.Equal(0, renderer.FrameTextureUploads);
        Assert.All(GpuTestDevice.Read(renderer.Target), pixel => Assert.Equal(Color.Lime, pixel));
        GC.KeepAlive(live);
        GC.KeepAlive(replacement);
    }

    [Fact]
    public void LiveCpuImagesSurviveEmptyFramesAndHitsKeepTheSameLruNode()
    {
        using GpuTestDevice device = new();
        using GpuTriangleRenderer renderer = new(device.Device);
        PixelImage image = Image(255, 0, 0);
        Frame(renderer, new TriangleMaterial(image));
        object lru = typeof(GpuTriangleRenderer).GetField("recentTextures", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(renderer)!;
        object node = lru.GetType().GetProperty("First")!.GetValue(lru)!;
        Frame(renderer);
        CollectImages();
        Frame(renderer);
        Frame(renderer, new TriangleMaterial(image));
        Assert.Equal(0, renderer.FrameTextureUploads);
        Assert.Same(node, lru.GetType().GetProperty("First")!.GetValue(lru));
        GC.KeepAlive(image);
    }

    [Fact]
    public void QueuedMaterialKeepsItsImageAliveThroughPublicationAndReleasesItAfterTheNextFrame()
    {
        using GpuTestDevice device = new();
        using GpuTriangleRenderer renderer = new(device.Device);
        renderer.Begin(16, 16, new Vector4(0, 0, 0, 1));
        WeakReference<PixelImage> image = QueueTemporaryImage(renderer);
        CollectImages();
        Assert.True(IsAlive(image));
        renderer.End();
        Assert.Equal(1, renderer.FrameTextureUploads);
        Assert.All(GpuTestDevice.Read(renderer.Target), pixel => Assert.Equal(Color.Red, pixel));
        Assert.True(IsAlive(image));
        Frame(renderer);
        CollectImages();
        Assert.False(IsAlive(image));
    }

    [Fact]
    public void BattleExitReleasesLastPresentedImagesWithoutWaitingForAnotherFrame()
    {
        using GpuTestDevice device = new();
        using GpuTriangleRenderer renderer = new(device.Device);
        PixelImage shared = Image(0, 0, 255);
        Frame(renderer, new TriangleMaterial(shared));
        renderer.Begin(16, 16, Vector4.One);
        WeakReference<PixelImage> image = QueueTemporaryImage(renderer);
        renderer.End();
        CollectImages();
        Assert.True(IsAlive(image));
        renderer.ReleaseBattleContent();
        CollectImages();
        Assert.False(IsAlive(image));
        Frame(renderer, new TriangleMaterial(shared));
        Assert.Equal(0, renderer.FrameTextureUploads);
    }

    [Fact]
    public void DisposeReleasesGpuEntriesWhoseCpuKeysHaveAlreadyDied()
    {
        using GpuTestDevice device = new();
        GpuTriangleRenderer renderer = new(device.Device);
        Texture2D texture;
        try
        {
            (WeakReference<PixelImage> image, Texture2D captured) = RenderTemporaryImage(renderer);
            texture = captured;
            CollectImages();
            Assert.False(IsAlive(image));
            Assert.False(texture.IsDisposed);
        }
        finally
        {
            renderer.Dispose();
        }
        Assert.True(texture.IsDisposed);
    }

    [Theory]
    [InlineData(2, 1024)]
    [InlineData(8, 8)]
    public void IntermittentImagesSurviveEmptyFramesAndHitsPromoteBeforeEntryOrByteEviction(int entries, long bytes)
    {
        using GpuTestDevice device = new();
        using GpuTriangleRenderer renderer = new(device.Device, entries, bytes);
        PixelImage first = Image(255, 0, 0);
        PixelImage second = Image(0, 255, 0);
        PixelImage third = Image(0, 0, 255);

        Frame(renderer, new TriangleMaterial(first), new(second));
        Assert.Equal(2, renderer.FrameTextureUploads);
        Frame(renderer, new TriangleMaterial(first));
        Assert.Equal(0, renderer.FrameTextureUploads);
        Frame(renderer);
        Frame(renderer, new TriangleMaterial(third));
        Assert.Equal(1, renderer.FrameTextureUploads);
        Frame(renderer, new TriangleMaterial(first));
        Assert.Equal(0, renderer.FrameTextureUploads);
        Frame(renderer, new TriangleMaterial(second));
        Assert.Equal(1, renderer.FrameTextureUploads);
    }

    [Fact]
    public void OversizedImageRendersBetweenCachedBatchesWithoutRetentionOrEvictingTheCachedImage()
    {
        using GpuTestDevice device = new();
        using GpuTriangleRenderer renderer = new(device.Device, 2, 4);
        PixelImage cached = Image(255, 0, 0);
        PixelImage oversized = new(2, 1, [new Rgba32(0, 0, 255, 255), new Rgba32(0, 0, 255, 255)]);

        Frame(renderer, new TriangleMaterial(cached), new(oversized), new(cached));
        Assert.Equal(2, renderer.FrameTextureUploads);
        Assert.All(GpuTestDevice.Read(renderer.Target), pixel => Assert.Equal(Color.Red, pixel));
        Frame(renderer, new TriangleMaterial(oversized));
        Assert.Equal(1, renderer.FrameTextureUploads);
        Assert.All(GpuTestDevice.Read(renderer.Target), pixel => Assert.Equal(Color.Blue, pixel));
        Frame(renderer, new TriangleMaterial(oversized), new(null));
        Assert.Equal(1, renderer.FrameTextureUploads);
        Assert.All(GpuTestDevice.Read(renderer.Target), pixel => Assert.Equal(Color.White, pixel));
        Frame(renderer, new TriangleMaterial(cached));
        Assert.Equal(0, renderer.FrameTextureUploads);
    }

    [Fact]
    public void AbortingAnOversizedMaterialReleasesOnlyItsBindingsAndRestoresTheCaller()
    {
        using GpuTestDevice device = new();
        using RenderTarget2D outer = device.CreateTarget(12, 10);
        device.Device.SetRenderTarget(outer);
        using GpuTriangleRenderer renderer = new(device.Device, 2, 4);
        PixelImage oversized = new(2, 1, [new Rgba32(255, 0, 0, 255), new Rgba32(255, 0, 0, 255)]);
        renderer.Begin(16, 16, Vector4.One);

        // Exercise interruption after material allocation, before batch submission.
        typeof(GpuTriangleRenderer).GetMethod("ApplyMaterial", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(renderer, [new TriangleMaterial(oversized)]);
        Texture2D texture = Assert.IsType<Texture2D>(typeof(GpuTriangleRenderer).GetField("transientTexture", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(renderer));
        device.Device.Textures[0] = texture;
        Assert.False(texture.IsDisposed);
        renderer.Abort();
        Assert.True(texture.IsDisposed);
        Assert.Null(device.Device.Textures[0]);
        Assert.Same(outer, device.Device.GetRenderTargets()[0].RenderTarget);
        renderer.Abort();
        Assert.True(texture.IsDisposed);

        Frame(renderer, new TriangleMaterial(null));
        Assert.Same(outer, device.Device.GetRenderTargets()[0].RenderTarget);
        Assert.All(GpuTestDevice.Read(renderer.Target), pixel => Assert.Equal(Color.White, pixel));
    }

    [Fact]
    public void DynamicImageRefreshesOncePerFrameAcrossBatchesAndExplicitInvalidationReleasesItsEntry()
    {
        using GpuTestDevice device = new();
        using GpuTriangleRenderer renderer = new(device.Device, 2, 8);
        PixelImage image = Image(255, 0, 0);
        Frame(renderer, new TriangleMaterial(image));
        image.Pixels[0] = new(0, 255, 0, 255);
        TriangleMaterial dynamicMaterial = new(image) { DynamicTexture = true };
        Frame(renderer, dynamicMaterial, dynamicMaterial with { AlphaMultiplier = 0.5f }, dynamicMaterial);
        Assert.Equal(1, renderer.FrameTextureUploads);
        Frame(renderer, dynamicMaterial);
        Assert.Equal(1, renderer.FrameTextureUploads);
        Assert.All(GpuTestDevice.Read(renderer.Target), pixel => Assert.Equal(Color.Lime, pixel));

        renderer.InvalidateTexture(image);
        Frame(renderer, new TriangleMaterial(image));
        Assert.Equal(1, renderer.FrameTextureUploads);
        Frame(renderer, new TriangleMaterial(image));
        Assert.Equal(0, renderer.FrameTextureUploads);
    }

    private static PixelImage Image(byte red, byte green, byte blue) => new(1, 1, [new Rgba32(red, green, blue, 255)]);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference<PixelImage> Image, Texture2D Texture) RenderTemporaryImage(GpuTriangleRenderer renderer, int width = 1, int height = 1)
    {
        PixelImage image = new(width, height, Enumerable.Repeat(new Rgba32(255, 0, 0, 255), width * height).ToArray());
        Frame(renderer, new TriangleMaterial(image) { DynamicTexture = true });
        Texture2D texture = LastTexture(renderer);
        // The texture inspector owns the last frame's displayed images until the next frame begins.
        Frame(renderer);
        GC.KeepAlive(image);
        return (new(image), texture);
    }

    private static Texture2D LastTexture(GpuTriangleRenderer renderer)
    {
        object recent = typeof(GpuTriangleRenderer).GetField("recentTextures", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(renderer)!;
        object last = recent.GetType().GetProperty("Last")!.GetValue(recent)!;
        object entry = last.GetType().GetProperty("Value")!.GetValue(last)!;
        return Assert.IsType<Texture2D>(entry.GetType().GetProperty("Texture")!.GetValue(entry));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<PixelImage> QueueTemporaryImage(GpuTriangleRenderer renderer)
    {
        PixelImage image = Image(255, 0, 0);
        TriangleVertex a = new(Vector2.Zero, 0.5f, 1, Vector2.Zero, Vector4.One);
        renderer.Draw(a, a with { Position = new(32, 0) }, a with { Position = new(0, 32) }, new TriangleMaterial(image));
        return new(image);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool IsAlive(WeakReference<PixelImage> image) => image.TryGetTarget(out _);

    private static void CollectImages()
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }

    private static void Frame(GpuTriangleRenderer renderer, params TriangleMaterial[] materials)
    {
        renderer.Begin(16, 16, new Vector4(0, 0, 0, 1));
        TriangleVertex a = new(Vector2.Zero, 0.5f, 1, Vector2.Zero, Vector4.One);
        TriangleVertex b = new(new(32, 0), 0.5f, 1, Vector2.Zero, Vector4.One);
        TriangleVertex c = new(new(0, 32), 0.5f, 1, Vector2.Zero, Vector4.One);
        foreach (TriangleMaterial material in materials)
        {
            renderer.Draw(a, b, c, material);
        }
        renderer.End();
    }
}
