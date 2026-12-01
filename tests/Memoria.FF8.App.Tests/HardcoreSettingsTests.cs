using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class HardcoreSettingsTests
{
    [Theory]
    [InlineData("new-game-options")]
    [InlineData("config-combat")]
    public void Hardcore_requires_confirmation_and_cancel_preserves_values(string screen)
    {
        MenuData data = new();
        data.SupportedActions.Add("config");
        data.Settings["Difficulty"] = "Hard";
        List<MenuAction> applied = [];
        MenuController menus = new(() => data, action =>
        {
            applied.Add(action);
            data.Settings[action.SubjectId] = action.Value;
        });
        menus.Open(screen);
        menus.Navigate(MenuInput.Right);
        Assert.Equal("hardcore-confirm", menus.ScreenId);
        Assert.Equal("no", menus.SelectedEntry!.Id);
        Assert.Empty(applied);
        Assert.Equal("Hard", data.Settings["Difficulty"]);
        Assert.Contains(screen == "new-game-options" ? "until Begin" : "cannot be disabled", menus.CurrentScreen.Help);
        Assert.All(GameplayPreferences.NewGameOptions.Where(option => option.RequiredOnHardcore), option =>
        {
            string label = option.Label == "Infinite magic" ? "Spend spell uses instead of stock" : MagicUiText.SettingLabel(option.Label);
            Assert.Contains(label + ": On (locked)", menus.CurrentScreen.Details(menus));
        });
        menus.Navigate(MenuInput.Cancel);
        Assert.Equal(screen, menus.ScreenId);
        Assert.Equal("Difficulty", menus.SelectedEntry!.Id);
        menus.Execute(new("hardcore-confirm"));
        Assert.Empty(applied);
        UiChoiceRow difficulty = Descendants(menus.BuildView().Root).OfType<UiChoiceRow>().Single(row => row.Id == "Difficulty");
        difficulty.Pointer(difficulty.ValueBounds.Right - 1, difficulty.ValueBounds.Y + difficulty.ValueBounds.Height / 2);
        Assert.Equal("hardcore-confirm", menus.ScreenId);
        menus.Navigate(MenuInput.Confirm);
        Assert.Equal(screen, menus.ScreenId);
        Assert.Empty(applied);
        menus.Navigate(MenuInput.Right);
        menus.Navigate(MenuInput.Down);
        menus.Navigate(MenuInput.Confirm);
        Assert.Equal(screen, menus.ScreenId);
        Assert.Equal("Hardcore", Assert.Single(applied).Value);
        menus.Execute(new("hardcore-confirm"));
        Assert.Single(applied);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Confirmation_shows_the_effective_Hardcore_settings(bool newGamePlus)
    {
        MenuData data = new();
        data.SupportedActions.Add("config");
        data.Settings["Difficulty"] = "Normal";
        data.Settings["Triple Triad width"] = "5";
        data.Settings["Triple Triad height"] = "3";
        data.Settings["Triple Triad blocked cells"] = "1";
        data.Settings["Triple Triad Random redraws"] = "3";
        data.Settings["Triple Triad assistance"] = "Hand";
        MenuController menus = new(() => data, _ => { }) { HasNewGamePlusLevelRules = () => newGamePlus };
        menus.Open("config-combat");
        menus.Execute(new("config", "Difficulty", Value: "Hardcore"));

        IReadOnlyList<string> details = menus.CurrentScreen.Details(menus);
        Assert.Contains("Enemies deal full magic damage.", details);
        Assert.Contains("Random idle rolls are bypassed during enemy turns.", details);
        Assert.Contains("Omega Weapon continues its attack cycle after Potion heals it.", details);
        Assert.Contains("Additional enemies: requests at least 1 in eligible random encounters.", details);
        Assert.Contains("Triple Triad board: 5 × 4 (minimum 4 × 4).", details);
        Assert.Contains("Blocked cells: 2 (minimum 2).", details);
        Assert.Contains("Random redraws: 1 (maximum 1).", details);
        Assert.Contains("Move assistance: Direct (up to Direct).", details);
        Assert.Contains("Level-Based Stat Bonuses: On (locked)", details);
        Assert.Contains("Meltdown: On (locked)", details);
        Assert.Contains("Saving this difficulty requires a Memoria save slot.", details);
        Assert.Equal(!newGamePlus, details.Contains("Enemy level cap: 110. Scaled enemies use the party's average level +10."));
        Assert.Equal(newGamePlus, details.Contains("New Game+ uses the level rules set for its run."));
    }

    [Theory]
    [InlineData(MenuPresentation.Classic, 24, 100, false)]
    [InlineData(MenuPresentation.Classic, 24, 100, true)]
    [InlineData(MenuPresentation.Vector, 24, 100, false)]
    [InlineData(MenuPresentation.Vector, 24, 100, true)]
    [InlineData(MenuPresentation.Classic, 32, 150, false)]
    [InlineData(MenuPresentation.Classic, 32, 150, true)]
    [InlineData(MenuPresentation.Vector, 32, 150, false)]
    [InlineData(MenuPresentation.Vector, 32, 150, true)]
    public void Confirmation_displays_warning_and_every_rule_without_clipping(MenuPresentation presentation, int fontSize, int textScale, bool newGame)
    {
        MenuController menus = new();
        menus.Open(newGame ? "new-game-options" : "config-combat", demo: true);
        menus.Presentation = presentation;
        menus.Data.Settings["Text scale"] = textScale + "%";
        menus.Execute(new("config", "UI font size", Value: fontSize.ToString()));
        menus.Execute(new("config", "Difficulty", Value: "Hardcore"));
        menus.PrepareViewport(1280, 896);
        UiView view = menus.BuildView();
        using SkiaSharp.SKBitmap bitmap = new(1280, 896);
        using BattlePreviewCanvas canvas = new(bitmap);
        view.Draw(canvas, menus.CreateTheme());
        UiScrollPanel scroll = Assert.Single(Descendants(view.Root).OfType<UiScrollPanel>(), pane => pane.Id == "settings-scroll-review");
        UiLabel[] labels = Descendants(scroll).OfType<UiLabel>().ToArray();
        Assert.Equal(menus.CurrentScreen.Details(menus), labels.Select(label => label.Text).ToArray());
        Assert.All(labels, rule => Assert.Equal(UiTextFlow.Wrap, rule.TextFlow));
        foreach (UiLabel label in labels)
        {
            UiSize measured = canvas.MeasureText(label.Text, label.FontSize, label.Bounds.Width, menus.CreateTheme().FontFamily);
            Assert.True(measured.Height <= label.Bounds.Height + 1, $"{label.Text}: {measured.Height} > {label.Bounds.Height}");
        }
        scroll.Offset = scroll.MaximumOffset;
        Assert.True(labels[^1].Bounds.Bottom <= scroll.Bounds.Bottom);
        Assert.Equal("no", view.FocusedElement?.Id);
        Assert.Equal(new[] { "no", "yes" }, Descendants(view.Root).OfType<UiActionSettingRow>().Select(row => row.Id));
    }

    [Fact]
    public void Hardcore_rows_remain_focusable_and_allow_navigation_through_locked_options()
    {
        MenuData data = new();
        data.SupportedActions.Add("config");
        data.Settings["Difficulty"] = "Hardcore";
        data.Settings["Limit once per turn"] = "On";
        List<MenuAction> applied = [];
        MenuController menus = new(() => data, applied.Add);
        menus.Open("config-combat");
        foreach (string id in new[] { "Difficulty", "Battle ATB mode", "Gunblade trigger", "Limit once per turn", "Selphie card Slots", "Invincibility once per battle", "Battle roster size", "Additional enemies" })
        {
            Assert.Equal(id, menus.SelectedEntry!.Id);
            UiView view = menus.BuildView();
            UiElement row = Assert.Single(Descendants(view.Root), row => row.Id == id);
            Assert.Same(row, view.FocusedElement);
            if (row is UiChoiceRow { ReadOnly: true } choice)
            {
                menus.Navigate(MenuInput.Left);
                menus.Navigate(MenuInput.Right);
                menus.Navigate(MenuInput.Confirm);
                choice.Pointer(choice.ValueBounds.Right - 1, choice.Bounds.Y + 1);
            }
            else if (row is UiToggleSettingRow { ReadOnly: true } toggle)
            {
                menus.Navigate(MenuInput.Left);
                menus.Navigate(MenuInput.Right);
                menus.Navigate(MenuInput.Confirm);
                toggle.Pointer(toggle.ValueBounds.Right - 1, toggle.ValueBounds.Y + toggle.ValueBounds.Height / 2);
            }
            menus.Navigate(MenuInput.Down);
        }
        Assert.Empty(applied);
        Assert.Equal("Difficulty", menus.SelectedEntry!.Id);
    }

    private static IEnumerable<UiElement> Descendants(UiElement root)
    {
        yield return root;
        foreach (UiElement child in root.Children)
        {
            foreach (UiElement descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }

    [Fact]
    public void Hardcore_forces_required_rules_and_allows_difficulty_change_only_before_begin()
    {
        UiPreferences defaults = new();
        UiPreferences hardcore = defaults.WithSetting("Difficulty", "Hardcore");
        Assert.Equal(BattleDifficulty.Hardcore, hardcore.Difficulty);
        foreach (NewGameOption option in GameplayPreferences.NewGameOptions.Where(option => option.RequiredOnHardcore))
        {
            var property = typeof(UiPreferences).GetProperty(option.PropertyName);
            if (property is not null)
            {
                Assert.Equal(true, property.GetValue(hardcore));
                Assert.Throws<InvalidOperationException>(() => hardcore.WithSetting(option.Label, "Off"));
            }
        }
        Assert.Throws<InvalidOperationException>(() => hardcore.WithSetting("Difficulty", "Normal"));
        Assert.Throws<InvalidOperationException>(() => hardcore.WithSetting("Difficulty", "Hard"));
        Assert.Equal(BattleDifficulty.Normal, hardcore.WithSetting("Difficulty", "Normal", allowDifficultyChange: true).Difficulty);
        Assert.Equal(BattleDifficulty.Hard, hardcore.WithInstallationSetting("Difficulty", "Hard", activeGame: false, allowDifficultyChange: true).Difficulty);
        Assert.False(hardcore.GuardianFormsEnabled);
        Assert.True(hardcore.WithSetting("GF Transformations", "On").GuardianFormsEnabled);
        Assert.Equal(defaults.AtbMode, hardcore.AtbMode);
        Assert.Equal(defaults.RareCardMarkers, hardcore.RareCardMarkers);
        Assert.Equal(BattleAtbMode.Normal, hardcore.WithSetting("Battle ATB mode", "Classic").AtbMode);
        Assert.True(hardcore.WithSetting("Rare card markers", "On").RareCardMarkers);
    }

    [Theory]
    [InlineData("new-game-options")]
    [InlineData("config-combat")]
    [InlineData("config-magic")]
    [InlineData("config-exploration")]
    public void Hardcore_locks_every_optional_row_and_keeps_exceptions_editable(string screen)
    {
        MenuData data = new();
        data.SupportedActions.Add("config");
        data.Settings["Difficulty"] = "Hardcore";
        foreach (NewGameOption option in GameplayPreferences.NewGameOptions.Where(option => option.RequiredOnHardcore))
        {
            data.Settings[option.Label] = "On";
        }
        MenuController menus = new(() => data, _ => { });
        menus.Open(screen);
        foreach (MenuEntry entry in menus.Entries.Where(entry => NewGameSettings.IsLocked(entry.Id, BattleDifficulty.Hardcore, screen == "new-game-options")))
        {
            Assert.False(entry.Enabled);
            if (screen == "new-game-options")
            {
                Assert.Equal(MenuSettings.Definitions.Single(setting => setting.Id == entry.Id).Description, entry.Help);
            }
            else
            {
                Assert.Contains("permanent", entry.Help);
            }
        }
        foreach (MenuEntry entry in menus.Entries.Where(entry => entry.Id is "Battle ATB mode" or "Rare card markers" or "begin"))
        {
            Assert.True(entry.Enabled);
        }
    }
}
