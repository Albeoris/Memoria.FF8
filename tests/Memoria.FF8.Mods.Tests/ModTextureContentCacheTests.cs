using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using ImageMagick;

namespace Memoria.FF8.Mods.Tests;

public sealed class ModTextureContentCacheTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "ff8-texture-content-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void EvictionBoundsOwnedBytesWithoutInvalidatingBorrowersOrRereadingLivingBuffers()
    {
        using ModTextureContentCache cache = new(8);
        ModTextureContentCache.Entry first = new(1);
        ModTextureContentCache.Entry second = new(2);
        ModTextureContentCache.Entry third = new(3);
        int reads = 0;
        byte[] Read()
        {
            reads++;
            return [1, 2, 3, 4];
        }
        byte[] borrowed = cache.Read(first, Read);
        Assert.Same(borrowed, cache.Read(first, Read));
        _ = cache.Read(second, Read);
        _ = cache.Read(third, Read);
        Assert.Equal(8, cache.RetainedBytes);
        Assert.Same(borrowed, cache.Read(first, Read));
        Assert.Equal(3, reads);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, borrowed);
    }

    [Fact]
    public void EvictedAndOversizedBuffersCanBeCollectedWhileEntriesRemainAlive()
    {
        using ModTextureContentCache cache = new(8);
        ModTextureContentCache.Entry first = new(1);
        WeakReference<byte[]> evicted = ReadWithoutBorrower(cache, first, 8);
        _ = cache.Read(new(2), () => new byte[8]);
        WeakReference<byte[]> oversized = ReadWithoutBorrower(cache, new(3), 9);
        Collect();
        Assert.False(evicted.TryGetTarget(out _));
        Assert.False(oversized.TryGetTarget(out _));
        Assert.Equal(8, cache.RetainedBytes);
        byte[] reloaded = cache.Read(first, () => [8, 7]);
        Assert.Equal(new byte[] { 8, 7 }, reloaded);
    }

    [Fact]
    public async Task ConcurrentReadersShareOneOwnedSnapshot()
    {
        using ModTextureContentCache cache = new(128);
        ModTextureContentCache.Entry entry = new(1);
        int reads = 0;
        byte[][] results = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => cache.Read(entry, () =>
        {
            Interlocked.Increment(ref reads);
            return new byte[64];
        }))));
        Assert.Equal(1, reads);
        Assert.All(results, bytes => Assert.Same(results[0], bytes));
        Assert.Equal(64, cache.RetainedBytes);
    }

    [Fact]
    public void ReacquiringHotEntryEvictsColdEntryAndReadFailureDoesNotPublishPayload()
    {
        using ModTextureContentCache cache = new(8);
        ModTextureContentCache.Entry hot = new(1);
        WeakReference<byte[]> first = ReadWithoutBorrower(cache, hot, 4);
        WeakReference<byte[]> cold = ReadWithoutBorrower(cache, new(2), 4);
        _ = cache.Read(hot, () => throw new InvalidOperationException());
        _ = cache.Read(new(3), () => new byte[4]);
        Collect();
        Assert.True(first.TryGetTarget(out _));
        Assert.False(cold.TryGetTarget(out _));
        ModTextureContentCache.Entry failed = new(4);
        Assert.Throws<IOException>(() => cache.Read(failed, () => throw new IOException("Unavailable version.")));
        Assert.Equal(8, cache.RetainedBytes);
        Assert.Equal(new byte[] { 9 }, cache.Read(failed, () => [9]));
    }

    [Fact]
    public void PublicationAndDisposalReleaseInactivePayloadsWithoutRetainingFiles()
    {
        using ModTextureContentCache cache = new(128);
        ModTextureContentCache.Entry old = new(1);
        byte[] borrowed = cache.Read(old, () => new byte[64]);
        _ = cache.Read(new(2), () => new byte[64]);
        cache.RetainRevisions([2]);
        Assert.Equal(64, cache.RetainedBytes);
        Assert.Same(borrowed, cache.Read(old, () => throw new InvalidOperationException()));
        Assert.Equal(64, cache.RetainedBytes);
        cache.Dispose();
        Assert.Equal(0, cache.RetainedBytes);
        _ = cache.Read(new(3), () => new byte[64]);
        Assert.Equal(0, cache.RetainedBytes);
    }

    [Fact]
    public void PhysicalTextureBorrowingPreservesDigestPublicCopiesAndPinnedVersionValidation()
    {
        using ModTextureContentCache cache = new(4);
        ModFile file = Physical("sample.dds", [1, 2, 3, 4], cache);
        ReadOnlyMemory<byte> borrowed = file.ReadTextureContent();
        Assert.True(borrowed.Equals(file.ReadTextureContent()));
        Assert.Equal(Convert.ToHexString(SHA256.HashData(borrowed.Span)), file.ContentSha256);
        _ = cache.Read(new(2), () => new byte[4]);
        File.WriteAllBytes(file.AbsolutePath!, [9, 8, 7, 6, 5]);
        using MemoryStream copied = new();
        file.CopyTo(copied);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, copied.ToArray());
        byte[] copy = file.ReadBytes();
        copy[0] = 90;
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, file.ReadBytes());
        Assert.Equal((byte)1, file.ReadTextureContent().Span[0]);
        Assert.Equal((byte)1, borrowed.Span[0]);

        ModFile changed = Physical("unread.dds", [1, 2, 3, 4], cache);
        File.WriteAllBytes(changed.AbsolutePath!, [9, 8, 7, 6, 5]);
        Assert.Throws<IOException>(() => changed.ReadTextureContent());
        File.Delete(changed.AbsolutePath!);
    }

    [Fact]
    public void LivingDecodedImageAvoidsSourceReadsAfterEncodedEvictionAndFileRemoval()
    {
        using ModTextureContentCache cache = new(1);
        using MagickImage image = new(MagickColors.Red, 2, 2);
        ModFile file = Physical("sample.png", image.ToByteArray(MagickFormat.Png), cache);
        DecodedModImage decoded = ModImageDecoder.Decode(file);
        Assert.Equal(0, cache.RetainedBytes);
        File.Delete(file.AbsolutePath!);
        DecodedModImage again = ModImageDecoder.Decode(file);
        Assert.Same(decoded.Image, again.Image);
        Assert.Equal(decoded.Image.Pixels, again.Image.Pixels);
    }

    [Fact]
    public void CatalogFileDoesNotPinReleasedEncodedTextureAndCannotReloadAnotherPhysicalVersion()
    {
        using ModTextureContentCache cache = new(8);
        ModFile file = Physical("released.dds", [1, 2, 3, 4], cache);
        WeakReference<byte[]> bytes = ReadTextureWithoutBorrower(file);
        cache.Dispose();
        Collect();
        Assert.False(bytes.TryGetTarget(out _));
        File.WriteAllBytes(file.AbsolutePath!, [9, 8, 7, 6, 5]);
        Assert.Throws<IOException>(() => file.ReadTextureContent());
        GC.KeepAlive(file);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RuntimePublicationAndDisposalReleaseMountedTexturePayloads(bool dispose)
    {
        string mods = Path.Combine(root, "Mods");
        Directory.CreateDirectory(Path.Combine(mods, "Demaster", "Package", "textures"));
        File.WriteAllText(Path.Combine(mods, "mods.ini"), "auto_enable_new_mods = 0\n");
        string settings = Path.Combine(mods, "Demaster", "Package", "mod.ini");
        File.WriteAllText(settings, "enabled = 1\n");
        File.WriteAllBytes(Path.Combine(mods, "Demaster", "Package", "textures", "fixture.dds"), [1, 2, 3, 4]);
        using ModRuntime runtime = new(root, watch: false);
        Assert.True(runtime.PreparePending());
        Assert.True(runtime.CommitPending());
        ModFile file = Assert.Single(runtime.Catalog.Files);
        WeakReference<byte[]> bytes = ReadTextureWithoutBorrower(file);
        if (dispose)
        {
            runtime.Dispose();
        }
        else
        {
            File.WriteAllText(settings, "enabled = 0\n");
            runtime.RequestRefresh();
            Assert.True(runtime.PreparePending(force: true));
            Assert.True(runtime.CommitPending());
            Assert.Empty(runtime.Catalog.Files);
        }
        Collect();
        Assert.False(bytes.TryGetTarget(out _));
        GC.KeepAlive(file);
        GC.KeepAlive(runtime);
    }

    private ModFile Physical(string name, byte[] bytes, ModTextureContentCache cache)
    {
        Directory.CreateDirectory(root);
        string path = Path.Combine(root, name);
        File.WriteAllBytes(path, bytes);
        FileInfo info = new(path);
        return new("fixture", ModFormat.Demaster, name, 1, root, path, new(info.Length, info.LastWriteTimeUtc.Ticks), ModFileReadOptions.OpenTextureVersion, cache);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<byte[]> ReadWithoutBorrower(ModTextureContentCache cache, ModTextureContentCache.Entry entry, int length)
    {
        return new(cache.Read(entry, () => new byte[length]));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<byte[]> ReadTextureWithoutBorrower(ModFile file)
    {
        Assert.True(MemoryMarshal.TryGetArray(file.ReadTextureContent(), out ArraySegment<byte> bytes));
        return new(bytes.Array!);
    }

    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, true);
        }
    }
}
