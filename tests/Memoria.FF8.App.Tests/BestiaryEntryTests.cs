using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class BestiaryEntryTests
{
    private static readonly BestiaryMenuEnemy BiteBug = new(28, "Bite Bug",
    [
        new(1, 19, [new(1, "Fire"), new(4, "Blizzard")], [new(1, "Potion", 2, 0.5), new(10, "Elixir", 1, 0.05, Rare: true)], [new(9, "Phoenix Down", 1, 0.7)]),
        new(20, 29, [new(1, "Fire")], [new(40, "M-Stone Piece", 3, 0.6)], []),
        new(30, 100, [new(2, "Fira")], [], [new(2, "Hi-Potion", 1, 0.3)]) { Devour = new(7, "Strength +1") }
    ]) { Card = "Bite Bug", RareCard = "Buel" };
    private static readonly BestiaryMenuEnemy Caterchipillar = new(29, "Caterchipillar", [new(1, 100, [], [], [])]);
    private static readonly BestiaryMenuEnemy GlacialEye = new(40, "Glacial Eye", [new(1, 100, [new(4, "Blizzard")], [], [])]);

    [Fact]
    public void ConfirmingAFoundEnemyOpensItsScanPageAtThePartysLevel()
    {
        BestiaryTestProgress progress = new();
        progress.Record(new() { Encountered = [28] });
        MenuController menu = Open(progress, out List<(int Model, int Level)> reads, 24, 25, 26);

        Assert.Equal(MenuController.BestiaryEntryScreen, menu.ScreenId);
        Assert.Equal(28, menu.BestiaryEntryModel);
        Assert.Equal(25, menu.BestiaryLevel);
        TargetScanData data = Assert.IsType<TargetScanData>(menu.BestiaryScanData());
        Assert.Equal("No. 028", data.Title);
        Assert.Equal(25, data.Level);
        Assert.Equal((28, 25), reads[^1]);
        Assert.Equal(BestiaryPage.Record, menu.BestiaryEntryPage);
    }

    [Fact]
    public void BeforeScanEveryScanValueIsUnknown()
    {
        BestiaryTestProgress progress = new();
        progress.Record(new() { Encountered = [28] });
        MenuController menu = Open(progress, out _);

        TargetScanData data = menu.BestiaryScanData()!;
        Assert.True(data.MaskStats);
        Assert.Null(data.Hp);
        Assert.Null(data.MaximumHp);
        Assert.Empty(data.Elements);
        Assert.Empty(data.Statuses);
        Assert.Equal("Use Scan on this enemy to learn its stats, elements and status resistances.", data.Description);

        progress.Record(new() { Scanned = [28] });
        data = menu.BestiaryScanData()!;
        Assert.False(data.MaskStats);
        Assert.Equal("A bug.", data.Description);
        Assert.Equal(120, data.MaximumHp);
        Assert.Single(data.Elements);
    }

    [Fact]
    public void ConfirmStopsAndRestartsTheModelTurningAndAScannedPageSaysSo()
    {
        BestiaryTestProgress progress = new();
        progress.Record(new() { Encountered = [28] });
        MenuController menu = Open(progress, out _);
        Assert.Equal(3, menu.BestiaryScanData()!.Side!.Hints.Count);

        progress.Record(new() { Scanned = [28] });
        // The hint names the bound Confirm key (X on the default keyboard), not the word "Confirm".
        // Its key name may carry invisible prompt markers, so compare the visible parts.
        string turning = menu.BestiaryScanData()!.Side!.Hints[^1];
        Assert.EndsWith(": Stop / start turning", turning);
        Assert.Contains("X", turning);
        Assert.DoesNotContain("Confirm", turning);
        Assert.True(menu.BestiaryModelTurning);
        menu.Navigate(MenuInput.Confirm);
        Assert.False(menu.BestiaryModelTurning);
        Assert.Equal(MenuController.BestiaryEntryScreen, menu.ScreenId);
        menu.Navigate(MenuInput.Confirm);
        Assert.True(menu.BestiaryModelTurning);
    }

    [Fact]
    public void LeftAndRightChangeTheLevelAndCardReturnsToTheParty()
    {
        BestiaryTestProgress progress = new();
        progress.Record(new() { Encountered = [28] });
        MenuController menu = Open(progress, out _, 2);

        menu.Navigate(MenuInput.Left);
        Assert.Equal(1, menu.BestiaryLevel);
        menu.Navigate(MenuInput.Left);
        Assert.Equal(1, menu.BestiaryLevel);
        for (int step = 0; step < 30; step++)
        {
            menu.Navigate(MenuInput.Right);
        }
        Assert.Equal(31, menu.BestiaryLevel);
        menu.Navigate(MenuInput.Alternate);
        Assert.Equal(2, menu.BestiaryLevel);
    }

    [Fact]
    public void DropsShowAmountsAndChancesAndNameAnItemOnceItWasWon()
    {
        BestiaryTestProgress progress = new();
        progress.Record(new() { Encountered = [28], Defeated = [28, 28, 28] });
        MenuController menu = Open(progress, out _, 22);
        menu.Navigate(MenuInput.PageRight);
        Assert.Equal(BestiaryPage.Drops, menu.BestiaryEntryPage);

        TargetScanSide side = menu.BestiaryScanData()!.Side!;
        Assert.Equal("Drops 2/5", side.Heading);
        Assert.Equal(TargetScanScreen.ChanceText(0.6), side.Summary);
        Assert.Equal([false, true, false], side.Sections.Select(section => section.Current));
        Assert.Equal([new TargetScanSideRow("???", "×3", TargetScanScreen.ChanceText(0.6), Muted: true)], side.Sections[1].Rows);

        progress.Record(new() { Drops = [new(28, 1)] });
        menu.Navigate(MenuInput.Left);
        menu.Navigate(MenuInput.Left);
        menu.Navigate(MenuInput.Left);
        side = menu.BestiaryScanData()!.Side!;
        Assert.Equal([true, false, false], side.Sections.Select(section => section.Current));
        Assert.Equal(TargetScanScreen.ChanceText(0.55), side.Summary);
        Assert.Equal(
        [
            new TargetScanSideRow("Potion", "×2", TargetScanScreen.ChanceText(0.5)),
            new TargetScanSideRow("???", "×1", TargetScanScreen.ChanceText(0.05), Rare: true, Muted: true)
        ], side.Sections[0].Rows);
        Assert.Empty(side.Sections[2].Rows);
    }

    [Fact]
    public void MugAndDrawPagesNameOnlyWhatWasStolenOrDrawn()
    {
        BestiaryTestProgress progress = new();
        progress.Record(new() { Encountered = [28], Draws = [new(28, 1)] });
        MenuController menu = Open(progress, out _);
        menu.Navigate(MenuInput.PageLeft);
        menu.Navigate(MenuInput.PageLeft);
        Assert.Equal(BestiaryPage.Draw, menu.BestiaryEntryPage);
        TargetScanSide side = menu.BestiaryScanData()!.Side!;
        Assert.Equal("1/3", side.Summary);
        Assert.Equal(["Fire", "???"], side.Sections[0].Rows.Select(row => row.Name));
        Assert.Equal(["???"], side.Sections[2].Rows.Select(row => row.Name));

        menu.Navigate(MenuInput.PageLeft);
        Assert.Equal(BestiaryPage.Mug, menu.BestiaryEntryPage);
        Assert.Equal("0/2", menu.BestiaryScanData()!.Side!.Summary);
        Assert.Equal("???", menu.BestiaryScanData()!.Side!.Sections[0].Rows[0].Name);
        progress.Record(new() { Steals = [new(28, 9)] });
        side = menu.BestiaryScanData()!.Side!;
        Assert.Equal("1/2", side.Summary);
        Assert.Equal(new TargetScanSideRow("Phoenix Down", "×1", TargetScanScreen.ChanceText(0.7)), side.Sections[0].Rows[0]);
        Assert.Equal(new TargetScanSideRow("???", "×1", TargetScanScreen.ChanceText(0.3), Muted: true), side.Sections[2].Rows[0]);
    }

    [Fact]
    public void DevourShowsEachTiersEffectOnceItWasReceived()
    {
        BestiaryTestProgress progress = new();
        progress.Record(new() { Encountered = [28] });
        MenuController menu = Open(progress, out _, 40);
        menu.Navigate(MenuInput.PageLeft);
        Assert.Equal(BestiaryPage.Devour, menu.BestiaryEntryPage);

        TargetScanSide side = menu.BestiaryScanData()!.Side!;
        Assert.Equal("Devour 5/5", side.Heading);
        Assert.Equal("0/1", side.Summary);
        Assert.Empty(side.Sections[0].Rows);
        Assert.Equal([new TargetScanSideRow("???", Muted: true)], side.Sections[2].Rows);
        Assert.True(side.Sections[2].Current);

        progress.Record(new() { Devours = [new(28, 7)] });
        side = menu.BestiaryScanData()!.Side!;
        Assert.Equal("1/1", side.Summary);
        Assert.Equal([new TargetScanSideRow("Strength +1")], side.Sections[2].Rows);
        menu.Navigate(MenuInput.PageRight);
        Assert.Equal(new TargetScanSideRow("Devoured", Value: "1/1"), menu.BestiaryScanData()!.Side!.Sections[1].Rows[^1]);
    }

    [Fact]
    public void RecordShowsTheEnemysCountsCardAndTheTotalOfEveryDefeat()
    {
        BestiaryTestProgress progress = new();
        progress.Record(new() { Encountered = [28, 40], Defeated = [28, 28, 40, 40, 40], Carded = [28], Drops = [new(28, 1)] });
        MenuController menu = Open(progress, out _);

        TargetScanSide side = menu.BestiaryScanData()!.Side!;
        Assert.Equal("Record 1/5", side.Heading);
        Assert.Equal(["Defeated", "Drops", "Mug items", "Scanned"], side.Sections[0].Rows.Select(row => row.Name));
        Assert.Equal(["2", "1/3", "0/2", "No"], side.Sections[0].Rows.Select(row => row.Value));
        Assert.Equal(["Bite Bug", "Buel", "Devoured"], side.Sections[1].Rows.Select(row => row.Name));
        Assert.Equal(
        [
            new TargetScanSideRow("Found", Value: "2/3"),
            new TargetScanSideRow("Complete ★", Value: "0/3"),
            new TargetScanSideRow("Total defeated", Value: "5")
        ], side.Sections[2].Rows);
    }

    [Fact]
    public void ACompleteEnemyHasAStarBesideItsName()
    {
        BestiaryTestProgress progress = new();
        progress.Record(new() { Encountered = [40], Scanned = [40], Draws = [new(40, 4)] });
        MenuController menu = Create(progress, out _);
        menu.Push(MenuController.BestiaryListScreen);
        menu.SelectEntry(MenuController.BestiaryListScreen, MenuController.BestiaryEntryId(40));
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("Bite Bug ★", menu.BestiaryScanData()!.Name);
    }

    [Fact]
    public void ADevourEffectIsNeededForTheStarOnlyWhenTheEnemyCanBeDevoured()
    {
        BestiaryMenuEnemy devourable = GlacialEye with { Tiers = [GlacialEye.Tiers[0] with { Devour = new(3, "HP Recover") }] };
        BestiaryTestProgress progress = new();
        progress.Record(new() { Encountered = [40], Scanned = [40], Draws = [new(40, 4)] });
        Assert.False(devourable.IsComplete(progress.Find(40)));
        Assert.True(GlacialEye.IsComplete(progress.Find(40)));
        progress.Record(new() { Devours = [new(40, 3)] });
        Assert.True(devourable.IsComplete(progress.Find(40)));
        Assert.Contains(74, BestiaryTestRules.Bundled.NotDevourable);
        Assert.DoesNotContain(28, BestiaryTestRules.Bundled.NotDevourable);
    }

    [Fact]
    public void UpAndDownVisitOnlyFoundEnemiesAndBackKeepsTheLastOne()
    {
        BestiaryTestProgress progress = new();
        progress.Record(new() { Encountered = [28, 40] });
        MenuController menu = Open(progress, out _);

        menu.Navigate(MenuInput.Down);
        Assert.Equal(40, menu.BestiaryEntryModel);
        menu.Navigate(MenuInput.Down);
        Assert.Equal(28, menu.BestiaryEntryModel);
        menu.Navigate(MenuInput.Up);
        Assert.Equal(40, menu.BestiaryEntryModel);

        menu.Navigate(MenuInput.Cancel);
        Assert.Equal(MenuController.BestiaryListScreen, menu.ScreenId);
        Assert.Equal(MenuController.BestiaryEntryId(40), menu.SelectedEntry?.Id);
    }

    [Fact]
    public void HintsNameThePlayersOwnKeysAndFollowTheCurrentDevice()
    {
        BestiaryTestProgress progress = new();
        progress.Record(new() { Encountered = [28] });
        MenuController menu = Open(progress, out _);
        ControlDevice device = ControlDevice.Keyboard;
        ControlsProfile controls = ControlsProfile.CreateDefault()
            .WithBinding(ControlAction.MoveLeft, ControlDevice.Keyboard, new InputChord([Microsoft.Xna.Framework.Input.Keys.J], []), replaceConflicts: true);
        menu.ConnectControls(() => controls, _ => { }, inputDevice: () => device);

        IReadOnlyList<string> keyboard = menu.BestiaryScanData()!.Side!.Hints;
        Assert.Contains("J", keyboard[0]);
        Assert.All(keyboard, hint => Assert.DoesNotContain("{", hint));

        device = ControlDevice.Controller;
        IReadOnlyList<string> controller = menu.BestiaryScanData()!.Side!.Hints;
        Assert.DoesNotContain("J", controller[0]);
        Assert.NotEqual(keyboard[0], controller[0]);
    }

    [Fact]
    public void UnmetEnemiesDoNotOpenAPage()
    {
        BestiaryTestProgress progress = new();
        progress.Record(new() { Encountered = [40] });
        MenuController menu = Create(progress, out _);
        menu.Push(MenuController.BestiaryListScreen);
        menu.SelectEntry(MenuController.BestiaryListScreen, MenuController.BestiaryEntryId(28));
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal(MenuController.BestiaryListScreen, menu.ScreenId);
    }

    private static MenuController Open(BestiaryTestProgress progress, out List<(int Model, int Level)> reads, params int[] partyLevels)
    {
        MenuController menu = Create(progress, out reads, partyLevels);
        menu.Push(MenuController.BestiaryListScreen);
        menu.SelectEntry(MenuController.BestiaryListScreen, MenuController.BestiaryEntryId(28));
        menu.Navigate(MenuInput.Confirm);
        return menu;
    }

    private static MenuController Create(BestiaryTestProgress progress, out List<(int Model, int Level)> reads, params int[] partyLevels)
    {
        MenuData data = new();
        foreach (int level in partyLevels)
        {
            data.Characters.Add(new MenuCharacter { Id = "character-" + data.Characters.Count, InParty = true, Level = level });
        }
        data.Characters.Add(new MenuCharacter { Id = "reserve", InParty = false, Level = 100 });
        List<(int Model, int Level)> log = [];
        reads = log;
        UiPreferences preferences = new UiPreferences().WithSetting("Bestiary list", "All");
        MenuController menu = new(() => data)
        {
            ReadBestiaryRules = () => BestiaryTestRules.Bundled,
            ReadBestiaryCatalog = () => [BiteBug, Caterchipillar, GlacialEye],
            ReadBestiaryProgress = () => progress.Profile,
            ReadBestiaryScan = (model, level) =>
            {
                log.Add((model, level));
                return new("Scan", "Bite Bug", "A bug.", level, 120, 120, 10, 11, 12, 13, 14, 15, [new("Fire", null, 0)], [new("Poison", null, 0)]);
            }
        };
        menu.ConnectPreferences(() => preferences);
        menu.Open();
        return menu;
    }
}
