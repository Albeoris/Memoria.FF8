using System.Collections.Immutable;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverEffectResourceCacheTests
{
    [Fact]
    public async Task Concurrent_requests_share_one_archive_read_for_the_same_effect()
    {
        CrossoverGuestMenuCapabilityCache cache = new();
        CrossoverGuestMenuCapabilityCache otherInstallation = new();
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource joining = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TimeSpan limit = TimeSpan.FromSeconds(10);
        CancellationToken stop = TestContext.Current.CancellationToken;
        int reads = 0;
        Task<ImmutableArray<NativeBattleEffectBinding>> original = Threaded(() => cache.ReadEffectCatalog(201, id =>
        {
            Interlocked.Increment(ref reads);
            entered.SetResult();
            release.Task.GetAwaiter().GetResult();
            return ReadOriginal(id);
        }));

        try
        {
            await entered.Task.WaitAsync(limit, stop);
            Task<ImmutableArray<NativeBattleEffectBinding>> follower = Threaded(() =>
            {
                joining.SetResult();
                return cache.ReadEffectCatalog(201, id =>
                {
                    Interlocked.Increment(ref reads);
                    return ReadOriginal(id);
                });
            });
            await joining.Task.WaitAsync(limit, stop);

            var unrelated = Threaded(() => cache.ReadEffectCatalog(185, ReadOriginal));
            var independent = Threaded(() => otherInstallation.ReadEffectCatalog(201, ReadOriginal));
            Assert.Equal((ushort)185, Assert.Single(await unrelated.WaitAsync(limit, stop)).Effect);
            ImmutableArray<NativeBattleEffectBinding> other = await independent.WaitAsync(limit, stop);

            release.SetResult();
            ImmutableArray<NativeBattleEffectBinding> loaded = await original.WaitAsync(limit, stop);
            Assert.True(loaded == await follower.WaitAsync(limit, stop));
            Assert.False(loaded == other);
            Assert.Equal(1, reads);
        }
        finally
        {
            release.TrySetResult();
        }
    }

    [Fact]
    public void Failed_load_can_retry_and_completed_effects_remain_bounded()
    {
        CrossoverGuestMenuCapabilityCache cache = new();
        InvalidDataException failure = new("The original resource could not be decoded.");
        Assert.Same(failure, Assert.Throws<InvalidDataException>(() => cache.ReadEffectCatalog(201, _ => throw failure)));
        ImmutableArray<NativeBattleEffectBinding> original = cache.ReadEffectCatalog(201, ReadOriginal);
        Assert.True(original == cache.ReadEffectCatalog(201, _ => throw new InvalidOperationException("The successful result should be reused.")));

        for (ushort effect = 1; effect <= 16; effect++)
        {
            cache.ReadEffectCatalog(effect, ReadOriginal);
        }
        Assert.False(original == cache.ReadEffectCatalog(201, ReadOriginal));
    }

    private static Task<T> Threaded<T>(Func<T> read) => Task.Factory.StartNew(read, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private static ImmutableArray<NativeBattleEffectBinding> ReadOriginal(ushort effect) => [new(effect, 1, 0)];
}
