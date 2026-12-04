using Memoria.FF8.Runtime;

namespace Memoria.FF8.GameUi;

internal static class ModWorkspaceInput
{
    internal static bool Handles(MenuController menu) => menu.IsOpen && (MenuController.IsModDestination(menu.ScreenId) || menu.ScreenId is
        "mods-search" or "mods-catalog-search" or "mods-actions" or "mods-installed-filters" or "mods-confirm-delete" or "mods-package-diagnostics" or
        "mod-settings" or "mods-library-actions" or "mods-library-confirm" or "mods-library-filters" or "mods-library-details" or "mods-compare-select" or "mods-compare-cards");

    internal static bool TryDispatch(MenuController menu, KeyboardInput keyboard, InputFrame input, long sliderInputFrame)
    {
        if (!Handles(menu))
        {
            return false;
        }

        string screen = menu.ScreenId;
        bool editing = menu.IsModSearchEditing;
        int modalVersion = menu.SettingsModalVersion;
        bool CanDispatch() => menu.IsOpen && menu.ScreenId == screen && menu.IsModSearchEditing == editing && menu.SettingsModalVersion == modalVersion;

        void SuppressInputOnOwnershipChange()
        {
            if (!CanDispatch())
            {
                keyboard.SuppressHeldUiInput();
            }
        }

        void Navigate(MenuInput command)
        {
            if (CanDispatch())
            {
                menu.Navigate(command);
                SuppressInputOnOwnershipChange();
            }
        }

        if (keyboard.UiModSearchRequested)
        {
            if (menu.TryBeginModSearch())
            {
                SuppressInputOnOwnershipChange();
            }
            return true;
        }
        if (keyboard.GameMenuRequested)
        {
            Navigate(!editing && (MenuController.IsModDestination(screen) && screen != "mods-diagnostics" || screen == "mod-settings") && !menu.IsSettingsModalOpen ? MenuInput.Actions : MenuInput.Cancel);
            return true;
        }

        if (editing && keyboard.UiTextEditRequested is { } edit)
        {
            menu.EditModSearch(edit.Command, edit.Extend);
        }
        if (keyboard.UiDetailRequested)
        {
            Navigate(MenuInput.Alternate);
            return true;
        }
        if (keyboard.UiCharacterPage != 0 && (!editing && MenuController.IsModDestination(screen) || screen is "mods-package-diagnostics" or "mods-search" or "mods-catalog-search"))
        {
            Navigate(keyboard.UiCharacterPage < 0 ? MenuInput.PageLeft : MenuInput.PageRight);
            return true;
        }
        if ((menu.UsesMenuPaneFocus || screen == "mods-compare-cards") && keyboard.UiPaneFocus != 0)
        {
            Navigate(keyboard.UiPaneFocus < 0 ? MenuInput.FocusLeft : MenuInput.FocusRight);
        }
        if (input.MenuVertical != 0)
        {
            Navigate(input.MenuVertical < 0 ? MenuInput.Up : MenuInput.Down);
        }
        if (CanDispatch())
        {
            menu.NavigateHorizontal(input.MenuHorizontal, keyboard.MenuHorizontalPressed, keyboard.MenuHorizontalHeld, keyboard.SampleTime, sliderInputFrame);
            SuppressInputOnOwnershipChange();
        }
        if (input.MenuPage != 0)
        {
            Navigate(input.MenuPage < 0 ? MenuInput.PageUp : MenuInput.PageDown);
        }
        if (input.Confirm || keyboard.UiConfirmRequested)
        {
            Navigate(MenuInput.Confirm);
        }
        if (input.Cancel || keyboard.UiCancelRequested)
        {
            Navigate(MenuInput.Cancel);
        }
        if (keyboard.UiTabRequested || keyboard.UiReverseTabRequested)
        {
            Navigate(keyboard.UiReverseTabRequested ? MenuInput.ReverseTab : MenuInput.Tab);
        }
        return true;
    }
}
