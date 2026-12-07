namespace Memoria.FF8.App.Tests;

public sealed class BattleEntryCollectionTests
{
    private static readonly RecreateGame.BattleEntryGcObservation WipeStart = new(7, 11, 12);
    private static readonly RecreateGame.BattleEntryGcObservation BeforePublication = new(7, 11, 12);
    private static readonly RecreateGame.BattleEntryGcObservation BackgroundFull = new(8, 11, 12);
    private static readonly RecreateGame.BattleEntryGcObservation ObservedBlack = new(4, 5, 0) { Gen1Collections = 5 };
    private static readonly RecreateGame.BattleEntryPromotion ObservedPromotion = new(0, false, 136_468_888, 191_268_480);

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

    [Theory]
    [InlineData(3, 14, false)]
    [InlineData(11, 4, false)]
    [InlineData(4, 5, true)]
    [InlineData(11, 14, true)]
    public void The_aged_collection_requires_both_sides_to_exceed_native_slots(int allies, int enemies, bool expanded)
    {
        Assert.Equal(expanded, RecreateGame.IsExpandedBattleEntryRoster(allies, enemies));
    }

    [Fact]
    public void Observed_black_promotion_can_select_generation_one_without_a_new_young_collection()
    {
        Assert.True(RecreateGame.SelectBattleEntryGeneration1(ObservedBlack, ObservedBlack, ObservedPromotion));
    }

    [Fact]
    public void A_new_young_collection_with_large_promotion_can_also_select_generation_one()
    {
        Assert.True(RecreateGame.SelectBattleEntryGeneration1(ObservedBlack with { YoungCollections = 4 }, ObservedBlack, ObservedPromotion));
    }

    [Theory]
    [InlineData(1, false, 136_468_888, 191_268_480)]
    [InlineData(2, false, 136_468_888, 191_268_480)]
    [InlineData(0, true, 136_468_888, 191_268_480)]
    [InlineData(0, false, 134_217_727, 191_268_480)]
    [InlineData(0, false, 136_468_888, 134_217_727)]
    public void The_latest_collection_must_prove_a_large_young_promotion_and_aged_heap(int generation, bool concurrent, long promoted, long gen1Bytes)
    {
        Assert.False(RecreateGame.SelectBattleEntryGeneration1(ObservedBlack, ObservedBlack, new(generation, concurrent, promoted, gen1Bytes)));
    }

    [Theory]
    [InlineData(4, 6)]
    [InlineData(5, 6)]
    [InlineData(4, null)]
    public void A_recent_aged_collection_or_unstable_counts_keep_the_stock_request(int full, int? gen1)
    {
        Assert.False(RecreateGame.SelectBattleEntryGeneration1(ObservedBlack, ObservedBlack with { FullCollections = full, Gen1Collections = gen1 }, ObservedPromotion));
        Assert.False(RecreateGame.SelectBattleEntryGeneration1(null, ObservedBlack, ObservedPromotion));
    }
}
