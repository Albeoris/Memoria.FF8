using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class BestiaryMenuTests
{
    private static readonly BestiaryMenuEnemy BiteBug = new(28, "Bite Bug",
    [
        new(1, 19, [new(1, "Fire"), new(4, "Blizzard")], [new(1, "Potion")], [new(9, "Phoenix Down")]),
        new(20, 29, [new(1, "Fire"), new(5, "Blizzara")], [new(1, "Potion"), new(40, "M-Stone Piece")], []),
        new(30, 100, [new(2, "Fira")], [], [new(2, "Hi-Potion")])
    ]) { Card = "Bite Bug", RareCard = "Buel" };
    private static readonly BestiaryMenuEnemy GlacialEye = new(40, "Glacial Eye", [new(1, 100, [new(4, "Blizzard")], [], [new(1, "Potion")])]);

    [Fact]
    public void BestiarySitsBetweenSwitchAndCard()
    {
        MenuController menu = new() { ReadBestiaryRules = () => BestiaryTestRules.Bundled };
        menu.Open("main", true);
        string[] ids = menu.Entries.Select(entry => entry.Id).ToArray();
        int bestiary = Array.IndexOf(ids, "bestiary");
        Assert.True(bestiary > 0, string.Join(", ", ids));
        Assert.Equal("switch", ids[bestiary - 1]);
        Assert.Equal("card", ids[bestiary + 1]);
        Assert.Equal("Bestiary", menu.Entries[bestiary].Label);
    }

    [Fact]
    public void EntriesAreNumberedCountFoundEnemiesAndOpenOnTheFirstFound()
    {
        BestiaryTestProgress progress = new();
        progress.Record(new() { Encountered = [40], Defeated = [40, 40] });
        UiPreferences preferences = new UiPreferences().WithSetting("Bestiary list", "All");
        MenuController menu = Create(progress, () => preferences);
        menu.Push(MenuController.BestiaryListScreen);

        Assert.Equal(["028 ???", "040 Glacial Eye"], menu.Entries.Select(entry => entry.Label));
        Assert.Equal("Found 1 / 2 · Not yet encountered.", menu.Entries[0].Help);
        Assert.Equal("Found 1 / 2 · Defeated 2", menu.Entries[1].Help);
        Assert.Equal(1, menu.SelectedIndex);
    }

    [Fact]
    public void FoundOnlyHidesUnmetEnemiesAndTheLastViewedEnemyIsRemembered()
    {
        BestiaryTestProgress progress = new();
        progress.Record(new() { Encountered = [28, 40] });
        UiPreferences preferences = new UiPreferences().WithSetting("Bestiary list", "Found");
        MenuController menu = Create(progress, () => preferences);
        menu.Push(MenuController.BestiaryListScreen);
        Assert.Equal(["028 Bite Bug", "040 Glacial Eye"], menu.Entries.Select(entry => entry.Label));

        menu.SelectEntry(MenuController.BestiaryListScreen, MenuController.BestiaryEntryId(40));
        _ = menu.CurrentScreen.Details(menu);
        menu.Back();
        menu.Push(MenuController.BestiaryListScreen);
        Assert.Equal(1, menu.SelectedIndex);

        MenuController empty = Create(new(), () => preferences);
        empty.Push(MenuController.BestiaryListScreen);
        MenuEntry none = Assert.Single(empty.Entries);
        Assert.Equal("No enemies found yet.", none.Label);
        Assert.False(none.Enabled);
    }

    [Fact]
    public void DetailsNameOnlyTheItemsAndSpellsActuallyReceived()
    {
        BestiaryTestProgress progress = new();
        progress.Record(new() { Encountered = [28], Defeated = [28, 28, 28], Draws = [new(28, 1)], Drops = [new(28, 1)] });
        UiPreferences preferences = new UiPreferences().WithSetting("Bestiary list", "All");
        MenuController menu = Create(progress, () => preferences);
        menu.Push(MenuController.BestiaryListScreen);
        menu.SelectEntry(MenuController.BestiaryListScreen, MenuController.BestiaryEntryId(28));
        Assert.Equal(
        [
            "028 Bite Bug",
            "Defeated: 3",
            "Drops found: 1 / 2 · Mug items found: 0 / 2",
            "Card: ??? (use Card on it to reveal)",
            "Scan: Not yet (reveals the 3D model)",
            "Lv 1–19",
            "Draw: Fire, ???",
            "Drops: Potion · Mug: ???",
            "Lv 20–29",
            "Draw: Fire, ???",
            "Drops: Potion, ??? · Mug: None",
            "Lv 30–100",
            "Draw: ???",
            "Drops: None · Mug: ???"
        ], menu.CurrentScreen.Details(menu));

        menu.SelectEntry(MenuController.BestiaryListScreen, MenuController.BestiaryEntryId(40));
        Assert.Equal(["040 ???", "Encounter this enemy to add it to the Bestiary."], menu.CurrentScreen.Details(menu));
    }

    [Fact]
    public void LearningEverythingEarnsAStar()
    {
        BestiaryTestProgress progress = new();
        progress.Record(new() { Encountered = [28], Scanned = [28], Defeated = [28], Carded = [28], Draws = [new(28, 1), new(28, 2), new(28, 4), new(28, 5)], Drops = [new(28, 1), new(28, 40)], Steals = [new(28, 9)] });
        UiPreferences preferences = new UiPreferences().WithSetting("Bestiary list", "All");
        MenuController menu = Create(progress, () => preferences);
        menu.Push(MenuController.BestiaryListScreen);
        Assert.Equal("028 Bite Bug", menu.Entries[0].Label);

        progress.Record(new() { Steals = [new(28, 2)] });
        Assert.Equal("028 Bite Bug ★", menu.Entries[0].Label);
        menu.SelectEntry(MenuController.BestiaryListScreen, MenuController.BestiaryEntryId(28));
        Assert.Equal(
        [
            "028 Bite Bug ★",
            "Defeated: 1",
            "Drops found: 2 / 2 · Mug items found: 2 / 2",
            "Card: Bite Bug · Rare: Buel",
            "Scan: Done",
            "Lv 1–19",
            "Draw: Fire, Blizzard",
            "Drops: Potion · Mug: Phoenix Down",
            "Lv 20–29",
            "Draw: Fire, Blizzara",
            "Drops: Potion, M-Stone Piece · Mug: None",
            "Lv 30–100",
            "Draw: Fira",
            "Drops: None · Mug: Hi-Potion"
        ], menu.CurrentScreen.Details(menu));
    }

    [Fact]
    public void EnemiesWithoutACardSayTheyCannotBecomeOne()
    {
        BestiaryTestProgress progress = new();
        progress.Record(new() { Encountered = [40] });
        UiPreferences preferences = new UiPreferences().WithSetting("Bestiary list", "All");
        MenuController menu = Create(progress, () => preferences);
        menu.Push(MenuController.BestiaryListScreen);
        menu.SelectEntry(MenuController.BestiaryListScreen, MenuController.BestiaryEntryId(40));
        Assert.Contains("Card: Cannot be turned into a card", menu.CurrentScreen.Details(menu));
    }

    [Theory]
    [InlineData(20, 30, "1-19,20-29,30-100")]
    [InlineData(1, 30, "1-29,30-100")]
    [InlineData(20, 10, "1-19,20-100")]
    [InlineData(1, 1, "1-100")]
    public void TierLevelsFollowTheEnemyFile(int medium, int high, string expected)
    {
        Assert.Equal(expected, string.Join(",", RecreateGame.BestiaryTierLevels(medium, high).Select(tier => $"{tier.First}-{tier.Last}")));
    }

    [Fact]
    public void MissingBattleDataShowsOneDisabledLine()
    {
        MenuData data = new();
        MenuController menu = new(() => data) { ReadBestiaryCatalog = () => [] };
        menu.Open("bestiary");
        MenuEntry entry = Assert.Single(menu.Entries);
        Assert.False(entry.Enabled);
    }

    [Fact]
    public void TheDefeatCountSettingIsGoneButTheListSettingStays()
    {
        Assert.DoesNotContain(MenuSettings.Definitions, item => item.Id == "Bestiary item reveal");
        Assert.Contains(MenuSettings.Definitions, item => item.Id == "Bestiary list");
        Assert.Equal(BestiaryListMode.All, new UiPreferences().WithSetting("Bestiary list", "All").BestiaryList);
    }

    [Fact]
    public void TheListShowsFoundEnemiesOnlyByDefault()
    {
        Assert.Equal(BestiaryListMode.Found, new UiPreferences().BestiaryList);
        Assert.Equal(BestiaryListMode.Found, new MenuController().BestiaryList);
        BestiaryTestProgress progress = new();
        progress.Record(new() { Encountered = [40] });
        UiPreferences preferences = new();
        MenuController menu = Create(progress, () => preferences);
        menu.Push(MenuController.BestiaryListScreen);
        Assert.Equal(["040 Glacial Eye"], menu.Entries.Select(entry => entry.Label));
    }

    [Fact]
    public void WhileTheModIsOffTheMainMenuKeepsItsOriginalCommandsAndHidesTheSetting()
    {
        MenuController off = new();
        off.Open("main", true);
        string[] original = off.Entries.Select(entry => entry.Id).ToArray();
        Assert.DoesNotContain("bestiary", original);
        Assert.Equal("card", original[Array.IndexOf(original, "switch") + 1]);
        Assert.DoesNotContain(ConfigInterfaceIds(off), id => id == "Bestiary list");

        MenuController on = new() { ReadBestiaryRules = () => BestiaryTestRules.Bundled };
        on.Open("main", true);
        Assert.Equal(original, on.Entries.Select(entry => entry.Id).Where(id => id != "bestiary"));
        Assert.Contains(ConfigInterfaceIds(on), id => id == "Bestiary list");
    }

    [Fact]
    public void WhileTheEnemyListIsReadTheBestiaryShowsALoadingLineAndThenTheList()
    {
        BestiaryTestProgress progress = new();
        progress.Record(new() { Encountered = [40] });
        IReadOnlyList<BestiaryMenuEnemy>? catalog = null;
        MenuData data = new();
        UiPreferences preferences = new();
        MenuController menu = new(() => data) { ReadBestiaryRules = () => BestiaryTestRules.Bundled, ReadBestiaryCatalog = () => catalog, ReadBestiaryProgress = () => progress.Profile };
        menu.ConnectPreferences(() => preferences);
        menu.Open();
        menu.Push(MenuController.BestiaryListScreen);
        MenuEntry loading = Assert.Single(menu.Entries);
        Assert.Equal(MenuController.BestiaryLoadingId, loading.Id);
        Assert.False(loading.Enabled);

        catalog = [BiteBug, GlacialEye];
        menu.BestiaryCatalogReady();
        Assert.Equal(["040 Glacial Eye"], menu.Entries.Select(entry => entry.Label));
        Assert.Equal(MenuController.BestiaryEntryId(40), menu.SelectedEntry?.Id);
    }

    [Fact]
    public void DetailsReadTheCatalogAndPreferencesTheSameNumberOfTimesHoweverLongTheListIs()
    {
        (int Catalog, int Preferences) small = DetailReads(2);
        (int Catalog, int Preferences) large = DetailReads(60);
        Assert.Equal(small, large);
        Assert.InRange(large.Catalog, 1, 3);
    }

    // Counts what one redraw of the details pane reads, with the last enemy of the list selected.
    private static (int Catalog, int Preferences) DetailReads(int count)
    {
        BestiaryMenuEnemy[] enemies = [.. Enumerable.Range(0, count).Select(model => BiteBug with { ModelId = model })];
        BestiaryTestProgress progress = new();
        progress.Record(new() { Encountered = [.. Enumerable.Range(0, count)] });
        int catalog = 0;
        int preferences = 0;
        UiPreferences settings = new();
        MenuData data = new();
        MenuController menu = new(() => data)
        {
            ReadBestiaryRules = () => BestiaryTestRules.Bundled,
            ReadBestiaryCatalog = () =>
            {
                catalog++;
                return enemies;
            },
            ReadBestiaryProgress = () => progress.Profile
        };
        menu.ConnectPreferences(() =>
        {
            preferences++;
            return settings;
        });
        menu.Open();
        menu.Push(MenuController.BestiaryListScreen);
        menu.SelectEntry(MenuController.BestiaryListScreen, MenuController.BestiaryEntryId(count - 1));
        Assert.Contains(Code(count - 1) + " Bite Bug", menu.BestiaryDetails()[0]);
        catalog = 0;
        preferences = 0;
        menu.BestiaryDetails();
        return (catalog, preferences);
    }

    private static string Code(int model) => model.ToString("000", System.Globalization.CultureInfo.InvariantCulture);

    private static string[] ConfigInterfaceIds(MenuController menu)
    {
        menu.Data.Settings["Bestiary list"] = nameof(BestiaryListMode.Found);
        menu.Data.SupportedActions.Add("config:Bestiary list");
        UiPreferences preferences = new();
        menu.ConnectPreferences(() => preferences);
        menu.Push("config-interface");
        return menu.Entries.Select(entry => entry.Id).ToArray();
    }

    private static MenuController Create(BestiaryTestProgress progress, Func<UiPreferences> preferences)
    {
        MenuData data = new();
        MenuController menu = new(() => data) { ReadBestiaryRules = () => BestiaryTestRules.Bundled, ReadBestiaryCatalog = () => [BiteBug, GlacialEye], ReadBestiaryProgress = () => progress.Profile };
        menu.ConnectPreferences(preferences);
        menu.Open();
        return menu;
    }

    private static IEnumerable<UiElement> Descendants(UiElement element)
    {
        yield return element;
        foreach (UiElement child in element.Children.SelectMany(Descendants))
        {
            yield return child;
        }
    }
}
