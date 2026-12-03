using System.Security.Cryptography;
using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private readonly PlayerLoadTransition playerLoadTransition = new();
    private bool playerLoadSurfacePending;

    private async Task LoadPlayerSlotAsync(int slot)
    {
        if (InFf7)
        {
            LoadFf7PlayerSlot(slot);
            return;
        }

        Task firstFrame = playerLoadTransition.Begin();
        bool succeeded = false;
        try
        {
            string path = playerSaves.GetPath(slot);
            using FileStream selectedSource = File.OpenRead(path);
            await firstFrame;
            (GameState state, CombinedSessionSave? savedCrossover) = CrossoverSaveAdapter.ReadFf8PlayerSelection(selectedSource, RestoreFf8Payload, () => RestoreStandaloneFf8Selection(selectedSource, playerSaves.IsOriginalSlot(slot)));
            await playerLoadTransition.PresentProgressAsync(0.42f);
            if (saveMenu.Mode == PlayerSaveMenuMode.CompletedSource && state.CompletedGame is null)
            {
                throw new InvalidDataException("The selected file is no longer a Completed Game save. Choose another source.");
            }
            if (state.CompletedGame is not null)
            {
                selectedSource.Position = 0;
                OpenNewGamePlusSource(state, Convert.ToHexString(SHA256.HashData(selectedSource)));
            }
            else
            {
                await LoadFf8ContinuationAsync(state, savedCrossover);
            }
            succeeded = true;
        }
        finally
        {
            playerLoadTransition.Finish(succeeded);
        }
    }

    private GameState RestoreStandaloneFf8Selection(FileStream source, bool original)
    {
        GameState state = original
            ? OriginalPlayerSaveLoader.Load(source, options.GameDirectory, world?.ValidationAssets, resourceHost?.Resources, options.MediaToolsDirectory, resourceHost is null ? null : resourceHost.ResolveGameFile)
            : PlayerStateLoader.Load(source, source.Name, options.GameDirectory, world?.ValidationAssets, resourceHost?.Resources, resourceHost, () => resourceHost?.GameplayPolicy ?? GameplayTuningPolicy.Empty, initialized => resourceHost is null ? initialized : GameplaySaveGuardianForceDefinitions.Select(initialized, resourceHost));
        if (state.Scene == SceneKind.Title && (original || state.CompletedGame is null))
        {
            throw new InvalidDataException("This save contains no active game.");
        }
        return state;
    }

    private async Task LoadFf8ContinuationAsync(GameState state, CombinedSessionSave? savedCrossover)
    {
        GameSession replacement = new(ChocoboWorldSettings.Migrate(state, resourceHost!.Resources.Source.Edition));
        MovieClock? preparedClock = new(replacement, options.GameDirectory, options.MediaToolsDirectory, resourceHost.ResolveGameFile);
        GameWorld? preparedWorld = null;
        Ff7Scene? preparedFf7 = null;
        try
        {
            if (state.Scene != SceneKind.Movie || state.EventState is not null)
            {
                preparedWorld = AllocatePlayerWorld(replacement, preparedClock);
                preparedWorld.PrepareSavedBattleLoadouts();
                preparedWorld.EnsureField();
            }
            if (savedCrossover is not null)
            {
                bool? extendedRosterEnabled = savedCrossover.ActiveGame == SessionGame.Ff8 ? replacement.State.CharacterVitals?.ExtendedRosterEnabled : null;
                savedCrossover = CrossoverSaveAdapter.RemoveDisabledExtendedRosterBindings(savedCrossover, extendedRosterEnabled);
                if (savedCrossover.ActiveGame == SessionGame.Ff7)
                {
                    preparedFf7 = PrepareFf7Scene(savedCrossover);
                }
            }
            await playerLoadTransition.PresentProgressAsync(0.8f);

            StopAutoPlayForPlayerSession();
            ReplacePlayerSession(replacement, preparedClock, preparedWorld);
            preparedClock = null;
            preparedWorld = null;
            CommitCrossover(savedCrossover, preparedFf7);
            preparedFf7 = null;
            ResumeGameplayAudio();
        }
        finally
        {
            preparedFf7?.Dispose();
            preparedWorld?.Dispose();
            preparedClock?.Dispose();
        }
    }

    private void LoadFf7PlayerSlot(int slot)
    {
        CombinedSessionSave saved = ff7Scene!.RetainDormantWorld(playerSaves.LoadFf7(slot));
        saved = CrossoverSaveAdapter.RemoveDisabledExtendedRosterBindings(saved);
        Ff7Scene prepared = PrepareFf7Scene(saved);
        StopAutoPlayForPlayerSession();
        ff7Scene?.Dispose();
        ff7Scene = prepared;
        crossover = saved;
    }

    private bool UpdatePlayerLoadTransition(TimeSpan elapsed)
    {
        if (!playerLoadTransition.Active)
        {
            return false;
        }
        if (UpdateFocusPause())
        {
            return true;
        }
        presentationPacer.RequestFrameLimit(60);
        presentationTiming.DiscardPendingTime();
        IsMouseVisible = false;
        keyboard.Read(physicalInput.ReadKeyboard(), physicalInput.ReadController(), false);
        previousSaveMousePressed = physicalInput.ReadMouse().LeftButton == ButtonState.Pressed;
        PollModalRecoveryControls();
        fieldAudio?.Update();
        controllerFeedback?.Update(session.State.VibrationProcess, false, keyboard.Profile.Controller.VibrationEnabled);
        playerLoadTransition.Advance(elapsed);
        if (!playerLoadTransition.Active)
        {
            IsMouseVisible = true;
            keyboard.SuppressHeldUiInput();
            drainUiButtons = true;
            ResetElapsedTime();
        }
        return true;
    }

    private void DrawPlayerLoadFrame(GameTime time)
    {
        BeginMeasuredFrame();
        GraphicsDevice.Clear(Color.Black);
        Rectangle bounds = GraphicsDevice.Viewport.Bounds;
        uiCanvas!.BeginFrame(time.TotalGameTime);
        text.BeginFrame();
        batch.Begin(samplerState: SamplerState.LinearClamp);
        PlayerLoadView.Draw(uiCanvas, new UiRect(bounds.X, bounds.Y, bounds.Width, bounds.Height), playerLoadTransition.Progress, LocalizeAuthored("save.operation.loading", "Loading game…"), uiPreferences.UiFontFamily, WindowTextScale);
        batch.End();
        visualFrameRate?.CompleteFrame();
        CapturePresentedFrame(time);
        base.Draw(time);
        metrics.Draw();
    }

    private void DrawPlayerLoadFade(Rectangle bounds)
    {
        if (playerLoadTransition.BlackOpacity > 0)
        {
            batch.Draw(pixel, bounds, Color.Black * playerLoadTransition.BlackOpacity);
        }
    }
}
