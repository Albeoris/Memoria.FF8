namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private Action? exitGame;

    public void ShowTitleExitConfirmation(Action exit)
    {
        Register(new MenuScreenDefinition
        {
            Id = "title-exit",
            Title = "Do you wish to exit the game?",
            Help = "Select Yes to exit or No to return to the title screen.",
            Entries = _ =>
            [
                new MenuEntry("no", SystemText("ui.showtitleexitconfirmation.entry.label.no", "No"), SystemText("ui.showtitleexitconfirmation.entry.help.return.to.the.title.screen", "Return to the title screen."), Action: new MenuAction("menu-back")),
                new MenuEntry("yes", SystemText("ui.showtitleexitconfirmation.entry.label.yes", "Yes"), SystemText("ui.showtitleexitconfirmation.entry.help.exit.the.game", "Exit the game."), Action: new MenuAction("title-exit-confirm"))
            ]
        });
        Open("title-exit");
        exitGame = exit;
        Select(0, Entries.Count);
    }

    private bool ExecuteTitleExitAction(MenuAction action)
    {
        if (action.Kind != "title-exit-confirm")
        {
            return false;
        }
        if (IsOpen && ScreenId == "title-exit" && exitGame is { } exit)
        {
            Close();
            exit();
        }
        return true;
    }
}
