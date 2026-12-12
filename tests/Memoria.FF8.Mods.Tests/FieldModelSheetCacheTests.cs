using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Resources;
using System.Runtime.CompilerServices;

namespace Memoria.FF8.Mods.Tests;

public sealed class FieldModelSheetCacheTests
{
    [Fact]
    public void MetadataDoesNotExtendAtlasLifetimeAfterTheCropMaterializes()
    {
        (PixelImage crop, WeakReference<PixelImage> source) = MaterializedCrop();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(source.TryGetTarget(out _));
        Assert.Equal(4, TextureImageMemory.EstimateBytes([crop]));
        GC.KeepAlive(crop);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (PixelImage Crop, WeakReference<PixelImage> Source) MaterializedCrop()
    {
        PixelImage source = new(1, 1);
        PixelImage crop = TextureImageMemory.RegisterDeferredSources(PixelImage.FromDeferredPixels(1, 1, () => [source.Pixels[0]]), source);
        _ = crop.Pixels;
        return (crop, new(source));
    }

    [Fact]
    public void TinyLazyCropCannotHideAnOversizedBorrowedAtlas()
    {
        PixelImage source = Deferred(4096, 4096);
        PixelImage crop = TextureImageMemory.RegisterDeferredSources(Deferred(1, 1), source);
        FieldModelSheetCache<int> cache = new();
        int prepared = 0;
        TextureReplacement Prepare()
        {
            prepared++;
            return new(crop, "large-source", 1, 1);
        }
        cache.Read(1, Prepare);
        cache.Read(1, Prepare);
        Assert.Equal(2, prepared);
        Assert.False(source.HasExposedPixels);
        Assert.False(crop.HasExposedPixels);
    }

    [Fact]
    public void SharedBorrowedAtlasIsChargedOnceAcrossMipAndVariantAliases()
    {
        PixelImage source = Deferred(4096, 2048);
        PixelImage first = TextureImageMemory.RegisterDeferredSources(Deferred(1, 1), source);
        PixelImage second = TextureImageMemory.RegisterDeferredSources(Deferred(1, 1), source);
        Assert.Equal(32L * 1024 * 1024 + 8, TextureImageMemory.EstimateBytes([first, second, first]));
    }

    [Fact]
    public void AccountingKeepsDeferredPixelsUnexposedUntilTheirConsumerReadsThem()
    {
        int materialized = 0;
        PixelImage image = PixelImage.FromDeferredPixels(2, 1, () =>
        {
            materialized++;
            return [new Rgba32(1, 2, 3, 4), new Rgba32(5, 6, 7, 8)];
        });
        TextureReplacement prepared = new(image, "material", 2, 1, [image], new Dictionary<string, PixelImage> { ["same"] = image });
        FieldModelSheetCache<int> cache = new();
        Assert.Same(prepared, cache.Read(1, () => prepared));
        Assert.Same(prepared, cache.Read(1, () => throw new InvalidOperationException()));
        Assert.Equal(0, materialized);
        Assert.False(image.HasExposedPixels);
        Assert.Equal(new Rgba32(5, 6, 7, 8), image.Pixels[1]);
        Assert.Equal(1, materialized);
    }

    [Fact]
    public void BaseMipAndVariantAliasesUseOneIdentityInTheBudget()
    {
        PixelImage shared = Deferred(4096, 2048);
        TextureReplacement first = new(shared, "first", 128, 128, [shared, shared], new Dictionary<string, PixelImage> { ["same"] = shared });
        PixelImage separate = Deferred(4096, 2048);
        TextureReplacement second = new(separate, "second", 128, 128);
        FieldModelSheetCache<int> cache = new();
        cache.Read(1, () => first);
        cache.Read(2, () => second);
        Assert.Same(first, cache.Read(1, () => throw new InvalidOperationException()));
        Assert.Same(second, cache.Read(2, () => throw new InvalidOperationException()));
        Assert.False(shared.HasExposedPixels);
        Assert.False(separate.HasExposedPixels);
    }

    [Fact]
    public void UnsharedLazyImagesStillConsumeTheBoundedLogicalRgbaBudget()
    {
        FieldModelSheetCache<int> cache = new();
        TextureReplacement first = new(Deferred(4096, 2048), "first", 128, 128);
        cache.Read(1, () => first);
        cache.Read(2, () => new(Deferred(4096, 2048), "second", 128, 128));
        cache.Read(3, () => new(Deferred(4096, 2048), "third", 128, 128));
        int prepared = 0;
        Assert.Same(first, cache.Read(1, () =>
        {
            prepared++;
            return first;
        }));
        Assert.Equal(1, prepared);
        Assert.False(first.Image.HasExposedPixels);
        cache.Clear();
        cache.Read(1, () =>
        {
            prepared++;
            return first;
        });
        Assert.Equal(2, prepared);
    }

    private static PixelImage Deferred(int width, int height) => PixelImage.FromDeferredPixels(width, height, () => throw new InvalidOperationException("Cache bookkeeping must not decode image pixels."));
}
