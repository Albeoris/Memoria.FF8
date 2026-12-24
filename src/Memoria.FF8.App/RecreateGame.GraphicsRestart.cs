using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private bool graphicsRestartPromptOpen;

    private async void RequestGraphicsRestartConfirmation(GraphicsBackend backend)
    {
        if (graphicsRestartPromptOpen || backend.ToString() == GraphicsHostReadiness.Backend)
        {
            return;
        }
        graphicsRestartPromptOpen = true;
        try
        {
            bool restart = await ShowGameConfirmationAsync(new GameConfirmationRequest(
                LocalizeAuthored("settings.graphics.restart-prompt", "Restart now to apply the selected graphics API? Memoria will save and resume your current game. Choose Later to keep playing."),
                LocalizeAuthored("settings.graphics.restart-required", "Graphics API · Restart required"), LocalizeAuthored("settings.graphics.restart-later", "Later"), LocalizeAuthored("settings.graphics.restart-now", "Restart now"), ""));
            if (restart)
            {
                gameMenus?.Close();
                drainUiButtons = false;
                RestartGraphicsBackend(backend, DateTimeOffset.UtcNow.AddSeconds(30));
            }
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            string resume = LocalizeAuthored("settings.graphics.resume-playing", "Continue playing");
            string message = LocalizeAuthored("settings.graphics.restart-failed", "Your game is still running. Try again when you can save, or save and restart manually.");
            await ShowGameConfirmationAsync(new GameConfirmationRequest(message + "\n\n" + exception.Message, LocalizeAuthored("settings.graphics.restart-unavailable", "Graphics restart unavailable"), resume, resume, ""));
        }
        finally
        {
            graphicsRestartPromptOpen = false;
        }
    }

    private object RestartGraphicsBackend(GraphicsBackend backend, DateTimeOffset? expiresAt)
    {
        return GraphicsRestartHandoff.Request(backend, expiresAt, updateSave.Paused, (path, deadline) => !InFf7 && session.State.Scene == SceneKind.Title ? GraphicsRestartSnapshot.SaveTitle(session, path, deadline) : updateSave.Save(path, deadline), () =>
        {
            updateSave.Cancel();
            SynchronizeUiMoviePause();
        }, ExitGame, InFf7 ? "Field" : session.State.Scene.ToString(), InFf7 ? 0 : session.State.FieldId);
    }
}
