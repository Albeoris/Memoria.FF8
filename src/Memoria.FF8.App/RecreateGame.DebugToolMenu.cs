using Memoria.FF8.GameUi;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private sealed record DebugToolMenuReturn(MenuNavigationState Navigation, bool Demo, bool Fixture);

    private DebugToolMenuReturn? CaptureDebugToolMenu()
    {
        return gameMenus is { IsOpen: true } menus && (menus.IsDebugRoomOpen || menus.IsWorkshopAuthoringScreen)
            ? new(menus.CaptureNavigation(), menus.IsDemo, menus.IsFixtureContext)
            : null;
    }

    private void RestoreDebugToolMenu(DebugToolMenuReturn? destination)
    {
        if (gameMenus is null)
        {
            return;
        }
        if (destination is null)
        {
            gameMenus.Open("debug-room", true);
            return;
        }
        gameMenus.RestoreNavigation(destination.Navigation);
        gameMenus.RestoreEditingContext(destination.Demo, destination.Fixture);
    }
}
