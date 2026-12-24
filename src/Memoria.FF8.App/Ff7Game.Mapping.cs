using Memoria.FF7.Runtime;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8;

internal sealed partial class Ff7Game
{
    private CrossoverMappingMenu? mappingMenu;

    private void OpenWorldSwitchMapping(CombinedSessionSave saved)
    {
        if (mappingMenu is not null)
        {
            return;
        }
        CrossoverMappingMenu menu;
        try
        {
            menu = scene.CreateMappingMenu(launchOptions.GameDirectory, physicalInput.ReadKeyboard(), physicalInput.ReadMouse());
        }
        catch (Exception exception) when (GameInstallationCheck.IsInstallationError(exception))
        {
            scene.ShowNotice($"Cannot open Final Fantasy VIII. {exception.Message}", 8);
            return;
        }
        menu.Confirmed += mappings =>
        {
            try
            {
                CombinedSessionSave target = CrossoverSaveAdapter.PrepareFf8WorldSwitch(CrossoverSaveAdapter.WithMappings(saved, mappings), scene.CanSave);
                RequestCrossover(target, openFf8Title: target.ActiveGame == SessionGame.Ff7);
                CloseWorldSwitchMapping();
            }
            catch (Exception failure) when (failure is IOException or InvalidDataException or InvalidOperationException or NotSupportedException)
            {
                menu.SetNotice(failure.Message);
            }
        };
        menu.Cancelled += CloseWorldSwitchMapping;
        mappingMenu = menu;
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
