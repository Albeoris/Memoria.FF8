using Memoria.FF8.GameUi;
using Memoria.FF8.Resources.Localization;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using MenuInput = Memoria.FF8.GameUi.MenuInput;

namespace Memoria.FF8;

internal sealed class Ff9DebugRoom(Action<ControlsProfile> writeControls, Action openCrossWorld, Action quickSave, Action<string> notice)
{
    private readonly WorldSwitchRequest<Ff9Session> deferredSwitch = new();
    private bool pointerPressed;

    internal MenuController? Menu { get; private set; }
    internal event Action<MenuSound>? SoundRequested;

    internal bool Update(HostMenuInput frame, Viewport viewport, Ff9Session? session, bool showingResult, string language, UiPreferences preferences)
    {
        bool available = session is null || !session.GameOver && !session.State.Naming.HasValue;
        bool inBattle = session?.Battle != null || showingResult;
        if (deferredSwitch.TakeWhenReady(session?.GameOver == true ? null : session, Menu == null && session != null && available && !inBattle))
        {
            openCrossWorld();
            return true;
        }

        KeyboardInput keyboard = frame.Keyboard;
        bool toggle = MenuController.DebugRoomShortcut(keyboard, Menu);
        if (Menu == null)
        {
            if (!available || !toggle)
            {
                return false;
            }
            Menu = Open(keyboard, session, inBattle, language, preferences);
            pointerPressed = frame.Mouse.LeftButton == ButtonState.Pressed;
            keyboard.SuppressHeldUiInput();
            return true;
        }

        if (toggle)
        {
            Menu.Navigate(MenuInput.Cancel);
        }
        else
        {
            frame.Update(Menu, ref pointerPressed, viewport);
        }
        if (!Menu.IsOpen)
        {
            Menu = null;
            keyboard.SuppressHeldUiInput();
        }
        return true;
    }

    internal void OpenControls(KeyboardInput keyboard, bool controller, string language, UiPreferences preferences, MouseState mouse)
    {
        Menu = CreateMenu(keyboard, language, preferences);
        Menu.Open(controller ? "config-controller" : "config-keyboard");
        pointerPressed = mouse.LeftButton == ButtonState.Pressed;
        keyboard.SuppressHeldUiInput();
    }

    private MenuController CreateMenu(KeyboardInput keyboard, string language, UiPreferences preferences)
    {
        MenuController menu = new() { ConnectedDebugToolsOnly = true, Presentation = preferences.MenuPresentation };
        menu.SoundRequested += sound => SoundRequested?.Invoke(sound);
        menu.ConnectLocalizationText((key, original) => SystemTextCatalog.TranslateCatalogKey(null, key, original, language), () => language);
        menu.ConnectPreferences(() => preferences);
        menu.ConnectControls(keyboard, writeControls);
        return menu;
    }

    private MenuController Open(KeyboardInput keyboard, Ff9Session? session, bool inBattle, string language, UiPreferences preferences)
    {
        MenuController menu = CreateMenu(keyboard, language, preferences);
        if (session != null && session.Battle?.HasGuests != true)
        {
            menu.ConnectDebugSessionSave(() => !session.GameOver && session.Battle?.HasGuests != true, () =>
            {
                menu.Close();
                quickSave();
            });
        }
        deferredSwitch.Connect(menu, () => inBattle ? session : null, () => null, () =>
        {
            menu.Close();
            openCrossWorld();
        }, message =>
        {
            menu.Close();
            notice(message);
        }, menu.SystemText);
        menu.OpenDebugRoom();
        return menu;
    }
}
