using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class PartyCharacterSelectionTests
{
    [Theory]
    [InlineData("junction", MenuPresentation.Vector)]
    [InlineData("magic", MenuPresentation.Vector)]
    [InlineData("status", MenuPresentation.Vector)]
    [InlineData("junction", MenuPresentation.Classic)]
    [InlineData("magic", MenuPresentation.Classic)]
    [InlineData("status", MenuPresentation.Classic)]
    public void KeyboardReachesReserveCharactersAfterPartyAndWrapsWithoutFillingEmptyPartySlots(string destination, MenuPresentation presentation)
    {
        MenuData data = ReorderedLiveData();
        MenuController controller = new(() => data) { Presentation = presentation };
        controller.Open();
        SelectMainCommand(controller, destination);
        controller.Navigate(MenuInput.Confirm);
        controller.Navigate(MenuInput.Up);
        UiView picker = controller.BuildView();
        Assert.Equal("0", picker.FocusedElement!.Id);
        UiElement[] elements = Descendants(picker.Root).ToArray();
        Assert.DoesNotContain(elements.OfType<UiLabel>(), label => label.Text == "Empty party slot");
        UiButton lastPartyMember = Assert.Single(elements.OfType<UiButton>(), button => button.Id == "2");
        UiButton reserve = Assert.Single(elements.OfType<UiButton>(), button => button.Id == "0");
        Assert.True(reserve.Bounds.Y >= lastPartyMember.Bounds.Bottom);
        if (presentation == MenuPresentation.Classic)
        {
            UiPanel emptyPartySlot = Assert.Single(elements.OfType<UiPanel>(), panel => panel.Id == "party-status-2");
            Assert.All(Descendants(emptyPartySlot).OfType<UiLabel>(), label => Assert.Empty(label.Text));
        }
        else
        {
            Assert.DoesNotContain(elements, element => element.Id == "party-status-2");
        }
        controller.Navigate(MenuInput.Down);
        Assert.Equal("7", controller.BuildView().FocusedElement!.Id);
        controller.Navigate(MenuInput.Down);
        controller.Navigate(MenuInput.Down);
        Assert.Equal("0", controller.BuildView().FocusedElement!.Id);
        controller.Navigate(MenuInput.Confirm);
        Assert.Equal(destination == "junction" ? "junction-dashboard" : destination, controller.ScreenId);
        Assert.Equal("0", controller.Character!.Id);
    }

    [Fact]
    public void ReserveOnlyRosterStillAllowsCharacterSelection()
    {
        MenuData data = new();
        data.Characters.Add(new MenuCharacter { Id = "3", NativeId = 3, Name = "Quistis", InParty = false });
        MenuController controller = new(() => data);
        controller.Open();
        controller.Navigate(MenuInput.Confirm);
        Assert.Equal("3", controller.BuildView().FocusedElement!.Id);
        controller.Navigate(MenuInput.Confirm);
        Assert.Equal("junction-dashboard", controller.ScreenId);
        Assert.Equal("3", controller.Character!.Id);
    }

    [Theory]
    [InlineData("junction", false)]
    [InlineData("magic", false)]
    [InlineData("status", false)]
    [InlineData("junction", true)]
    [InlineData("magic", true)]
    [InlineData("status", true)]
    public void MainCharacterCommandsSelectACharacterUnlessMagicStockIsShared(string destination, bool sharedMagic)
    {
        MenuData data = ReorderedLiveData();
        data.SharedMagicStock = sharedMagic;
        List<MenuAction> requests = [];
        MenuController controller = new(() => data, requests.Add);
        controller.Open();
        SelectMainCommand(controller, destination);
        int commandIndex = controller.SelectedIndex;
        controller.Navigate(MenuInput.Confirm);

        if (destination == "magic" && sharedMagic)
        {
            Assert.Equal("magic", controller.ScreenId);
            Assert.False(controller.IsSelectingCharacter);
            Assert.Equal("7", controller.Character!.Id);
            Assert.Empty(requests);
            controller.BuildView();
            controller.Navigate(MenuInput.Cancel);
            Assert.Equal("main", controller.ScreenId);
            Assert.True(controller.IsOpen);
            Assert.Equal(commandIndex, controller.SelectedIndex);
            return;
        }

        Assert.Equal("main", controller.ScreenId);
        Assert.True(controller.IsSelectingCharacter);
        Assert.Equal(destination, controller.CharacterSelectionDestination);
        Assert.Equal(commandIndex, controller.SelectedIndex);
        Assert.Equal(new[] { "7", "2", "0" }, controller.CharacterChoices.Select(character => character.Id));
        Assert.Equal("Renamed leader", controller.CharacterChoices[0].Name);

        controller.Navigate(MenuInput.Down);
        Assert.Equal(1, controller.CharacterSelectionIndex);
        Assert.Equal("7", controller.Character!.Id);
        controller.Navigate(MenuInput.Confirm);

        Assert.Equal(destination == "junction" ? "junction-dashboard" : destination, controller.ScreenId);
        Assert.False(controller.IsSelectingCharacter);
        Assert.Equal("2", controller.Character!.Id);
        Assert.Equal("Renamed second", controller.Character.Name);
        Assert.Empty(requests);
        controller.Back();
        Assert.Equal("main", controller.ScreenId);
        Assert.Equal(commandIndex, controller.SelectedIndex);
    }

    [Fact]
    public void CancelRestoresMainCommandWithoutChangingCharacterOrWritingLiveState()
    {
        MenuData data = ReorderedLiveData();
        List<MenuAction> requests = [];
        MenuController controller = new(() => data, requests.Add);
        controller.Open();
        controller.Execute(new MenuAction("select-character", "2"));
        SelectMainCommand(controller, "junction");
        controller.Navigate(MenuInput.Confirm);
        Assert.Equal(1, controller.CharacterSelectionIndex);
        controller.Navigate(MenuInput.Up);
        Assert.Equal(0, controller.CharacterSelectionIndex);
        controller.Navigate(MenuInput.Cancel);

        Assert.True(controller.IsOpen);
        Assert.False(controller.IsSelectingCharacter);
        Assert.Equal("main", controller.ScreenId);
        Assert.Equal("junction", controller.SelectedEntry!.Id);
        Assert.Equal("2", controller.Character!.Id);
        Assert.Equal("commands", controller.BuildView().FocusedElement!.Id);
        Assert.Empty(requests);
        controller.Navigate(MenuInput.Cancel);
        Assert.False(controller.IsOpen);
    }

    [Fact]
    public void ChosenNativeIdRemainsTheJunctionOwnerAcrossProviderReordering()
    {
        MenuData data = ReorderedLiveData();
        data.SupportedActions.UnionWith(["junction-gf", "junction-command", "junction-magic", "junction-ability"]);
        List<MenuAction> requests = [];
        MenuController controller = new(() => data, action =>
        {
            requests.Add(action);
            data.Characters.Reverse();
        });
        controller.Open();
        controller.Navigate(MenuInput.Confirm);
        controller.ChooseCharacter("2");
        Assert.Equal("junction-dashboard", controller.ScreenId);
        controller.Execute(new MenuAction("junction-gf", "0"));
        controller.Execute(new MenuAction("select-command-slot", "3"));
        controller.Execute(new MenuAction("junction-command", "4"));
        controller.Execute(new MenuAction("select-slot", "Mag"));
        controller.Execute(new MenuAction("junction-magic", "1"));
        controller.Execute(new MenuAction("select-ability-slot", "1"));
        controller.Execute(new MenuAction("junction-ability", "20"));

        Assert.Equal(4, requests.Count);
        Assert.All(requests, action => Assert.Equal("2", action.TargetId));
        Assert.Equal("2", requests[1].Value);
        Assert.Equal("Mag", requests[2].Value);
        Assert.Equal("1", requests[3].Value);
        Assert.Equal("2", controller.Character!.Id);
    }

    [Fact]
    public void PartyPaneFocusTracksTheCharacterCursorAndConfirmUsesTheFocusedPane()
    {
        MenuData data = ReorderedLiveData();
        MenuController controller = new(() => data);
        controller.Open();
        controller.BuildView();
        controller.Navigate(MenuInput.Confirm);
        UiView first = controller.BuildView();
        Assert.Equal("7", first.FocusedElement!.Id);
        Assert.False(Descendants(first.Root).OfType<UiList>().Single(list => list.Id == "commands").Enabled);
        controller.Navigate(MenuInput.Down);
        UiView second = controller.BuildView();
        Assert.Equal("2", second.FocusedElement!.Id);
        UiButton leader = Descendants(second.Root).OfType<UiButton>().Single(button => button.Id == "7");
        Assert.True(second.Focus(leader));
        controller.Navigate(MenuInput.Confirm);
        Assert.Equal("junction-dashboard", controller.ScreenId);
        Assert.Equal("7", controller.Character!.Id);
    }

    [Theory]
    [InlineData(640, 448, "0")]
    [InlineData(960, 672, "2")]
    [InlineData(1280, 720, "2")]
    [InlineData(1280, 896, "0")]
    [InlineData(1920, 1080, "0")]
    public void ClickingACharacterPaneSelectsThatExactCharacter(int width, int height, string characterId)
    {
        MenuData data = ReorderedLiveData();
        List<MenuAction> requests = [];
        MenuController controller = new(() => data, requests.Add);
        controller.Open();
        controller.Navigate(MenuInput.Confirm);
        UiView view = controller.BuildView();
        view.Resize(width, height);
        UiButton choice = Descendants(view.Root).OfType<UiButton>().Single(button => button.Id == characterId);
        float scale = Math.Min(width / view.DesignWidth, height / view.DesignHeight);
        float offsetX = view.ViewportMode == UiViewportMode.Fit ? (width - view.DesignWidth * scale) / 2 : 0;
        float offsetY = view.ViewportMode == UiViewportMode.Fit ? (height - view.DesignHeight * scale) / 2 : 0;
        view.Pointer(offsetX + (choice.Bounds.X + choice.Bounds.Width / 2) * scale, offsetY + (choice.Bounds.Y + choice.Bounds.Height / 2) * scale, true);
        Assert.Equal("junction-dashboard", controller.ScreenId);
        Assert.Equal(characterId, controller.Character!.Id);
        Assert.Empty(requests);
    }

    [Fact]
    public void PickerRejectsEmptyAndStaleChoicesAndOpenResetsTheMode()
    {
        MenuData data = ReorderedLiveData();
        MenuController controller = new(() => data);
        controller.Open();
        controller.Navigate(MenuInput.Confirm);
        controller.ChooseCharacter("");
        controller.ChooseCharacter("255");
        Assert.True(controller.IsSelectingCharacter);
        data.Characters.RemoveAll(character => character.Id == "2");
        controller.ChooseCharacter("2");
        Assert.True(controller.IsSelectingCharacter);
        Assert.Equal("main", controller.ScreenId);
        controller.Open("status");
        Assert.False(controller.IsSelectingCharacter);
        controller.ChooseCharacter("7");
        Assert.Equal("status", controller.ScreenId);
    }

    [Fact]
    public void MissingCharactersDoNotOpenACharacterScreen()
    {
        MenuData data = new();
        MenuController controller = new(() => data);
        controller.Open();
        controller.Navigate(MenuInput.Confirm);
        Assert.Equal("main", controller.ScreenId);
        Assert.False(controller.IsSelectingCharacter);
        Assert.Equal("No characters are available.", controller.Message);
    }

    [Fact]
    public void ExplicitCharacterIdentityDoesNotFallBackToAnotherCharacterAfterRefresh()
    {
        MenuData data = ReorderedLiveData();
        data.SupportedActions.Add("junction-gf");
        List<MenuAction> requests = [];
        MenuController controller = new(() => data, action =>
        {
            requests.Add(action);
            data.Characters.RemoveAll(character => character.Id == "2");
        });
        controller.Open();
        controller.Navigate(MenuInput.Confirm);
        controller.ChooseCharacter("2");
        controller.Execute(new MenuAction("junction-gf", "0"));
        Assert.Null(controller.Character);
        controller.Execute(new MenuAction("junction-gf", "0"));
        Assert.Single(requests);
        Assert.Equal("Selected character data is unavailable.", controller.Message);
    }

    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData(MenuPresentation.Classic, false, "magic")]
    [InlineData(MenuPresentation.Vector, false, "magic")]
    [InlineData(MenuPresentation.Classic, true, "status")]
    [InlineData(MenuPresentation.Vector, true, "status")]
    [InlineData(MenuPresentation.Classic, true, "junction")]
    [InlineData(MenuPresentation.Vector, true, "junction")]
    public void PartyCardsKeepTheirArrangedGeometryThroughCharacterSelection(MenuPresentation presentation, bool reorder, string destination)
    {
        MenuData data = new() { MainPartySlots = reorder ? new byte[] { 0, 1, 2 } : null };
        for (int index = 0; index < 7; index++)
        {
            data.Characters.Add(new MenuCharacter { Id = $"character-{index}", NativeId = (byte)index, Name = $"Member {index}", InParty = index < 5, CurrentHp = 100 + index, MaximumHp = 200 });
        }
        MenuController controller = new(() => data, _ => { }) { Presentation = presentation };
        controller.Open();
        SelectMainCommand(controller, destination);
        UiRect[] before = CardContents(controller.BuildView());
        controller.Navigate(MenuInput.Confirm);
        Assert.True(controller.IsSelectingCharacter);
        Assert.Equal(before, CardContents(controller.BuildView()));
        controller.Navigate(MenuInput.Down);
        Assert.Equal(before, CardContents(controller.BuildView()));
        controller.Navigate(MenuInput.Cancel);
        Assert.False(controller.IsSelectingCharacter);
        Assert.Equal(before, CardContents(controller.BuildView()));
        controller.Navigate(MenuInput.Confirm);
        UiView picker = controller.BuildView();
        UiElement reserve = Assert.Single(Descendants(picker.Root), element => element.Id == "character-6");
        picker.Pointer(reserve.Bounds.X + reserve.Bounds.Width / 2, reserve.Bounds.Y + reserve.Bounds.Height / 2, true);
        Assert.False(controller.IsSelectingCharacter);
        Assert.Equal("character-6", controller.Character!.Id);
        Assert.Equal(destination == "junction" ? "junction-dashboard" : destination, controller.ScreenId);
        controller.Back();
        Assert.Equal("main", controller.ScreenId);
        Assert.Equal(before, CardContents(controller.BuildView()));

        UiRect[] CardContents(UiView view)
        {
            BattleUiTests.TestCanvas canvas = new();
            view.Draw(canvas, controller.CreateTheme());
            UiRect[] names = canvas.TextDraws.Where(draw => draw.Text.StartsWith("Member ", StringComparison.Ordinal)).Select(draw => draw.Bounds).ToArray();
            Assert.Equal(7, names.Length);
            return [.. names, .. canvas.Images.Select(image => image.Bounds), .. Descendants(view.Root).OfType<UiPanel>().Where(panel => panel.Id?.StartsWith("party-status-", StringComparison.Ordinal) == true).Select(panel => panel.Bounds)];
        }
    }

    [Theory]
    [InlineData(MenuPresentation.Classic, false)]
    [InlineData(MenuPresentation.Vector, false)]
    [InlineData(MenuPresentation.Classic, true)]
    [InlineData(MenuPresentation.Vector, true)]
    [Trait("Category", "GameplayRegression")]
    public void PartyFocusKeepsThePaintedWindowInsideItsPanelWhileRetainingGutterPointersAndClicks(MenuPresentation presentation, bool reorder)
    {
        MenuData data = new() { MainPartySlots = [0, 3, 255] };
        data.Characters.Add(new MenuCharacter { Id = "character-0", NativeId = 0, Name = "Squall", Level = 8, InParty = true, CurrentHp = 486, MaximumHp = 537 });
        data.Characters.Add(new MenuCharacter { Id = "character-3", NativeId = 3, Name = "Quistis", Level = 9, InParty = true, CurrentHp = 552, MaximumHp = 610 });
        List<MenuAction> actions = [];
        MenuController controller = new(() => data, actions.Add) { Presentation = presentation };
        controller.Open();
        SelectMainCommand(controller, "magic");
        BattleUiTests.TestCanvas before = Draw();
        UiElement panel = Assert.Single(Descendants(controller.BuildView().Root), element => element.Id == "party-status-0");
        UiRect panelBounds = panel.Bounds;
        UiRect gutter = new(panelBounds.X - 20, panelBounds.Y + 4, 16, panelBounds.Height - 8);
        var beforePaint = GutterPaint(before);

        controller.Navigate(reorder ? MenuInput.Left : MenuInput.Confirm);
        UiView focusedView = controller.BuildView();
        UiElement focused = Assert.IsType<UiButton>(focusedView.FocusedElement);
        Assert.Equal(reorder ? "party-reorder-slot-0" : "character-0", focused.Id);
        BattleUiTests.TestCanvas after = Draw();
        Assert.Equal(panelBounds, Assert.Single(Descendants(focusedView.Root), element => element.Id == "party-status-0").Bounds);
        Assert.Equal(beforePaint, GutterPaint(after));
        Assert.Contains(after.Pointers, pointer => !pointer.Intersect(gutter).IsEmpty);
        Assert.True(focused.Bounds.X < panelBounds.X);

        if (reorder)
        {
            controller.Navigate(MenuInput.Confirm);
            controller.Navigate(MenuInput.Down);
            BattleUiTests.TestCanvas moving = Draw();
            Assert.Equal(beforePaint, GutterPaint(moving));
            Assert.Contains(moving.Pointers, pointer => !pointer.Intersect(gutter).IsEmpty);
            Assert.True(moving.Pointers.Count >= 2);
            focusedView = controller.BuildView();
            focused = Assert.IsType<UiButton>(focusedView.FocusedElement);
            focusedView.Pointer(focused.Bounds.X + 1, focused.Bounds.Y + focused.Bounds.Height / 2, true);
            Assert.Equal(new MenuAction(MenuController.PartyReorderAction, "0", "1"), Assert.Single(actions));
        }
        else
        {
            focusedView.Pointer(focused.Bounds.X + 1, focused.Bounds.Y + focused.Bounds.Height / 2, true);
            Assert.False(controller.IsSelectingCharacter);
            Assert.Equal("magic", controller.ScreenId);
            Assert.Equal("character-0", controller.Character?.Id);
        }

        BattleUiTests.TestCanvas Draw()
        {
            BattleUiTests.TestCanvas canvas = new();
            controller.BuildView().Draw(canvas, controller.CreateTheme());
            return canvas;
        }

        (UiRect Bounds, UiColor Color)[] GutterPaint(BattleUiTests.TestCanvas canvas)
        {
            return canvas.Fills.Select(fill => (Bounds: fill.Bounds.Intersect(gutter), fill.Color)).Where(fill => !fill.Bounds.IsEmpty).ToArray();
        }
    }

    private static void SelectMainCommand(MenuController controller, string id)
    {
        while (controller.SelectedEntry?.Id != id)
        {
            controller.Navigate(MenuInput.Down);
        }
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

    private static MenuData ReorderedLiveData()
    {
        MenuData data = new();
        data.Characters.AddRange([
            new MenuCharacter { Id = "0", NativeId = 0, Name = "Renamed reserve", InParty = false },
            new MenuCharacter { Id = "7", NativeId = 7, Name = "Renamed leader", InParty = true },
            new MenuCharacter { Id = "", Name = "Empty party slot", InParty = true },
            new MenuCharacter { Id = "2", NativeId = 2, Name = "Renamed second", InParty = true }
        ]);
        return data;
    }
}
