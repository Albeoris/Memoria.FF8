using Memoria.FF8.GameUi;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class StatusContentLayoutTests
{
    private static readonly string[] BlueMagicNames = ["Laser Eye", "Ultra Waves", "Electrocute", "LV?Death", "Degenerator", "Aqua Breath", "Micro Missiles", "Acid", "Gatling Gun", "Fire Breath", "Bad Breath", "White Wind", "Homing Laser", "Mighty Guard", "Ray-Bomb", "Shockwave Pulsar"];

    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData(MenuPresentation.Classic, 100)]
    [InlineData(MenuPresentation.Vector, 100)]
    [InlineData(MenuPresentation.Classic, 125)]
    [InlineData(MenuPresentation.Vector, 125)]
    public void FullyLearnedBlueMagicUsesFourMeasuredColumnsAndFourRows(MenuPresentation presentation, int textScale)
    {
        MenuData data = CreateData(textScale);
        MenuController menu = new(() => data) { Presentation = presentation };
        menu.Open("status-blue-magic");
        UiView view = Draw(menu);
        UiColumnPicker picker = Assert.Single(Descendants(view.Root).OfType<UiColumnPicker>());
        Assert.Equal(4, picker.RowCount);
        Assert.Equal(16, picker.Children.Count);
        Assert.All(picker.Children, row => Assert.True(row.Visible));
        Assert.Equal(4, picker.Children.Select(row => row.Bounds.X).Distinct().Count());
        Assert.Equal(4, picker.Children.Select(row => row.Bounds.Y).Distinct().Count());
        Assert.All(picker.Children, row => Assert.True(row.Bounds.Right <= picker.Bounds.Right + 0.1f));
        Assert.Equal(BlueMagicNames, picker.Children.Select(row => row.Children.OfType<UiLabel>().First().Text));
        Assert.All(picker.Children, row => Assert.Equal(22 * textScale / 100f, row.Children.OfType<UiLabel>().First().FontSize));
        AssertFocusedTreatment(menu);

        menu.Navigate(MenuInput.Right);
        Assert.Equal("move-4", menu.SelectedEntry?.Id);
        menu.Navigate(MenuInput.Down);
        Assert.Equal("move-5", menu.SelectedEntry?.Id);
        AssertSelectedHelp(menu, "Effect 5");
        AssertFocusedTreatment(menu);
        WheelAt(menu, Assert.Single(Descendants(Draw(menu).Root).OfType<UiColumnPicker>()).Bounds, -120);
        Assert.Equal("move-6", menu.SelectedEntry?.Id);
        AssertSelectedHelp(menu, "Effect 6");

        view = Draw(menu);
        UiButton whiteWind = Descendants(view.Root).OfType<UiButton>().Single(button => button.Id == "move-11");
        PointAt(view, whiteWind.Bounds, activate: false);
        Assert.Equal("move-11", menu.SelectedEntry?.Id);
        AssertSelectedHelp(menu, "Effect 11");
    }

    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData(MenuPresentation.Classic)]
    [InlineData(MenuPresentation.Vector)]
    public void OverviewHasOneVerticalActionPerDestinationAndStateDerivedPreviews(MenuPresentation presentation)
    {
        MenuData data = CreateData(125);
        MenuController menu = new(() => data) { Presentation = presentation };
        menu.Open("status");
        UiView view = Draw(menu);
        UiButton[] choices = Descendants(view.Root).OfType<UiButton>().Where(button => menu.Entries.Any(entry => entry.Id == button.Id)).ToArray();
        Assert.Equal(new[] { "status-stats", "status-info", "status-limit" }, choices.Select(button => button.Id));
        Assert.Equal(3, choices.Select(button => button.Bounds.Y).Distinct().Count());
        Assert.Single(choices.Select(button => button.Bounds.X).Distinct());
        UiLabel[] labels = Descendants(view.Root).OfType<UiLabel>().ToArray();
        Assert.Contains(labels, label => label.Text.Contains("42", StringComparison.Ordinal) && label.Text.Contains("37", StringComparison.Ordinal));
        Assert.Contains(labels, label => label.Text == "Recorded weapon");
        Assert.DoesNotContain(labels, label => label.Text == "Recorded junction");
        AssertFocusedTreatment(menu);

        menu.Navigate(MenuInput.Down);
        Assert.Equal("status-info", menu.SelectedEntry?.Id);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("status-info", menu.ScreenId);
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("status", menu.ScreenId);
        Assert.Equal("status-info", menu.SelectedEntry?.Id);
        menu.SelectEntry("status", "status-limit");
        menu.Navigate(MenuInput.Confirm);
        menu.SelectEntry("status-limit", "status-blue-magic");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("status-blue-magic", menu.ScreenId);
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("status-limit", menu.ScreenId);
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("status", menu.ScreenId);
    }

    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData("status-stats")]
    [InlineData("status-info")]
    public void MeasuredSummaryOverflowScrollsThroughRealInputAndResetsForAnotherSubject(string page)
    {
        MenuData data = CreateData(150);
        MenuCharacter owner = data.Characters[0];
        foreach (string key in new[] { "HP", "Str", "Vit", "Mag", "Spr", "Spd", "Luck", "Eva", "Hit" })
        {
            owner.Junctions[key] = string.Join(" ", Enumerable.Repeat("Long localized equipped spell", 5));
        }
        owner.Commands.AddRange(Enumerable.Range(0, 7).Select(index => $"Recorded command {index}"));
        owner.Abilities.AddRange(Enumerable.Range(0, 12).Select(index => $"Recorded passive ability {index}"));
        data.Characters.Add(new MenuCharacter { Id = "other", Name = "Other owner", InParty = true, Weapon = "Other weapon" });
        MenuController menu = new(() => data);
        menu.Open(page);
        UiView view = Draw(menu, 800, 600);
        UiScrollPanel scroll = ContentScroll(view);
        Assert.Same(scroll, view.FocusedElement);
        Assert.True(scroll.MaximumOffset > 0);
        menu.Navigate(MenuInput.Down);
        Assert.True(scroll.Offset > 0);
        float previous = scroll.Offset;
        WheelAt(menu, scroll.Bounds, -120);
        Assert.True(scroll.Offset > previous);
        menu.Navigate(MenuInput.PageDown);
        Assert.True(scroll.Offset >= previous);

        if (page == "status-info")
        {
            Assert.Contains(Descendants(view.Root).OfType<UiLabel>(), label => label.Text.Contains("Recorded command 6", StringComparison.Ordinal));
            Assert.Contains(Descendants(view.Root).OfType<UiLabel>(), label => label.Text.Contains("Recorded passive ability 11", StringComparison.Ordinal));
        }
        else
        {
            UiGrid table = Descendants(view.Root).OfType<UiGrid>().Single(element => element.Id == "status-stat-table");
            Assert.Equal(30, table.Children.Count);
            Assert.Equal(9, table.Children.Where(element => element.GridRow > 0).Select(element => element.GridRow).Distinct().Count());
            foreach (IGrouping<int, UiElement> column in table.Children.GroupBy(element => element.GridColumn))
            {
                float alignment = column.Key == 1 ? column.First().Bounds.Right : column.First().Bounds.X;
                foreach (UiElement cell in column)
                {
                    float edge = column.Key == 1 ? cell.Bounds.Right : cell.Bounds.X;
                    Assert.InRange(Math.Abs(edge - alignment), 0, 0.01f);
                }
            }
        }

        menu.Navigate(MenuInput.PageRight);
        Assert.Equal("other", menu.Character?.Id);
        Assert.Equal(0, ContentScroll(Draw(menu, 800, 600)).Offset);
        menu.Navigate(MenuInput.PageLeft);
        Assert.Equal("owner", menu.Character?.Id);
        Assert.Equal(0, ContentScroll(Draw(menu, 800, 600)).Offset);
        menu.Navigate(MenuInput.Cancel);
        menu.Open(page);
        Assert.Equal(0, ContentScroll(Draw(menu, 800, 600)).Offset);
    }

    [Trait("Category", "GameplayRegression")]
    [Fact]
    public void LongModdedTechniqueNamesAndCountsRemainReachableWithoutChangingProgress()
    {
        MenuData data = CreateData(150);
        MenuCharacter owner = data.Characters[0];
        owner.LimitMoves.Clear();
        owner.LimitMoves.AddRange(Enumerable.Range(0, 29).Select(index => new MenuLimitMove { Id = $"move-{index}", Name = $"Long localized technique name {index}", Description = $"Effect {index}", Learned = true }));
        owner.LimitMoves.Add(new MenuLimitMove { Id = "hidden", Name = "Hidden future name", Learned = false });
        MenuController menu = new(() => data);
        menu.Open("status-blue-magic");
        UiView view = Draw(menu, 640, 480);
        UiColumnPicker picker = Assert.Single(Descendants(view.Root).OfType<UiColumnPicker>());
        Assert.Contains(picker.Children, row => !row.Visible);
        for (int index = 0; index < 28; index++)
        {
            menu.Navigate(MenuInput.Down);
            view = Draw(menu, 640, 480);
            UiButton focused = Assert.IsType<UiButton>(view.FocusedElement);
            Assert.True(focused.Visible);
            Assert.Equal($"move-{index + 1}", focused.Id);
        }
        AssertSelectedHelp(menu, "Effect 28");
        Assert.DoesNotContain(Descendants(view.Root).OfType<UiLabel>(), label => label.Text.Contains("Hidden future name", StringComparison.Ordinal));
        Assert.All(owner.LimitMoves.Take(29), move => Assert.True(move.Learned));
        Assert.False(owner.LimitMoves[^1].Learned);
    }

    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData("en")]
    [InlineData("fr")]
    [InlineData("de")]
    [InlineData("it")]
    [InlineData("es")]
    [InlineData("ja")]
    [InlineData("ru")]
    public void LearnedCountUsesTheActiveLocaleAndSpansTheWholePicker(string language)
    {
        MenuData data = CreateData(125);
        MenuController menu = new(() => data);
        List<string> keys = [];
        menu.ConnectLocalizationText((key, original) =>
        {
            keys.Add(key);
            return original;
        }, () => language);
        menu.Open("status-blue-magic");
        UiView view = Draw(menu);
        UiLabel count = Assert.Single(Descendants(view.Root).OfType<UiLabel>(), label => label.Id == "status-learned-count");
        UiColumnPicker picker = Assert.Single(Descendants(view.Root).OfType<UiColumnPicker>());
        string translated = SystemTextCatalog.Translate(null, "status.limit.learned-count", "{0} learned", language);
        Assert.Equal(SystemTextCatalog.Format(translated, "{0} learned", 16), count.Text);
        Assert.Contains(SystemTextCatalog.Key("status.limit.learned-count"), keys);
        if (language != "en")
        {
            Assert.NotEqual("16 learned", count.Text);
        }
        Assert.Equal(picker.Bounds.X, count.Bounds.X);
        Assert.Equal(picker.Bounds.Width, count.Bounds.Width);
        Assert.True(count.Bounds.Bottom <= picker.Bounds.Y);
        data.Characters[0].Abilities.Add("--");
        data.Characters[0].AbilityIds.Add("0");
        menu.Open("status-info");
        string empty = SystemTextCatalog.Translate(null, "status.equipment.none", "None equipped", language);
        Assert.Contains(Descendants(Draw(menu).Root).OfType<UiLabel>(), label => label.Text == empty);
        Assert.Contains(SystemTextCatalog.Key("status.equipment.none"), keys);
    }

    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData(15, "status-blue-magic", true)]
    [InlineData(11, "status-duel", true)]
    [InlineData(16, "status-slot", true)]
    [InlineData(19, "status-angelo", true)]
    [InlineData(14, "status-shot", false)]
    [InlineData(5, "status-renzokuken", false)]
    public void LearnedCountExcludesTrainingDiscoveryAmmoAndWeaponAvailability(int command, string screen, bool hasLearnedCount)
    {
        MenuData data = CreateData(100);
        MenuCharacter owner = data.Characters[0];
        owner.NativeLimitCommand = command;
        owner.LimitMoves.Clear();
        owner.LimitMoves.AddRange([
            new MenuLimitMove { Id = "known", Name = "Known move", Learned = true, Stock = command == 14 ? 0 : null },
            new MenuLimitMove { Id = "discovered", Name = "Training or stocked move", Learned = false, TrainingAvailable = true, Stock = command == 14 ? 7 : null },
            new MenuLimitMove { Id = "hidden", Name = "Hidden move", Learned = false }
        ]);
        MenuController menu = new(() => data);
        menu.Open(screen);
        UiView view = Draw(menu);
        UiLabel[] counts = Descendants(view.Root).OfType<UiLabel>().Where(label => label.Id == "status-learned-count").ToArray();
        if (hasLearnedCount)
        {
            Assert.Equal("1 learned", Assert.Single(counts).Text);
        }
        else
        {
            Assert.Empty(counts);
        }
        Assert.DoesNotContain(Descendants(view.Root).OfType<UiLabel>(), label => label.Text == "Hidden move");
        Assert.Equal(7, command == 14 ? owner.LimitMoves[1].Stock : 7);
        Assert.False(owner.LimitMoves[1].Learned);
    }

    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData(MenuPresentation.Classic, 100)]
    [InlineData(MenuPresentation.Vector, 100)]
    [InlineData(MenuPresentation.Classic, 125)]
    [InlineData(MenuPresentation.Vector, 125)]
    [InlineData(MenuPresentation.Classic, 150)]
    [InlineData(MenuPresentation.Vector, 150)]
    public void StatsRightAlignsValuesAndFormatsNativeRatesAsPercentages(MenuPresentation presentation, int scale)
    {
        MenuData data = CreateData(scale);
        data.Characters[0].Stats["Eva"] = 5;
        data.Characters[0].Stats["Hit"] = 255;
        MenuController menu = new(() => data) { Presentation = presentation };
        menu.Open("status-stats");
        UiView view = Draw(menu);
        UiGrid table = Descendants(view.Root).OfType<UiGrid>().Single(element => element.Id == "status-stat-table");
        UiLabel[] values = table.Children.OfType<UiLabel>().Where(label => label.GridColumn == 1).ToArray();
        Assert.All(values, label => Assert.InRange(Math.Abs(label.Bounds.Right - values[0].Bounds.Right), 0, 0.01f));
        Assert.Contains(values, label => label.Text == "1406");
        Assert.Contains(values, label => label.Text == "5%");
        Assert.Contains(values, label => label.Text == "255%");
        Assert.All(values, label => Assert.Equal(UiAlignment.End, label.HorizontalAlignment));
        foreach (UiLabel value in values)
        {
            UiLabel junction = table.Children.OfType<UiLabel>().Single(label => label.GridRow == value.GridRow && label.GridColumn == 2);
            Assert.True(junction.Bounds.X - value.Bounds.Right >= 20 * scale / 100f - 0.01f);
        }
        Assert.All(table.Children.Where(label => label.GridColumn == 0), label => Assert.Equal(default, label.Margin));
    }

    [Trait("Category", "GameplayRegression")]
    [Fact]
    public void InformationAndOverviewOmitOnlySlotsProvedEmptyByTheirNativeIds()
    {
        MenuData data = CreateData(100);
        MenuCharacter owner = data.Characters[0];
        owner.Commands.AddRange(["Attack", "--", "Draw", "--"]);
        owner.CommandIds.AddRange(["0", "3", "0"]);
        owner.Abilities.AddRange(["--", "--"]);
        owner.AbilityIds.AddRange(["0", "0", "0", "0"]);
        string[] commandIds = owner.CommandIds.ToArray();
        string[] abilityIds = owner.AbilityIds.ToArray();
        MenuController menu = new(() => data);
        menu.Open("status-info");
        UiView view = Draw(menu);
        string[] text = Descendants(view.Root).OfType<UiLabel>().Select(label => label.Text).ToArray();
        Assert.Contains("Attack / Draw", text);
        Assert.Contains("None equipped", text);
        Assert.DoesNotContain(text, line => line.Contains("-- / --", StringComparison.Ordinal));
        menu.Open("status");
        Assert.Contains(Descendants(Draw(menu).Root).OfType<UiLabel>(), label => label.Text == "Recorded weapon · Attack · Draw");
        Assert.Equal(commandIds, owner.CommandIds);
        Assert.Equal(abilityIds, owner.AbilityIds);

        owner.AbilityIds[0] = "42";
        menu.InvalidateLiveData();
        menu.Open("status-info");
        Assert.Contains(Descendants(Draw(menu).Root).OfType<UiLabel>(), label => label.Text == "--");
        Assert.Equal(new[] { "--", "--" }, owner.Abilities);

        owner.CommandIds.Clear();
        owner.AbilityIds.Clear();
        owner.Commands.Clear();
        owner.Commands.Add("Imported command");
        owner.Abilities.Clear();
        owner.Abilities.Add("Imported ability");
        menu.InvalidateLiveData();
        menu.Open("status-info");
        UiLabel[] imported = Descendants(Draw(menu).Root).OfType<UiLabel>().ToArray();
        Assert.Contains(imported, label => label.Text == "Imported command");
        Assert.Contains(imported, label => label.Text == "Imported ability");
    }

    private static MenuData CreateData(int textScale)
    {
        MenuData data = new();
        data.Settings["Text scale"] = $"{textScale}%";
        MenuCharacter owner = new() { Id = "owner", Name = "Recorded owner", InParty = true, NativeLimitCommand = 15, LimitBreak = "Blue Magic", MaximumHp = 1406, CurrentHp = 1406, Weapon = "Recorded weapon", Experience = 1234, NextLevelExperience = 321 };
        owner.Stats["Str"] = 42;
        owner.Stats["Mag"] = 37;
        owner.Junctions["HP"] = "Recorded junction";
        owner.LimitMoves.AddRange(BlueMagicNames.Select((name, index) => new MenuLimitMove { Id = $"move-{index}", Name = name, Description = $"Effect {index}", Learned = true }));
        data.Characters.Add(owner);
        return data;
    }

    private static UiView Draw(MenuController menu, int width = 1600, int height = 900)
    {
        UiView view = menu.BuildView();
        view.Resize(width, height);
        view.Draw(new BattleUiTests.TestCanvas { WrapMeasuredText = true }, menu.CreateTheme());
        return view;
    }

    private static UiScrollPanel ContentScroll(UiView view)
    {
        return Descendants(view.Root).OfType<UiScrollPanel>().Single(scroll => scroll.Id == "status-content-scroll");
    }

    private static void AssertSelectedHelp(MenuController menu, string expected)
    {
        Assert.Equal(expected, menu.SelectedEntry?.Help);
        Assert.Contains(Descendants(Draw(menu).Root).OfType<UiLabel>(), label => label.Id == "status-help" && label.Text == expected);
    }

    private static void AssertFocusedTreatment(MenuController menu)
    {
        UiView view = Draw(menu);
        UiButton focused = Assert.IsType<UiButton>(view.FocusedElement);
        UiTheme theme = menu.CreateTheme();
        BattleUiTests.TestCanvas actualRow = new();
        focused.Draw(actualRow, theme);
        BattleUiTests.TestCanvas expected = new();
        theme.Selection(expected, focused.Bounds.Inset(3));
        Assert.NotEmpty(expected.Fills);
        Assert.Equal(expected.Fills, actualRow.Fills);

        UiButton unselected = Descendants(view.Root).OfType<UiButton>().First(button => button.Visible && !button.IsFocused && !button.DrawBackground);
        BattleUiTests.TestCanvas unselectedRow = new();
        unselected.Draw(unselectedRow, theme);
        Assert.Empty(unselectedRow.Fills);

        BattleUiTests.TestCanvas frame = new();
        view.Draw(frame, theme);
        Assert.Contains(frame.Pointers, pointer =>
        {
            (float _, float centerY) = view.ToDesignPoint(pointer.X + pointer.Width / 2, pointer.Y + pointer.Height / 2);
            (float right, float _) = view.ToDesignPoint(pointer.Right, pointer.Y);
            float contentLeft = focused.Children.Where(child => child.Visible).Min(child => child.Bounds.X);
            return Math.Abs(centerY - (focused.Bounds.Y + focused.Bounds.Height / 2)) < 0.01f && right <= contentLeft;
        });
    }

    private static void WheelAt(MenuController menu, UiRect bounds, int delta)
    {
        UiView view = menu.BuildView();
        (int x, int y) = ScreenPoint(view, bounds);
        menu.HandleMenuWheel(x, y, delta);
    }

    private static void PointAt(UiView view, UiRect bounds, bool activate)
    {
        (int x, int y) = ScreenPoint(view, bounds);
        view.Pointer(x, y, activate);
    }

    private static (int X, int Y) ScreenPoint(UiView view, UiRect bounds)
    {
        (float originX, float originY) = view.ToDesignPoint(0, 0);
        (float unitX, float unitY) = view.ToDesignPoint(1, 1);
        return ((int)((bounds.X + bounds.Width / 2 - originX) / (unitX - originX)), (int)((bounds.Y + bounds.Height / 2 - originY) / (unitY - originY)));
    }

    private static IEnumerable<UiElement> Descendants(UiElement element)
    {
        yield return element;
        foreach (UiElement child in element.Children)
        {
            foreach (UiElement descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }
}
