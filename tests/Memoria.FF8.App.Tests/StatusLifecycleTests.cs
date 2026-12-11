using System.Text.Json;
using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class StatusLifecycleTests
{
    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReadOnlyRenzokukenDrawsRecordedOrUnavailableOptionsWithoutLosingWeaponFinishers(bool recorded)
    {
        MenuData data = new();
        MenuCharacter owner = new() { Id = "owner", InParty = true, NativeLimitCommand = 5, LimitBreak = "Renzokuken" };
        owner.LimitMoves.Add(new MenuLimitMove { Id = "finisher-0", Name = "Known finisher", Description = "Known description", Learned = true });
        owner.LimitMoves.Add(new MenuLimitMove { Id = "finisher-1", Name = "Future finisher", Description = "Future description", Learned = false });
        if (recorded)
        {
            owner.LimitToggles["Auto"] = true;
            owner.LimitToggles["Indicator"] = false;
        }
        data.Characters.Add(owner);
        string before = JsonSerializer.Serialize(data);
        List<MenuAction> writes = [];
        MenuController menu = new(() => data, writes.Add);
        menu.Open("status-renzokuken");
        Assert.Equal(new[] { "Auto", "Indicator", "finisher-0" }, menu.Entries.Select(entry => entry.Id));
        Assert.All(menu.Entries, entry => Assert.Null(entry.Action));
        BattleUiTests.TestCanvas canvas = new();
        UiView view = menu.BuildView();
        view.Draw(canvas, menu.CreateTheme());
        Assert.Contains("Known finisher", canvas.Texts);
        Assert.DoesNotContain("Future finisher", canvas.Texts);
        foreach (string setting in new[] { "Auto", "Indicator" })
        {
            string summary = menu.FormatSystemText("limit.setting.summary", "{0}   {1}", menu.LimitSettingLabel(setting), menu.LimitToggleText(owner, setting));
            Assert.Contains(summary, canvas.Texts);
        }
        menu.Navigate(MenuInput.Confirm);
        view = menu.BuildView();
        UiButton indicator = Assert.Single(Descendants(view.Root).OfType<UiButton>(), button => button.Id == "Indicator");
        view.Pointer(indicator.Bounds.X + indicator.Bounds.Width / 2, indicator.Bounds.Y + indicator.Bounds.Height / 2, true);
        Assert.Empty(writes);
        Assert.Equal(before, JsonSerializer.Serialize(data));
        Assert.Equal("status-renzokuken", menu.ScreenId);
    }

    [Trait("Category", "GameplayRegression")]
    [Fact]
    public void RefreshRetainsKnownTechniqueAndMessagesThenCancelsAnInvalidAngeloConfirmation()
    {
        MenuData data = Blue("a", "b");
        List<MenuAction> writes = [];
        MenuController menu = new(() => data, writes.Add);
        menu.Open("status-blue-magic");
        menu.SelectEntry(menu.ScreenId, "b");
        menu.Execute(new MenuAction("unsupported-status-action"));
        string feedback = menu.Message;
        data = Blue("new", "a", "b");
        menu.InvalidateLiveData();
        Assert.Equal("b", menu.SelectedEntry?.Id);
        Assert.Equal("b", menu.BuildView().FocusedElement?.Id);
        Assert.Equal(feedback, menu.Message);
        data = Blue("a");
        menu.InvalidateLiveData();
        Assert.Equal("a", menu.SelectedEntry?.Id);
        data = Angelo(true);
        menu.Open("status-angelo");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("status-angelo-warning", menu.ScreenId);
        menu.SelectEntry(menu.ScreenId, "yes");
        data = Angelo(true);
        menu.InvalidateLiveData();
        Assert.Equal("status-angelo-warning", menu.ScreenId);
        Assert.Equal("yes", menu.SelectedEntry?.Id);
        MenuNavigationState savedWarning = menu.CaptureNavigation();
        Assert.Equal("owner", savedWarning.CharacterId);
        MenuNavigationState legacyWarning = savedWarning with { CharacterId = "" };
        List<MenuAction> restoredWrites = [];
        MenuController restored = new(() => data, restoredWrites.Add);
        restored.RestoreNavigation(legacyWarning);
        restored.Navigate(MenuInput.Confirm);
        MenuAction restoredAction = Assert.Single(restoredWrites);
        Assert.Equal("angelo-learn", restoredAction.Kind);
        Assert.Equal("limit-0", restoredAction.SubjectId);
        Assert.Equal("owner", restoredAction.TargetId);
        List<MenuAction> missingWrites = [];
        MenuController missingOwner = new(() => data, missingWrites.Add);
        missingOwner.RestoreNavigation(savedWarning with { CharacterId = "missing-owner" });
        missingOwner.Navigate(MenuInput.Confirm);
        Assert.Empty(missingWrites);
        Assert.Equal("status-limit", missingOwner.ScreenId);
        data = Angelo(false);
        menu.InvalidateLiveData();
        Assert.Equal("status-limit", menu.ScreenId);
        Assert.Equal("", menu.PendingAngeloMove);
        Assert.Empty(writes);
        data = Angelo(true);
        menu.Open("status-angelo");
        menu.Navigate(MenuInput.Confirm);
        menu.Execute(new MenuAction("select-character", "other"));
        Assert.Equal("status-limit", menu.ScreenId);
        Assert.Equal("", menu.PendingAngeloMove);
        Assert.Empty(writes);

        static MenuData Blue(params string[] ids)
        {
            MenuData result = new();
            MenuCharacter character = new() { Id = "owner", NativeLimitCommand = 15, LimitBreak = "Blue Magic", InParty = true };
            foreach (string id in ids)
            {
                character.LimitMoves.Add(new MenuLimitMove { Id = id, Name = id, Description = "Description " + id, Learned = true });
            }
            result.Characters.Add(character);
            return result;
        }

        static MenuData Angelo(bool learned)
        {
            MenuData result = new();
            MenuCharacter character = new() { Id = "owner", NativeLimitCommand = 19, LimitBreak = "Combine", InParty = true };
            character.LimitMoves.Add(new MenuLimitMove { Id = "limit-0", Name = "Known ability", Description = "Known description", Learned = learned, TrainingAvailable = true });
            result.Characters.Add(character);
            result.Characters.Add(new MenuCharacter { Id = "other", NativeLimitCommand = 15, LimitBreak = "Blue Magic", InParty = true });
            result.SupportedActions.Add("angelo-learn");
            return result;
        }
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
    public void EnlargedStatusHeaderFitsLocalizedWindowNamesOnceAtTheLeftAcrossSections(string language)
    {
        foreach (MenuPresentation presentation in new[] { MenuPresentation.Classic, MenuPresentation.Vector })
        {
            MenuData data = new();
            data.Settings["Text scale"] = "150%";
            MenuCharacter owner = new() { Id = "owner", Name = "Selected owner", InParty = true, NativeLimitCommand = 15, LimitBreak = "Blue Magic" };
            owner.LimitMoves.Add(new MenuLimitMove { Id = "known", Name = "Known technique", Description = "Known effect", Learned = true });
            data.Characters.Add(owner);
            MenuController menu = new(() => data) { Presentation = presentation };
            menu.ConnectLocalizationText((_, original) => original, () => language);
            (float Left, float Top)? anchors = null;
            foreach (string screen in new[] { "status-stats", "status-info", "status-limit" })
            {
                menu.Open(screen);
                BattleUiTests.TestCanvas canvas = new();
                UiView view = menu.BuildView();
                view.Draw(canvas, menu.CreateTheme());
                UiLabel title = Assert.Single(Descendants(view.Root).OfType<UiLabel>(), label => label.Id == "status-title");
                UiSize measured = title.Measure(new UiSize(float.PositiveInfinity, float.PositiveInfinity));
                Assert.True(measured.Width <= title.Bounds.Width + 0.01f, title.Text);
                Assert.True(measured.Height <= title.Bounds.Height + 0.01f, title.Text);
                UiElement shell = Assert.Single(Descendants(view.Root), element => element.Id == "status-composition");
                UiElement header = Assert.Single(Descendants(shell), element => element.Id == "status-header");
                UiElement help = Assert.Single(Descendants(header), element => element.Id == "status-help");
                UiElement body = Assert.Single(Descendants(shell), element => element.Id == "status-body");
                Assert.Equal(header.Bounds.X, title.Bounds.X, 3);
                Assert.Equal(header.Bounds.Y, title.Bounds.Y, 3);
                UiElement headingArea = Assert.Single(Descendants(header), element => element.Id == "status-title-scroll");
                Assert.Single(Descendants(headingArea).OfType<UiLabel>(), label => label.Text == title.Text);
                Assert.Contains(title.Text, canvas.Texts);
                Assert.DoesNotContain("HELP", canvas.Texts);
                Assert.True(title.Bounds.Intersect(help.Bounds).IsEmpty, title.Text);
                Assert.True(title.Bounds.Bottom <= header.Bounds.Bottom, title.Text);
                Assert.True(header.Bounds.Bottom <= body.Bounds.Y, title.Text);
                UiElement hero = Assert.Single(Descendants(shell), element => element.Id == "status-hero");
                UiElement footer = Assert.Single(Descendants(shell), element => element.Id == "status-footer");
                Assert.Equal(footer.Bounds.Right, hero.Bounds.Right, 3);
                Assert.DoesNotContain(Descendants(hero).OfType<UiLabel>(), label => label.Text == title.Text && label.Id is not ("status-name" or "status-vitals"));
                Assert.True(hero.Bounds.Intersect(help.Bounds).IsEmpty);
                if (anchors is { } previous)
                {
                    Assert.Equal(previous.Left, title.Bounds.X, 3);
                    Assert.Equal(previous.Top, title.Bounds.Y, 3);
                }
                anchors = (title.Bounds.X, title.Bounds.Y);
            }
        }
    }

    [Trait("Category", "GameplayRegression")]
    [Fact]
    public void StretchedPickerReclaimsAvailableLeadingColumnsWithoutLosingFocusedTechnique()
    {
        UiColumnPicker picker = new() { RowHeight = 20, MaximumRows = 2, StretchColumns = true, InitialIndex = 3 };
        for (int index = 0; index < 4; index++)
        {
            picker.Add(new UiButton { Id = $"move-{index}" }, new UiLabel { Text = $"Technique {index}" }, new UiLabel());
        }
        UiView view = new(picker) { DesignWidth = 200, DesignHeight = 40, ViewportMode = UiViewportMode.Expand };
        view.Resize(200, 40);
        Assert.Equal(1, picker.FirstVisibleColumn);
        Assert.True(view.Focus(picker.Children[3]));
        view.Resize(400, 40);
        Assert.Equal(0, picker.FirstVisibleColumn);
        Assert.All(picker.Children, row => Assert.True(row.Visible));
        Assert.Equal("move-3", view.FocusedElement?.Id);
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
