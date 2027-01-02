using Memoria.FF7.Runtime;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8;

internal sealed partial class Ff7Game
{
    private CrossWorldMenu? mappingMenu;

    private void OpenWorldSwitchMapping(CombinedSessionSave saved)
    {
        if (mappingMenu != null)
        {
            return;
        }
        mappingMenu = new CrossWorldMenu(GraphicsDevice, launchOptions, saved, physicalInput.ReadMouse(), target =>
        {
            RequestCrossover(target, false);
            CloseWorldSwitchMapping();
        }, CloseWorldSwitchMapping, scene.IsTitle);
        scene.SetFocusPaused(true);
        keyboard.SuppressHeldUiInput();
    }

    private void CloseWorldSwitchMapping()
    {
        mappingMenu?.Dispose();
        mappingMenu = null;
        scene.SuppressInitialPresses();
        scene.SetFocusPaused(worldTransfer is not null || PauseForWindowFocus);
    }
}
