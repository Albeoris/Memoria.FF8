using Memoria.FF8.GameUi;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private long? nativeSaveMenuRequest;

    private void RegisterNativeSaveMenu(MenuController menu)
    {
        RegisterNativeSavePrompt(menu, () => CanSaveMemoria && SaveRequested is not null);
    }

    internal static void RegisterNativeSavePrompt(MenuController menu, Func<bool> canSave)
    {
        menu.Register(new()
        {
            Id = "ff7-native-save",
            Title = "Save",
            TitleText = controller => controller.SystemText("ff7.menu.save", "Save"),
            Help = "Save the current continuation or return to the game.",
            HelpText = controller => controller.SystemText("ff7.save.prompt", "Save the current continuation or return to the game."),
            Entries = controller =>
            {
                bool enabled = canSave();
                string help = enabled ? controller.SystemText("ff7.menu.save.help", "Save the current continuation.") : controller.SystemText("ff7.save.unavailable", "Saving is unavailable right now.");
                return
                [
                    new("save", controller.SystemText("ff7.menu.save", "Save"), help, Action: new("ff7-native-save"), Enabled: enabled),
                    new("cancel", controller.SystemText("common.cancel", "Cancel"), controller.SystemText("ff7.save.cancel", "Return without saving."), Action: new("ff7-native-save-cancel"))
                ];
            },
            BuildContent = (controller, panel) => panel.Children.Add(controller.BuildFf7SavePrompt())
        });
    }

    private bool ApplyNativeSaveMenuAction(MenuAction action)
    {
        if (action.Kind is not ("ff7-native-save" or "ff7-native-save-cancel"))
        {
            return false;
        }
        if (Session?.Host.Process.Menu is not { Mode: 14, Completed: false } menu || nativeSaveMenuRequest != menu.RequestId)
        {
            return true;
        }
        if (action.Kind == "ff7-native-save")
        {
            if (CanSaveMemoria)
            {
                SaveRequested?.Invoke(Capture());
            }
        }
        else
        {
            Session.Host.CancelSaveMenu(menu.RequestId);
            ClosePlayerMenu();
        }
        return true;
    }

    private bool UpdateNativeSaveMenu(GameTime time, KeyboardState keys, GamePadState pad)
    {
        if (Session?.Host.Process.Menu is not { Mode: 14, Completed: false } request || autoPlay is { Running: true, Paused: false })
        {
            return false;
        }
        EnsurePlayerMenu();
        MenuController menu = playerMenu!;
        if (nativeSaveMenuRequest != request.RequestId)
        {
            nativeSaveMenuRequest = request.RequestId;
            menu.Close();
        }
        if (!menu.IsOpen)
        {
            menu.Open("ff7-native-save");
            sharedInput.SuppressHeldUiInput();
            menuPointerPressed = pointerState.LeftButton == ButtonState.Pressed;
        }
        else
        {
            UpdateSharedMenuInput(menu, keys, pad, ref menuPointerPressed);
            if (!menu.IsOpen && Session.Host.Process.Menu is { Mode: 14, Completed: false })
            {
                Session.Host.CancelSaveMenu(request.RequestId);
                ClosePlayerMenu();
            }
        }
        AdvancePlayerMenuClock(time.ElapsedGameTime);
        RefreshPlayerMenuPresentation();
        return true;
    }
}
