using System.Text.Json;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class StatusProgressVisibilityTests
{
    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData(5, "status-renzokuken")]
    [InlineData(11, "status-duel")]
    [InlineData(14, "status-shot")]
    [InlineData(15, "status-blue-magic")]
    [InlineData(16, "status-slot")]
    [InlineData(19, "status-angelo")]
    public void ActualLimitRoutesHideUnknownMoveNamesAndDescriptionsWithoutChangingTheCatalog(int command, string destination)
    {
        MenuData data = new();
        MenuCharacter character = new() { Id = "owner", Name = "Custom name", InParty = true, NativeLimitCommand = command, LimitBreak = "Localized limit" };
        character.LimitMoves.AddRange([
            new MenuLimitMove { Id = "known", Name = "Known technique", Description = "Known description", Learned = true, Stock = command == 14 ? 0 : null },
            new MenuLimitMove { Id = "future", Name = "Future technique", Description = "Future description", Learned = false },
            new MenuLimitMove { Id = "missing", Name = "Missing technique", Description = "Missing description" }
        ]);
        data.Characters.Add(character);
        string original = JsonSerializer.Serialize(data);
        MenuController menu = new(() => data);
        menu.Open("status");
        menu.SelectEntry("status", "status-limit");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("status-limit", menu.ScreenId);
        AssertHidden(menu);
        MenuEntry entry = Assert.Single(menu.Entries, entry => entry.Destination == destination);
        menu.SelectEntry(menu.ScreenId, entry.Id);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal(destination, menu.ScreenId);
        MenuEntry known = Assert.Single(menu.Entries, entry => entry.Id == "known");
        Assert.Equal("Known description", known.Help);
        Assert.Equal(command == 5 ? 3 : 1, menu.Entries.Count);
        AssertHidden(menu);
        UiView view = menu.BuildView();
        UiColumnPicker moves = Assert.Single(Descendants(view.Root).OfType<UiColumnPicker>());
        Assert.Equal(command == 5 ? 3 : 1, moves.Children.Count);
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("status-limit", menu.ScreenId);
        AssertHidden(menu);
        Assert.Equal(original, JsonSerializer.Serialize(data));
    }

    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    public void UnknownTrainingAndLockedAngelWingDoNotLeakThroughOverviewOrDirectPages(bool? available)
    {
        MenuCharacter character = new() { Id = "rinoa", InParty = true, NativeLimitCommand = 19, LimitBreak = "Combine" };
        character.LimitMoves.Add(new MenuLimitMove { Id = "future", Name = "Future technique", Description = "Future description", Learned = false, TrainingAvailable = available });
        character.LimitSettings["Angel Wing"] = "Unavailable";
        if (available.HasValue)
        {
            character.LimitAvailability["Angel Wing"] = available.Value;
        }
        MenuData data = new();
        data.Characters.Add(character);
        MenuController menu = new(() => data);
        foreach (string screen in new[] { "status-limit", "status-angelo", "status-angel-wing" })
        {
            menu.Open(screen);
            Assert.Empty(menu.Entries);
            AssertHidden(menu);
            BattleUiTests.TestCanvas canvas = new();
            menu.BuildView().Draw(canvas, menu.CreateTheme());
            Assert.DoesNotContain(canvas.Texts, text => text.Contains("Angel Wing", StringComparison.Ordinal) || text.Contains("Angelo", StringComparison.Ordinal));
        }
    }

    [Trait("Category", "GameplayRegression")]
    [Fact]
    public void PositivelyUnlockedTrainingRemainsVisible()
    {
        MenuCharacter character = new() { Id = "rinoa", InParty = true, NativeLimitCommand = 19, LimitBreak = "Combine" };
        character.LimitMoves.Add(new MenuLimitMove { Id = "training", Name = "Known training", Description = "Known training description", Learned = false, TrainingAvailable = true });
        MenuData data = new();
        data.Characters.Add(character);
        MenuController menu = new(() => data);
        menu.Open("status-angelo");
        Assert.Equal("training", Assert.Single(menu.Entries).Id);
        Assert.True(menu.Entries[0].Enabled);
    }

    [Trait("Category", "GameplayRegression")]
    [Fact]
    public void StatsAndInformationDrawTheirDistinctRecordedFacts()
    {
        MenuCharacter character = new() { Id = "owner", Name = "Custom name", InParty = true, Weapon = "Custom weapon", Experience = 1234, NextLevelExperience = 321 };
        string[] stats = ["Str", "Vit", "Mag", "Spr", "Spd", "Luck", "Eva", "Hit"];
        for (int index = 0; index < stats.Length; index++)
        {
            character.Stats[stats[index]] = 41 + index;
            character.Junctions[stats[index]] = $"Equipped spell {index}";
        }
        MenuData data = new();
        data.Characters.Add(character);
        MenuController menu = new(() => data);
        foreach (string screen in new[] { "status-stats", "status-info" })
        {
            menu.Open(screen);
            BattleUiTests.TestCanvas canvas = new();
            menu.BuildView().Draw(canvas, menu.CreateTheme());
            if (screen == "status-stats")
            {
                Assert.All(stats, stat => Assert.Contains(stat, canvas.Texts));
                Assert.All(character.Stats, stat => Assert.Contains(stat.Value.ToString() + (stat.Key is "Eva" or "Hit" ? "%" : ""), canvas.Texts));
                Assert.All(character.Junctions.Values, spell => Assert.Contains(spell, canvas.Texts));
                Assert.DoesNotContain("Custom weapon", canvas.Texts);
            }
            else
            {
                Assert.Contains("Custom weapon", canvas.Texts);
                Assert.Contains(canvas.Texts, text => text.Contains("1234", StringComparison.Ordinal));
                Assert.Contains(canvas.Texts, text => text.Contains("321", StringComparison.Ordinal));
                Assert.DoesNotContain("Equipped spell 0", canvas.Texts);
            }
        }
    }

    [Trait("Category", "GameplayRegression")]
    [Fact]
    public void MixedFamiliesUseTheirOwnProgressAndKeepActionsOnTheAssignedCharacter()
    {
        MenuCharacter assigned = new() { Id = "custom-owner", Name = "Custom name", InParty = true, LimitBreak = "Localized Duel / Angel Wing / Combine" };
        MenuCharacter duel = new() { Id = assigned.Id, NativeLimitCommand = 11, LimitFamily = BattleLimitFamily.Duel, LimitBreak = "Localized Duel" };
        duel.LimitMoves.Add(new MenuLimitMove { Id = "known-duel", Name = "Known technique", Description = "Known description", Learned = true });
        duel.LimitMoves.Add(new MenuLimitMove { Id = "future", Name = "Future technique", Description = "Future description", Learned = false });
        MenuCharacter combine = new() { Id = assigned.Id, NativeLimitCommand = 19, LimitFamily = BattleLimitFamily.Combine, LimitBreak = "Localized Combine" };
        combine.LimitSettings["Angelo name"] = "Comet";
        combine.LimitMoves.Add(new MenuLimitMove { Id = "limit-2", Name = "Known training", Description = "Training description", Learned = false, TrainingAvailable = true });
        MenuCharacter wing = new() { Id = assigned.Id, LimitFamily = BattleLimitFamily.AngelWing, LimitBreak = "Angel Wing" };
        wing.LimitAvailability["Angel Wing"] = false;
        assigned.LimitSources.AddRange([duel, combine, wing]);
        MenuData data = new();
        data.Characters.Add(assigned);
        data.SupportedActions.Add("angelo-learn");
        List<MenuAction> actions = [];
        MenuController menu = new(() => data, actions.Add);
        menu.Open("status-limit");
        Assert.Equal(new[] { "status-duel", "status-angelo" }, menu.Entries.Select(entry => entry.Destination));
        AssertHidden(menu);
        BattleUiTests.TestCanvas overview = new();
        menu.BuildView().Draw(overview, menu.CreateTheme());
        Assert.DoesNotContain(overview.Texts, text => text.Contains("Angel Wing", StringComparison.Ordinal));
        menu.SelectEntry("status-limit", "status-angelo");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("limit-2", Assert.Single(menu.Entries).Id);
        UiView view = menu.BuildView();
        Assert.Contains(Descendants(view.Root).OfType<UiImage>(), image => image.Source?.Kind == UiImageKind.AngeloPortrait);
        UiColumnPicker moves = Assert.Single(Descendants(view.Root).OfType<UiColumnPicker>(), list => list.Id == "angelo-abilities");
        UiElement training = Assert.Single(moves.Children);
        view.Pointer(training.Bounds.X + training.Bounds.Width / 2, training.Bounds.Y + training.Bounds.Height / 2, true);
        MenuAction action = Assert.Single(actions);
        Assert.Equal("angelo-learn", action.Kind);
        Assert.Equal(assigned.Id, action.TargetId);
        Assert.Equal("limit-2", action.SubjectId);
    }

    [Trait("Category", "GameplayRegression")]
    [Fact]
    public void ShotShowsPositiveStockWithoutDiscoveryFactsAndKeepsDiscoveredEmptyStocks()
    {
        MenuCharacter character = new() { Id = "irvine", InParty = true, NativeLimitCommand = 14, LimitBreak = "Localized Shot" };
        character.LimitMoves.AddRange([
            new MenuLimitMove { Id = "positive", Name = "Stocked shot", Description = "Stocked description", Stock = 7 },
            new MenuLimitMove { Id = "discovered", Name = "Discovered shot", Description = "Discovered description", Learned = true, Stock = 0 },
            new MenuLimitMove { Id = "future", Name = "Future technique", Description = "Future description", Learned = false, Stock = 0 }
        ]);
        MenuData data = new();
        data.Characters.Add(character);
        MenuController menu = new(() => data);
        menu.Open("status-shot");
        Assert.Equal(new[] { "positive", "discovered" }, menu.Entries.Select(entry => entry.Id));
        AssertHidden(menu);
        menu.Navigate(MenuInput.Down);
        BattleUiTests.TestCanvas canvas = new();
        menu.BuildView().Draw(canvas, menu.CreateTheme());
        Assert.Contains("Discovered description", canvas.Texts);
        Assert.DoesNotContain("Stocked description", canvas.Texts);
    }

    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData(0, 100)]
    [InlineData(1, 150)]
    [InlineData(9, 100)]
    [InlineData(16, 100)]
    [InlineData(16, 150)]
    public void TechniqueColumnsExposeAllNamesAndUpdateHelpForEveryInputRoute(int count, int scale)
    {
        MenuCharacter owner = new() { Id = "owner", Name = "Custom name", InParty = true, NativeLimitCommand = 15, LimitBreak = "Localized Blue Magic" };
        for (int index = 0; index < count; index++)
        {
            owner.LimitMoves.Add(new MenuLimitMove { Id = $"move-{index}", Name = $"Technique {index:D2}", Description = $"Description {index:D2}", Learned = true });
        }
        MenuData data = new();
        data.Settings["Text scale"] = scale + "%";
        data.Characters.Add(owner);
        MenuController menu = new(() => data);
        menu.Open("status-blue-magic");
        UiView view = menu.BuildView();
        UiColumnPicker picker = Assert.Single(Descendants(view.Root).OfType<UiColumnPicker>());
        Assert.Equal(count, picker.Children.Count);
        Assert.All(picker.Children, row => Assert.True(row.Visible && !row.Bounds.IsEmpty && row.Bounds.Right <= picker.Bounds.Right + 0.01f));
        if (count == 0)
        {
            return;
        }
        AssertHelp(0);
        menu.Navigate(MenuInput.Down);
        AssertHelp(Math.Min(1, count - 1));
        menu.SelectEntry(menu.ScreenId, "move-0");
        menu.Navigate(MenuInput.Right);
        int columnTarget = count > picker.RowCount ? picker.RowCount : 0;
        AssertHelp(columnTarget);
        menu.Navigate(MenuInput.Left);
        AssertHelp(0);
        view = menu.BuildView();
        picker = Assert.Single(Descendants(view.Root).OfType<UiColumnPicker>());
        UiElement last = picker.Children[^1];
        view.Pointer(last.Bounds.X + last.Bounds.Width / 2, last.Bounds.Y + last.Bounds.Height / 2, false);
        AssertHelp(count - 1);
        Assert.Equal("status-blue-magic", menu.ScreenId);

        void AssertHelp(int index)
        {
            Assert.Equal($"move-{index}", menu.SelectedEntry?.Id);
            UiView current = menu.BuildView();
            Assert.Equal($"move-{index}", current.FocusedElement?.Id);
            UiLabel help = Assert.Single(Descendants(current.Root).OfType<UiLabel>(), label => label.Id == "status-help");
            Assert.Equal($"Description {index:D2}", help.Text);
        }
    }

    [Trait("Category", "GameplayRegression")]
    [Fact]
    public void CharacterPagingReconcilesFamilyRoutesAndBackHistory()
    {
        MenuData data = new();
        MenuCharacter blue = new() { Id = "blue", InParty = true, NativeLimitCommand = 15, LimitBreak = "Blue Magic" };
        blue.LimitMoves.Add(new MenuLimitMove { Id = "blue-known", Name = "Known technique", Description = "Known description", Learned = true });
        MenuCharacter duel = new() { Id = "duel", InParty = true, NativeLimitCommand = 11, LimitBreak = "Duel" };
        duel.LimitMoves.Add(new MenuLimitMove { Id = "duel-known", Name = "Duel technique", Description = "Duel description", Learned = true });
        MenuCharacter missing = new() { Id = "missing", InParty = true, NativeLimitCommand = 15, LimitBreak = "Blue Magic" };
        missing.LimitMoves.Add(new MenuLimitMove { Id = "future", Name = "Future technique", Description = "Future description" });
        data.Characters.AddRange([blue, duel, missing]);
        MenuController menu = new(() => data);
        menu.Open("status");
        menu.SelectEntry("status", "status-limit");
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("status-blue-magic", menu.ScreenId);
        menu.Navigate(MenuInput.PageRight);
        Assert.Equal("duel", menu.Character?.Id);
        Assert.Equal("status-limit", menu.ScreenId);
        Assert.Equal("status-duel", Assert.Single(menu.Entries).Destination);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("status-duel", menu.ScreenId);
        menu.Navigate(MenuInput.PageRight);
        Assert.Equal("missing", menu.Character?.Id);
        Assert.Equal("status-limit", menu.ScreenId);
        Assert.Empty(menu.Entries);
        AssertHidden(menu);
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("status", menu.ScreenId);
    }

    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData("fr")]
    [InlineData("de")]
    [InlineData("it")]
    [InlineData("es")]
    [InlineData("ja")]
    [InlineData("ru")]
    public void StatusHeadingsHelpAndEmptyStateUseTheActiveLocale(string language)
    {
        MenuData data = new();
        data.Characters.Add(new MenuCharacter { Id = "owner", InParty = true, NativeLimitCommand = 15, LimitBreak = "Blue Magic" });
        MenuController menu = new(() => data);
        menu.ConnectLocalizationText((_, original) => original, () => language);
        menu.Open("status-stats");
        BattleUiTests.TestCanvas stats = new();
        menu.BuildView().Draw(stats, menu.CreateTheme());
        string heading = menu.SystemText("ui.register.entry.help.stats", "Stats");
        string help = menu.SystemText("ui.register.entry.help.view.stats.and.equipped.junctions", "View stats and equipped junctions.");
        Assert.NotEqual("Stats", heading);
        Assert.NotEqual("View stats and equipped junctions.", help);
        Assert.Contains(heading, stats.Texts);
        Assert.Contains(help, stats.Texts);
        menu.Open("status-blue-magic");
        BattleUiTests.TestCanvas empty = new();
        menu.BuildView().Draw(empty, menu.CreateTheme());
        string message = menu.SystemText("status.limit.no-known-techniques", "No known techniques.");
        Assert.NotEqual("No known techniques.", message);
        Assert.Contains(message, empty.Texts);
        Assert.Empty(menu.Entries);
    }

    private static void AssertHidden(MenuController menu)
    {
        Assert.DoesNotContain(menu.Entries, entry => entry.Label.Contains("Future", StringComparison.Ordinal) || entry.Label.Contains("Missing", StringComparison.Ordinal) || entry.Help.Contains("Future", StringComparison.Ordinal) || entry.Help.Contains("Missing", StringComparison.Ordinal));
        BattleUiTests.TestCanvas canvas = new();
        menu.BuildView().Draw(canvas, menu.CreateTheme());
        Assert.DoesNotContain(canvas.Texts, text => text.Contains("Future", StringComparison.Ordinal) || text.Contains("Missing", StringComparison.Ordinal));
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
