using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class PartyMenuExitTests
{
    [Theory]
    [InlineData(MenuPresentation.Vector, 24, 100)]
    [InlineData(MenuPresentation.Classic, 24, 100)]
    [InlineData(MenuPresentation.Vector, 48, 150)]
    [InlineData(MenuPresentation.Classic, 48, 150)]
    public async Task ExitAfterSaveIsReachableAndCancellationKeepsThePartyMenu(MenuPresentation presentation, int fontSize, int textScale)
    {
        MenuData data = new() { SaveAvailable = false };
        MenuController menus = new(() => data) { Presentation = presentation };
        UiPreferences preferences = new() { MenuPresentation = presentation, UiFontSize = fontSize, TextScale = textScale };
        menus.ConnectPreferences(() => preferences, _ => { });
        menus.Register(new MenuScreenDefinition { Id = "extension", Title = "Extension", Help = "Optional main command.", MainCommand = true, Entries = _ => [] });
        menus.ConnectChocoboJourney(() => new(true, false, false, null), _ => null, () => throw new InvalidOperationException());
        using GameConfirmationOverlay overlay = new(compact: true);
        Task<bool>? decision = null;
        menus.QuitRequested += () => decision = overlay.ShowAsync("Unsaved game progress will be lost.", "Exit game", TestContext.Current.CancellationToken);
        menus.Open();

        int save = menus.Entries.ToList().FindIndex(entry => entry.Id == "save");
        Assert.False(menus.Entries[save].Enabled);
        Assert.Equal("exit", menus.Entries[save + 1].Id);
        Assert.True(menus.Entries[save + 1].Enabled);
        if (fontSize == 24)
        {
            DrawExitRow(menus);
        }

        menus.SelectEntry("main", "save", allowDisabled: true);
        menus.Navigate(MenuInput.Down);
        Assert.Equal("exit", menus.SelectedEntry?.Id);
        menus.Navigate(MenuInput.Confirm);
        Assert.True(overlay.IsOpen);
        Assert.False(overlay.AcceptSelected);
        overlay.Handle(UiKey.Cancel);
        Assert.False(await Assert.IsAssignableFrom<Task<bool>>(decision));
        Assert.True(menus.IsOpen);
        Assert.Equal("main", menus.ScreenId);
        Assert.Equal("exit", menus.SelectedEntry?.Id);
        Assert.Same(data, menus.Data);

        UiRect row = DrawExitRow(menus);
        menus.BuildView().Pointer(row.X + row.Width / 2, row.Y + row.Height / 2, true);
        Assert.True(overlay.IsOpen);
        overlay.Handle(UiKey.Right);
        overlay.Handle(UiKey.Confirm);
        Assert.True(await Assert.IsAssignableFrom<Task<bool>>(decision));
    }

    [Fact]
    public void IsolatedMenuPreviewCannotAskTheHostToExit()
    {
        int requests = 0;
        MenuController menus = new();
        menus.QuitRequested += () => requests++;
        menus.Open("main", demo: true);

        Assert.DoesNotContain(menus.Entries, entry => entry.Id == "exit");
        menus.Execute(new MenuAction("quit-game"));
        Assert.Equal(0, requests);
    }

    private static UiRect DrawExitRow(MenuController menus)
    {
        UiView view = menus.BuildView();
        UiList commands = Assert.IsType<UiList>(view.FocusedElement);
        BattleUiTests.TestCanvas canvas = new();
        view.Draw(canvas, menus.CreateTheme());
        return Assert.Single(canvas.TextDraws, draw => draw.Text == "Exit game" && commands.Bounds.Contains(draw.Bounds.X + 1, draw.Bounds.Y + 1)).Bounds;
    }
}
