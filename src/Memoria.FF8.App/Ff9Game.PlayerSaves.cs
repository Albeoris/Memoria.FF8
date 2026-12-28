using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using InputFrame = Memoria.FF8.Runtime.InputFrame;

namespace Memoria.FF8;

internal sealed partial class Ff9Game
{
    private PlayerSaveStore playerSaves = null!;
    private PlayerSaveMenu saveMenu = null!;
    private UiView? playerSaveView;
    private string? playerSaveViewKey;
    private bool previousSavePressed;

    private void InitializePlayerSaves()
    {
        string directory = options.IsolatedPlayerSaveDirectory ?? Path.GetDirectoryName(Path.GetFullPath(start.SavePath))!;
        playerSaves = new PlayerSaveStore(start.SavePath, directory: directory, discoverOriginalSaves: false, gameDirectory: start.Resources.RootDirectory, game: SessionGame.Ff9)
        {
            Ff9NativePath = options.IsolatedPlayerSaveDirectory == null && !options.ControlExclusive ? Ff9NativeSaveBank.FindPath(start.Resources.Language) : Path.Combine(directory, "SavedData_ww.dat")
        };
        saveMenu = new PlayerSaveMenu(playerSaves);
        saveMenu.SoundRequested += sound => fieldAudio?.PlayTitleEffect(sound switch
        {
            MenuSound.Cancel => Ff9TitleSound.Cancel,
            MenuSound.Error => Ff9TitleSound.Unavailable,
            MenuSound.SaveLoadComplete => Ff9TitleSound.Continue,
            _ => Ff9TitleSound.Select
        });
    }

    private void OpenContinue()
    {
        OpenPlayerSaveMenu(PlayerSaveMenuMode.Load);
    }

    internal static bool OpenSavePrompt(Ff9Session session, PlayerSaveMenu menu)
    {
        if (!session.State.SavePrompt)
        {
            return false;
        }
        menu.Open(PlayerSaveMenuMode.Save);
        session.State.SavePrompt = false;
        return true;
    }

    private void OpenPlayerSaveMenu(PlayerSaveMenuMode mode)
    {
        if (session == null || !OpenSavePrompt(session, saveMenu))
        {
            saveMenu.Open(mode);
        }
        previousSavePressed = true;
        controls.Clear();
        simulation.Reset();
        keyboard.SuppressHeldUiInput();
        feedback?.Stop();
    }

    private bool UpdatePlayerSaves(HostMenuInput frame, GameTime time)
    {
        if (automatic != null || transfer != null || crossWorld != null || debugRoom.Menu != null)
        {
            return false;
        }
        InputFrame input = frame.Input;
        if (!saveMenu.IsOpen)
        {
            if (session?.State.SavePrompt == true)
            {
                OpenPlayerSaveMenu(PlayerSaveMenuMode.Save);
            }
            else if (input.LoadMenu || input.QuickLoad)
            {
                OpenPlayerSaveMenu(input.QuickLoad ? PlayerSaveMenuMode.QuickLoad : PlayerSaveMenuMode.Load);
            }
            else if (input.SaveMenu && session is { GameOver: false } && !scene.ShowingResult)
            {
                OpenPlayerSaveMenu(PlayerSaveMenuMode.Save);
            }
            else
            {
                return false;
            }
        }
        else
        {
            bool pressed = frame.Mouse.LeftButton == ButtonState.Pressed;
            playerSaveView?.Resize(GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);
            playerSaveView?.Pointer(frame.Mouse.X, frame.Mouse.Y, pressed && !previousSavePressed);
            previousSavePressed = pressed;
            saveMenu.Update(input, SavePlayerSlot, LoadPlayerSlot, (source, destination) => playerSaves.TransferFf9(source, destination, start.Resources));
            if (!saveMenu.IsOpen)
            {
                playerSaveView = null;
                keyboard.SuppressHeldUiInput();
                controls.Clear();
                ResetElapsedTime();
                return true;
            }
        }
        if (session == null)
        {
            fieldAudio?.Update(time.ElapsedGameTime, true);
        }
        else
        {
            scene.UpdateAudio(session, fieldAudio, time.ElapsedGameTime, true);
            scene.UpdateMovie(session, true);
        }
        return true;
    }

    private void SavePlayerSlot(int slot)
    {
        if (session == null || session.GameOver || session.Battle?.HasGuests == true || scene.ShowingResult)
        {
            throw new InvalidOperationException("Cannot save at this point.");
        }
        playerSaves.SaveFf9(slot, session, guests);
    }

    private void LoadPlayerSlot(int slot)
    {
        CrossoverAppearance? previous = appearance;
        Ff9Session restored = start.LoadSlot(playerSaves, slot);
        if (start.Envelope == null)
        {
            guests = null;
            appearance = null;
        }
        if (session != null && fieldAudio != null)
        {
            session.Sound -= fieldAudio.Dispatch;
        }
        fieldAudio?.Dispose();
        fieldAudio = null;
        scene.Dispose();
        previous?.Dispose();
        scene = CreateScene(start.Resources);
        paused = false;
        simulation.Reset();
        AttachSession(restored);
    }

    private void DrawPlayerSaves(GameTime gameTime)
    {
        playerSaveView = PlayerSaveView.ForHost(saveMenu, preferences, keyboard, playerSaveView, ref playerSaveViewKey);
        scene.DrawPlayerSaveView(playerSaveView, BackBufferBounds, gameTime.TotalGameTime);
    }
}

internal sealed partial class Ff9Scene
{
    internal void DrawPlayerSaveView(UiView view, Rectangle bounds, TimeSpan time)
    {
        text.BeginFrame();
        MenuCanvas.BeginFrame(time);
        batch.Begin(samplerState: SamplerState.LinearClamp, blendState: BlendState.AlphaBlend);
        try
        {
            batch.Draw(UiPixel, bounds, Color.Black);
            view.Resize(bounds.Width, bounds.Height);
            view.Draw(MenuCanvas, menuTheme.Resolve(preferences));
        }
        finally
        {
            batch.End();
        }
    }
}
