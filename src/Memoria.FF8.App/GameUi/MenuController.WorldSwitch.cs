namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private Func<string?>? worldSwitchUnavailable;
    private Action? switchWorld;
    private Func<string>? worldSwitchLabel;
    private Func<string>? worldSwitchDescription;

    public bool WorldSwitchAvailable => worldSwitchUnavailable is not null && worldSwitchUnavailable() is null;
    public string WorldSwitchHelp => worldSwitchUnavailable is null
        ? "World switching is unavailable in this menu."
        : worldSwitchUnavailable() ?? worldSwitchDescription?.Invoke() ?? SystemText("crossworld.help", "Choose a world and assign visiting characters.");

    public void ConnectWorldSwitch(Func<string?> unavailable, Action open, Func<string>? label = null, Func<string>? description = null)
    {
        worldSwitchUnavailable = unavailable;
        switchWorld = open;
        worldSwitchLabel = label;
        worldSwitchDescription = description;
        _view = null;
    }

    private bool ExecuteWorldSwitchAction(MenuAction action)
    {
        if (action.Kind == "new-game-crossworld" && ScreenId == "new-game-options" && switchWorld != null)
        {
            switchWorld();
            return true;
        }
        if (action.Kind != "switch-world")
        {
            return false;
        }
        string? reason = worldSwitchUnavailable?.Invoke();
        if (worldSwitchUnavailable is null || reason is not null)
        {
            SetSystemMessage(() => reason ?? "World switching is unavailable in this menu.");
        }
        else
        {
            switchWorld?.Invoke();
        }
        return true;
    }
}
