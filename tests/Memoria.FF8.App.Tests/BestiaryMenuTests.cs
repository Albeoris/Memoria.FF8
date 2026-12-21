using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class BestiaryMenuTests
{
    private static readonly BestiaryMenuEnemy BiteBug = new(28, "Bite Bug", [new(1, "Fire"), new(4, "Blizzard")], ["Potion", "M-Stone Piece"], ["Phoenix Down"]);
    private static readonly BestiaryMenuEnemy GlacialEye = new(40, "Glacial Eye", [new(4, "Blizzard")], [], ["Potion"]);

    [Fact]
    public void BestiarySitsBetweenSwitchAndCard()
    {
        MenuController menu = new();
        menu.Open("main", true);
        string[] ids = menu.Entries.Select(entry => entry.Id).ToArray();
        int bestiary = Array.IndexOf(ids, "bestiary");
        Assert.True(bestiary > 0, string.Join(", ", ids));
        Assert.Equal("switch", ids[bestiary - 1]);
        Assert.Equal("card", ids[bestiary + 1]);
        Assert.Equal("Bestiary", menu.Entries[bestiary].Label);
    }

    [Fact]
    public void UnmetEnemiesStayHiddenAndProgressRevealsDetails()
    {
        BestiaryProfile progress = new();
        progress.Record(new() { Encountered = [28], Defeated = [28, 28, 28], Draws = [new(28, 1)] });
        UiPreferences preferences = new();
        MenuController menu = Create(progress, () => preferences);
        menu.Open("bestiary");

        Assert.Equal(["Bite Bug", "???"], menu.Entries.Select(entry => entry.Label));
        Assert.Equal("Defeated 3", menu.Entries[0].Help);

        menu.SelectEntry("bestiary", MenuController.BestiaryEntryId(28));
        Assert.Equal(
        [
            "Bite Bug",
            "Defeated: 3 / 10",
            "Draw: Fire, ???",
            "Drops: ??? (defeat 7 more)",
            "Mug: ??? (Mug this enemy to reveal)",
            "Scan: Not yet (reveals the 3D model)"
        ], menu.CurrentScreen.Details(menu));

        menu.SelectEntry("bestiary", MenuController.BestiaryEntryId(40));
        Assert.Equal(["???", "Encounter this enemy to add it to the Bestiary."], menu.CurrentScreen.Details(menu));
    }

    [Fact]
    public void DefeatsMugsAndScansUnlockTheirLines()
    {
        BestiaryProfile progress = new();
        progress.Record(new() { Encountered = [28, 40], Scanned = [28], Defeated = [28, 28, 28, 28, 28, 40], Mugged = [28, 40], Draws = [new(28, 1), new(28, 4)] });
        UiPreferences preferences = new UiPreferences().WithSetting("Bestiary item reveal", "5");
        MenuController menu = Create(progress, () => preferences);
        menu.Open("bestiary");

        menu.SelectEntry("bestiary", MenuController.BestiaryEntryId(28));
        Assert.Equal(
        [
            "Bite Bug",
            "Defeated: 5",
            "Draw: Fire, Blizzard",
            "Drops: Potion, M-Stone Piece",
            "Mug: Phoenix Down",
            "Scan: Done"
        ], menu.CurrentScreen.Details(menu));

        menu.SelectEntry("bestiary", MenuController.BestiaryEntryId(40));
        IReadOnlyList<string> eye = menu.CurrentScreen.Details(menu);
        Assert.Equal("Defeated: 1 / 5", eye[1]);
        Assert.Equal("Draw: ???", eye[2]);
        Assert.Equal("Drops: ??? (defeat 4 more)", eye[3]);
        Assert.Equal("Mug: Potion", eye[4]);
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
    public void RevealSettingDefaultsToTenAndOnlyAcceptsItsChoices()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            Assert.Equal(10, UiPreferences.Load(path).BestiaryRevealDefeats);
            File.WriteAllText(path, """{"MusicVolume":75}""");
            UiPreferences preferences = UiPreferences.Load(path);
            Assert.Equal(10, preferences.BestiaryRevealDefeats);
            MenuData data = new();
            MenuController menu = new(() => data, action =>
            {
                preferences = preferences.WithInstallationSetting(action.SubjectId, action.Value, activeGame: false);
                preferences.Save(path);
                data.Settings[action.SubjectId] = action.Value;
            });
            menu.ConnectPreferences(() => preferences);
            menu.PopulateHostSettingValues(data, ["Bestiary item reveal"]);
            menu.Open("config-interface");
            MenuSetting setting = Assert.Single(MenuSettings.Definitions, item => item.Id == "Bestiary item reveal");
            UiChoiceRow row = Assert.Single(Descendants(menu.BuildView().Root).OfType<UiChoiceRow>(), item => item.Id == setting.Id);
            Assert.Equal(["1 defeat", "5 defeats", "10 defeats", "20 defeats"], row.Items);
            Assert.Equal(2, row.SelectedIndex);
            foreach (int expected in new[] { 20, 1, 5, 10 })
            {
                menu.Execute(menu.Entries.Single(item => item.Id == setting.Id).Action!);
                UiPreferences saved = UiPreferences.Load(path);
                Assert.Equal(expected, saved.BestiaryRevealDefeats);
                Assert.Equal(75, saved.MusicVolume);
            }
            Assert.Throws<ArgumentException>(() => preferences.WithSetting(setting.Id, "3"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static MenuController Create(BestiaryProfile progress, Func<UiPreferences> preferences)
    {
        MenuData data = new();
        MenuController menu = new(() => data) { ReadBestiaryCatalog = () => [BiteBug, GlacialEye], ReadBestiaryProgress = () => progress };
        menu.ConnectPreferences(preferences);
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
