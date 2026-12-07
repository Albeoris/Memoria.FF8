namespace Memoria.FF8.App.Tests;

public sealed class BattleEntryCollectionTests
{
    private static readonly RecreateGame.BattleEntryGcObservation WipeStart = new(7, 11, 12);
    private static readonly RecreateGame.BattleEntryGcObservation BeforePublication = new(7, 11, 12);
    private static readonly RecreateGame.BattleEntryGcObservation BackgroundFull = new(8, 11, 12);

    [Fact]
    public void New_background_full_during_publication_without_a_young_collection_forces_generation_zero()
    {
        Assert.Equal(GCCollectionMode.Forced, RecreateGame.SelectBattleEntryCollectionMode(WipeStart, BeforePublication, BackgroundFull));
    }

    [Theory]
    [InlineData(7, 11, 12)]
    [InlineData(8, 12, 12)]
    [InlineData(8, 11, 13)]
    [InlineData(9, 11, 12)]
    public void Ordinary_or_uncertain_collection_events_keep_the_optimized_request(int full, int young, long lastFullBlocking)
    {
        Assert.Equal(GCCollectionMode.Optimized, RecreateGame.SelectBattleEntryCollectionMode(WipeStart, BeforePublication, new(full, young, lastFullBlocking)));
    }

    [Fact]
    public void Background_full_started_during_wipe_keeps_the_optimized_request()
    {
        Assert.Equal(GCCollectionMode.Optimized, RecreateGame.SelectBattleEntryCollectionMode(WipeStart, BackgroundFull, BackgroundFull));
    }

    [Fact]
    public void Young_collection_before_publication_keeps_the_optimized_request()
    {
        Assert.Equal(GCCollectionMode.Optimized, RecreateGame.SelectBattleEntryCollectionMode(WipeStart, BeforePublication with { YoungCollections = 12 }, BackgroundFull with { YoungCollections = 12 }));
    }

    [Fact]
    public void Unstable_collection_counts_keep_the_optimized_request()
    {
        Assert.Equal(GCCollectionMode.Optimized, RecreateGame.SelectBattleEntryCollectionMode(null, BeforePublication, BackgroundFull));
        Assert.Equal(GCCollectionMode.Optimized, RecreateGame.SelectBattleEntryCollectionMode(WipeStart, null, BackgroundFull));
        Assert.Equal(GCCollectionMode.Optimized, RecreateGame.SelectBattleEntryCollectionMode(WipeStart, BeforePublication, null));
    }
}
