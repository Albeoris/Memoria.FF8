using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.GameUi;

internal readonly record struct HostMenuInput(KeyboardInput Keyboard, InputFrame Input, KeyboardState Keys, GamePadState Pad, MouseState Mouse, bool Active, long Frame, int WheelDelta)
{
    internal void Update(MenuController menu, ref bool pointerPressed, Viewport? viewport, bool guestParty = false)
    {
        KeyboardInput sharedInput = Keyboard;
        MouseState mouse = Mouse;
        bool pressed = mouse.LeftButton == ButtonState.Pressed;
        bool pressEdge = pressed && !pointerPressed;
        pointerPressed = pressed;
        if (!menu.UpdateControlsCapture(Keys, Pad, Active) && Active)
        {
            int settingsModalVersion = menu.SettingsModalVersion;
            InputFrame menuInput = Input;
            MenuNavigationOwner navigationOwner = MenuNavigationOwner.Begin(menu, sharedInput, ref menuInput);
            bool searchOwnedInput = menu.IsGuardianSearchEditing || menu.IsModSearchEditing;
            bool CanDispatch() => menu.IsOpen && navigationOwner.OwnsInput(menu);

            void SuppressInputOnOwnershipChange()
            {
                navigationOwner.SuppressHeldNavigationOnChange(menu, sharedInput);
                if (!menu.IsOpen || settingsModalVersion != menu.SettingsModalVersion || searchOwnedInput != (menu.IsGuardianSearchEditing || menu.IsModSearchEditing))
                {
                    sharedInput.SuppressHeldUiInput();
                }
            }

            void Navigate(MenuInput input)
            {
                if (CanDispatch())
                {
                    menu.Navigate(input);
                    SuppressInputOnOwnershipChange();
                }
            }
            if (viewport is { } menuViewport)
            {
                menu.PrepareViewport(menuViewport.Width, menuViewport.Height);
            }
            string startingScreen = menu.ScreenId;
            if (!ModWorkspaceInput.TryDispatch(menu, sharedInput, menuInput, Frame))
            {
                if (menu.UsesMenuPaneFocus && sharedInput.UiPaneFocus != 0)
                {
                    Navigate(sharedInput.UiPaneFocus < 0 ? MenuInput.FocusLeft : MenuInput.FocusRight);
                }
                if (menu.UsesMenuTabNavigation && (sharedInput.UiTabRequested || sharedInput.UiReverseTabRequested))
                {
                    Navigate(sharedInput.UiReverseTabRequested ? MenuInput.ReverseTab : MenuInput.Tab);
                }
                if (menu.IsEditingName && sharedInput.UiTabRequested)
                {
                    Navigate(MenuInput.Tab);
                }
                if ((menu.UsesMenuPaneFocus || menu.IsClassicJunctionScreen) && sharedInput.UiDetailRequested)
                {
                    Navigate(MenuInput.Alternate);
                }
                if (menuInput.MenuVertical != 0)
                {
                    Navigate(menuInput.MenuVertical < 0 ? MenuInput.Up : MenuInput.Down);
                }
                if (CanDispatch())
                {
                    menu.NavigateHorizontal(menuInput, sharedInput, Frame);
                    SuppressInputOnOwnershipChange();
                }
                if (menuInput.MenuPage != 0)
                {
                    Navigate(menuInput.MenuPage < 0 ? MenuInput.PageUp : MenuInput.PageDown);
                }
                if ((guestParty || menu.IsModManager || menu.ScreenId == "shop-purchase") && sharedInput.UiCharacterPage != 0)
                {
                    Navigate(sharedInput.UiCharacterPage < 0 ? MenuInput.PageLeft : MenuInput.PageRight);
                }
                if (menuInput.Confirm)
                {
                    Navigate(MenuInput.Confirm);
                }
                if (menuInput.Cancel)
                {
                    Navigate(MenuInput.Cancel);
                }
            }
            if (viewport is { } pointerViewport && menu.ScreenId == startingScreen && CanDispatch())
            {
                UiView view = menu.BuildView();
                view.Resize(pointerViewport.Width, pointerViewport.Height);
                view.Pointer(mouse.X, mouse.Y, pressEdge, moved: sharedInput.PointerMoved);
                SuppressInputOnOwnershipChange();
                if (CanDispatch())
                {
                    menu.HandleMenuWheel(mouse.X, mouse.Y, WheelDelta);
                }
            }
        }
    }
}
