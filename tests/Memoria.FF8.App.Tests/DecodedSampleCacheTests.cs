namespace Memoria.FF8.App.Tests;

public sealed class DecodedSampleCacheTests
{
    [Fact]
    public void SimultaneousCompletionsKeepOneBufferAndEvictInInsertionOrder()
    {
        DecodedSampleCache<string, byte[]> cache = new(6, static data => data, StringComparer.OrdinalIgnoreCase);
        byte[] first = cache.Store("step", [1, 2]);
        byte[] second = cache.Store("bell", [3, 4, 5, 6]);
        Assert.Same(first, cache.Store("STEP", [7, 8]));
        Assert.Same(second, cache.Store("bell", [9, 10]));
        Assert.Equal(7, cache.Store("long", new byte[7]).Length);
        Assert.False(cache.TryGetValue("long", out _));
        Assert.True(cache.TryGetValue("STEP", out _));
        cache.Store("echo", [9, 10]);
        Assert.False(cache.TryGetValue("step", out _));
        Assert.True(cache.TryGetValue("bell", out _));
        cache.Store("other", new byte[6]);
        Assert.False(cache.TryGetValue("bell", out _));
        Assert.False(cache.TryGetValue("echo", out _));
        cache.Clear();
        Assert.False(cache.TryGetValue("other", out _));
        cache.Store("other", new byte[6]);
        Assert.True(cache.TryGetValue("other", out _));
    }
}
