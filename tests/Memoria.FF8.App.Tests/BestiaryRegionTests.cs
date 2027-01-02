using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class BestiaryRegionTests
{
    private static BestiaryMenuEnemy Enemy(int model, string name) => new(model, name, [new(1, 100, [], [], [])]);

    [Fact]
    public void RegionsAreListedByNameAfterAllEnemiesWithTheCastleHiddenBeforeDiscFour()
    {
        BestiaryTestProgress progress = new();
        progress.Record(new() { Encountered = [28] });
        int disc = 1;
        MenuController menu = Create(progress, () => disc, Enemy(28, "Bite Bug"), Enemy(74, "Biggs"), Enemy(121, "Ultimecia"), Enemy(0, "Dummy"));

        Assert.Equal(["All enemies", "Balamb", "Dollet", "Esthar", "Trabia", "???"], menu.Entries.Select(entry => entry.Label));
        Assert.Equal(["Found 1 / 4", "Found 1 / 1", "Found 0 / 1", "Found 1 / 1", "Found 1 / 1"], menu.Entries.Take(5).Select(entry => entry.Help));
        Assert.False(menu.Entries[^1].Enabled);
        // Bite Bug lives in the castle too, but meeting it elsewhere does not open the castle early.
        Assert.Equal("???", menu.Entries[^1].Label);

        disc = 4;
        Assert.Equal("Ultimecia Castle", menu.Entries[^1].Label);
        Assert.Equal("Found 1 / 2", menu.Entries[^1].Help);
    }

    [Fact]
    public void MeetingACastleEnemyKeepsTheCastleOpenOnEarlierDiscsAndOtherAppearsOnceSomethingInItIsMet()
    {
        BestiaryTestProgress progress = new();
        progress.Record(new() { Encountered = [121] });
        MenuController menu = Create(progress, () => 2, Enemy(121, "Ultimecia"), Enemy(0, "Dummy"));
        Assert.Equal(["All enemies", "Ultimecia Castle"], menu.Entries.Select(entry => entry.Label));

        progress.Record(new() { Encountered = [0] });
        Assert.Equal(["All enemies", "Ultimecia Castle", "Other"], menu.Entries.Select(entry => entry.Label));
        menu.SelectEntry("bestiary", MenuController.BestiaryRegionId(BestiaryRegions.Other));
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal(["000 Dummy"], menu.Entries.Select(entry => entry.Label));
    }

    [Fact]
    public void ARegionListsOnlyItsEnemiesByNameAndBackReturnsToTheRegion()
    {
        BestiaryTestProgress progress = new();
        progress.Record(new() { Encountered = [28, 74] });
        MenuController menu = Create(progress, () => 1, Enemy(2, "Blobra"), Enemy(6, "Glacial Eye"), Enemy(17, "Caterchipillar"), Enemy(28, "Bite Bug"), Enemy(74, "Biggs"));
        menu.SelectEntry("bestiary", MenuController.BestiaryRegionId("balamb"));
        menu.Navigate(MenuInput.Confirm);

        Assert.Equal(MenuController.BestiaryListScreen, menu.ScreenId);
        Assert.Equal(["028 Bite Bug", "002 ???", "017 ???", "006 ???"], menu.Entries.Select(entry => entry.Label));
        Assert.Equal("Found 1 / 4 · Defeated 0", menu.Entries[0].Help);
        Assert.Equal(0, menu.SelectedIndex);

        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("bestiary", menu.ScreenId);
        Assert.Equal(MenuController.BestiaryRegionId("balamb"), menu.SelectedEntry?.Id);
    }

    [Fact]
    public void TheScanPageStepsThroughTheOpenRegionOnly()
    {
        BestiaryTestProgress progress = new();
        progress.Record(new() { Encountered = [6, 28, 74] });
        MenuController menu = Create(progress, () => 1, Enemy(6, "Glacial Eye"), Enemy(28, "Bite Bug"), Enemy(74, "Biggs"));
        menu.SelectEntry("bestiary", MenuController.BestiaryRegionId("balamb"));
        menu.Navigate(MenuInput.Confirm);
        menu.SelectEntry(MenuController.BestiaryListScreen, MenuController.BestiaryEntryId(28));
        menu.Navigate(MenuInput.Confirm);

        Assert.Equal(28, menu.BestiaryEntryModel);
        menu.Navigate(MenuInput.Down);
        Assert.Equal(6, menu.BestiaryEntryModel);
        menu.Navigate(MenuInput.Down);
        Assert.Equal(28, menu.BestiaryEntryModel);
    }

    [Fact]
    public void EveryRegionNumberIsABattleModel()
    {
        IReadOnlyList<BestiaryRegion> regions = BestiaryTestRules.Bundled.Regions;
        Assert.Equal(11, regions.Count);
        Assert.All(regions, region =>
        {
            Assert.NotEmpty(region.Models);
            Assert.All(region.Models, model => Assert.InRange(model, 0, 143));
            Assert.Equal(region.Models.Length, region.Models.Distinct().Count());
        });
        Assert.Equal(regions.Count, regions.Select(region => region.Id).Distinct().Count());
        Assert.All(BestiaryTestRules.Bundled.NotDevourable, model => Assert.InRange(model, 0, 143));
    }

    private static MenuController Create(BestiaryTestProgress progress, Func<int> disc, params BestiaryMenuEnemy[] enemies)
    {
        MenuData data = new();
        UiPreferences preferences = new UiPreferences().WithSetting("Bestiary list", "All");
        MenuController menu = new(() => data)
        {
            ReadBestiaryRules = () => BestiaryTestRules.Bundled,
            ReadBestiaryCatalog = () => enemies,
            ReadBestiaryProgress = () => progress.Profile,
            ReadCurrentDisc = disc
        };
        menu.ConnectPreferences(() => preferences);
        menu.Open();
        menu.Push("bestiary");
        return menu;
    }
}
