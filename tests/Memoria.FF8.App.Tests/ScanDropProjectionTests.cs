using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class ScanDropProjectionTests
{
    [Fact]
    public void SpellAndRescanShowTheSameDiscoveriesWithoutLeakingTheMaskedLevel()
    {
        BattleScanDrops drops = new([
            new(1, 34, [new(0, null, 2, 0.75)]),
            new(35, 44, [new(0, "Potion", 1, 0.5), new(3, null, 3, 0.25)]),
            new(45, null, [new(0, "Potion", 4, 0.75)])
        ]);
        Ff8TargetScan.Projection projection = new();
        TargetScanDrops cast = projection.ReadDrops(drops, 35)!;
        Assert.Equal(new[] { "1–34", "35–44", "45+" }, cast.Bands.Select(b => b.LevelRange));
        Assert.True(cast.Bands[1].Current);
        Assert.Equal("????", cast.Bands[0].Entries[0].Name);
        Assert.Equal("Potion", cast.Bands[1].Entries[0].Name);
        Assert.Equal("????", cast.Bands[1].Entries[1].Name);
        Assert.Equal(3, cast.Bands[1].Entries[1].Quantity);
        TargetScanDrops rescan = projection.ReadDrops(drops, null)!;
        Assert.DoesNotContain(rescan.Bands, b => b.Current);
        Assert.Equal(cast.Probability, rescan.Probability);
        Assert.Equal(cast.Bands[1].Entries, rescan.Bands[1].Entries);
        Assert.True(projection.ReadDrops(drops, 45)!.Bands[2].Current);
        Assert.Null(projection.ReadDrops(null, 35));
    }
}
