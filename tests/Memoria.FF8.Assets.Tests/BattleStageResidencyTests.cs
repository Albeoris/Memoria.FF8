namespace Memoria.FF8.Assets.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class BattleStageResidencyTests
{
    [Fact]
    public void OverlappingConsumersPinTheirStageWhileRetiredArenasAreBounded()
    {
        Dictionary<int, Ownership> owners = [];
        using BattleResourceResidency<BattleStage> cache = new(id => (new(id, [], []), owners[id] = new()), stage => stage);
        using BattleResourceLease<BattleStage> first = cache.Acquire(1, Lease);
        BattleResourceLease<BattleStage> second = cache.Acquire(1, Lease);
        Assert.Same(first.Value, second.Value);
        second.Dispose();
        second.Dispose();
        for (int id = 2; id <= 5; id++)
        {
            using BattleResourceLease<BattleStage> current = cache.Acquire(id, Lease);
        }
        Assert.False(owners[1].Disposed);
        Assert.True(owners[2].Disposed);
        Assert.True(owners[3].Disposed);
        Assert.False(owners[4].Disposed);
        Assert.False(owners[5].Disposed);
        Assert.Throws<ObjectDisposedException>(() => second.Value);
    }

    [Fact]
    public void NearbyReentryReusesTheStageAndColdReentryReloadsIt()
    {
        Dictionary<int, int> loads = [];
        using BattleResourceResidency<BattleStage> cache = new(id =>
        {
            loads[id] = loads.GetValueOrDefault(id) + 1;
            return (new(id, [], []), new Ownership());
        }, stage => stage);
        BattleStage first;
        using (BattleResourceLease<BattleStage> current = cache.Acquire(1, Lease))
        {
            first = current.Value;
        }
        using (BattleResourceLease<BattleStage> current = cache.Acquire(1, Lease))
        {
            Assert.Same(first, current.Value);
        }
        for (int id = 2; id <= 3; id++)
        {
            using BattleResourceLease<BattleStage> current = cache.Acquire(id, Lease);
        }
        using BattleResourceLease<BattleStage> reloaded = cache.Acquire(1, Lease);
        Assert.NotSame(first, reloaded.Value);
        Assert.Equal(2, loads[1]);
    }

    [Fact]
    public void UnscopedCallersPreserveTheirLiveOwnershipAcrossScopedChurn()
    {
        Dictionary<int, Ownership> owners = [];
        using BattleResourceResidency<BattleStage> cache = new(id => (new(id, [], []), owners[id] = new()), stage => stage);
        BattleStage unscoped = cache.LoadUnscoped(1);
        for (int id = 2; id <= 6; id++)
        {
            using BattleResourceLease<BattleStage> current = cache.Acquire(id, Lease);
        }
        Assert.False(owners[1].Disposed);
        Assert.Same(unscoped, cache.LoadUnscoped(1));
    }

    [Fact]
    public void OverrideFailuresReleaseNewOwnershipAndLeaveExistingConsumersIntact()
    {
        Dictionary<int, Ownership> owners = [];
        bool reject = false;
        using BattleResourceResidency<BattleStage> cache = new(id => (new(id, [], []), owners[id] = new()), stage => reject ? throw new InvalidDataException("Invalid stage override.") : stage);
        using BattleResourceLease<BattleStage> active = cache.Acquire(1, Lease);
        reject = true;
        Assert.Throws<InvalidDataException>(() => cache.Acquire(2, Lease));
        Assert.True(owners[2].Disposed);
        Assert.False(owners[1].Disposed);
        Assert.Throws<InvalidDataException>(() => active.Value);
        reject = false;
        Assert.Equal(1, active.Value.Id);
        cache.Dispose();
        Assert.True(owners[1].Disposed);
        Assert.Throws<ObjectDisposedException>(() => active.Value);
    }

    private static BattleResourceLease<BattleStage> Lease(Func<BattleStage> read, Action release) => new(read, release);

    private sealed class Ownership : IDisposable
    {
        internal bool Disposed { get; private set; }
        public void Dispose()
        {
            Assert.False(Disposed);
            Disposed = true;
        }
    }
}
