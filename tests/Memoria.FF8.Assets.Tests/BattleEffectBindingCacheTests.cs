using System.Collections.Concurrent;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class BattleEffectBindingCacheTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task CachedReadDoesNotWaitBehindUnrelatedLoadAndSelectedActionOvertakesSpeculation()
    {
        ConcurrentQueue<ushort> loaded = new();
        using ManualResetEventSlim blockingLoad = new();
        using ManualResetEventSlim continueLoad = new();
        using BattleEffectBindingCache cache = new(() => 0, effect =>
        {
            loaded.Enqueue(effect);
            if (effect == 2)
            {
                blockingLoad.Set();
                if (!continueLoad.Wait(Timeout))
                {
                    throw new TimeoutException();
                }
            }
            return new NativeBattleEffectBinding(effect, effect, 0);
        });
        NativeBattleEffectBinding warm = cache.Read(1);
        cache.Prepare([2, 3, 4]);
        try
        {
            Assert.True(blockingLoad.Wait(Timeout, TestContext.Current.CancellationToken));
            Assert.Same(warm, await Task.Run(() => cache.Read(1), TestContext.Current.CancellationToken).WaitAsync(Timeout, TestContext.Current.CancellationToken));
            Assert.Equal((1L, 1L, 1), cache.Observation);
            cache.Prioritize(4);
            cache.Prioritize(4);
        }
        finally
        {
            continueLoad.Set();
        }
        Assert.Equal((ushort)4, cache.Read(4).Effect);
        Assert.Equal(new ushort[] { 1, 2, 4 }, loaded.Take(3));
    }

    [Fact]
    public void SpeculationLeavesLaterChoicesForTheCommandDeadlineWhenResidencyIsFull()
    {
        ConcurrentQueue<ushort> loaded = new();
        using BattleEffectBindingCache cache = new(() => 0, effect =>
        {
            loaded.Enqueue(effect);
            return new NativeBattleEffectBinding(effect, effect, 0);
        });
        cache.Prepare(Enumerable.Range(1, 32).Select(value => (ushort)value));
        Assert.True(SpinWait.SpinUntil(() => cache.Observation.ResidentCount == 16, Timeout));
        Assert.Equal(Enumerable.Range(1, 16).Select(value => (ushort)value), loaded);
        cache.Prioritize(32);
        NativeBattleEffectBinding selected = cache.Read(32);
        Assert.Equal((ushort)32, selected.Effect);
        Assert.Equal(16, cache.Observation.ResidentCount);
        Assert.Equal(1, loaded.Count(effect => effect == 32));
        Assert.Same(selected, cache.Read(32));
    }

    [Fact]
    public async Task OldPublicationCannotPopulateAChangedCatalog()
    {
        long generation = 0;
        using ManualResetEventSlim blockingLoad = new();
        using ManualResetEventSlim continueLoad = new();
        using BattleEffectBindingCache cache = new(() => Interlocked.Read(ref generation), effect =>
        {
            uint source = (uint)Interlocked.Read(ref generation);
            if (source == 0)
            {
                blockingLoad.Set();
                if (!continueLoad.Wait(Timeout))
                {
                    throw new TimeoutException();
                }
            }
            return new NativeBattleEffectBinding(effect, source, 0);
        });
        cache.Prepare([2]);
        Task<NativeBattleEffectBinding> newest;
        try
        {
            Assert.True(blockingLoad.Wait(Timeout, TestContext.Current.CancellationToken));
            Interlocked.Increment(ref generation);
            newest = Task.Run(() => cache.Read(2), TestContext.Current.CancellationToken);
        }
        finally
        {
            continueLoad.Set();
        }
        NativeBattleEffectBinding binding = await newest.WaitAsync(Timeout, TestContext.Current.CancellationToken);
        Assert.Equal(1u, binding.Entry);
        Assert.Same(binding, cache.Read(2));
    }
}
