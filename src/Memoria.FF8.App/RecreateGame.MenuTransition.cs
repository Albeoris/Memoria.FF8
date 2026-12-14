using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private MenuSceneTransition? playerMenuTransition;
    private bool playerGameplayMenu;
    private SceneKind playerMenuScene;
    private int playerMenuField;
    private int playerMenuVersion;
    private bool IsPlayerGameplayMenu => playerGameplayMenu && gameMenus?.SessionVersion == playerMenuVersion;

    private void BeginPlayerMenuTransition(bool opening)
    {
        playerMenuScene = session.State.Scene;
        playerMenuField = session.State.FieldId;
        playerMenuVersion = gameMenus!.SessionVersion;
        playerGameplayMenu = true;
        playerMenuTransition = new(opening);
        keyboard.SuppressHeldUiInput(suppressSticks: opening);
        controllerFeedback?.Stop();
        SynchronizeUiMoviePause();
    }

    private bool UpdatePlayerMenuTransition(TimeSpan elapsed)
    {
        if (playerGameplayMenu && gameMenus?.SessionVersion != playerMenuVersion)
        {
            ResetPlayerMenuTransition();
        }
        if (playerGameplayMenu && (session.State.Scene != playerMenuScene || session.State.FieldId != playerMenuField || ActiveBattle is not null))
        {
            gameMenus?.Close();
            ResetPlayerMenuTransition();
        }
        if (playerMenuTransition is not { } transition)
        {
            return false;
        }
        MouseState mouse = physicalInput.ReadMouse();
        keyboard.Read(physicalInput.ReadKeyboard(), physicalInput.ReadController(), physicalInput.CanRead, mouse: mouse);
        keyboard.SuppressHeldUiInput(suppressSticks: transition.Opening);
        previousUiMousePressed = mouse.LeftButton == ButtonState.Pressed;
        previousMenuWheel = mouse.ScrollWheelValue;
        transition.Advance(elapsed, () =>
        {
            if (transition.Opening)
            {
                gameMenus!.Open("main", false);
            }
            else
            {
                gameMenus!.Close();
                drainUiButtons = true;
            }
            playerMenuVersion = gameMenus!.SessionVersion;
        });
        if (transition.Complete)
        {
            playerMenuTransition = null;
            playerGameplayMenu = transition.Opening;
            drainUiButtons = true;
        }
        SynchronizeUiMoviePause();
        return true;
    }

    private void ResetPlayerMenuTransition()
    {
        playerMenuTransition = null;
        playerGameplayMenu = false;
    }

    private void DrawPlayerMenuTransition(Rectangle bounds)
    {
        if (playerMenuTransition is { } transition)
        {
            batch.Draw(pixel, bounds, Color.Black * transition.BlackOpacity);
        }
    }
}
