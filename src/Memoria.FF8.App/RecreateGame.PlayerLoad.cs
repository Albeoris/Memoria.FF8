using System.Security.Cryptography;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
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

        Task firstFrame = playerLoadTransition.Begin(saveMenu.UsesClassicFullLayout);
        GameResourceHost live = resourceHost!;
        GameResourceHost? candidate = null;
        bool succeeded = false;
        try
        {
            string path = playerSaves.GetPath(slot);
            using FileStream selectedSource = File.OpenRead(path);
            await firstFrame;
            (GameState state, CombinedSessionSave? savedCrossover) = CrossoverSaveAdapter.ReadFf8PlayerSelection(selectedSource, saved => RestoreFf8Payload(saved, SelectProfile), () => RestoreStandaloneFf8Selection(selectedSource, playerSaves.IsOriginalSlot(slot), live, SelectProfile));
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
                await LoadFf8ContinuationAsync(state, savedCrossover, live, candidate ?? live);
            }
            succeeded = true;
        }
        catch
        {
            // Opening the pinned selection can fail before the first loading frame.
            await firstFrame;
            throw;
        }
        finally
        {
            try
            {
                if (candidate is not null && !ReferenceEquals(candidate, resourceHost))
                {
                    candidate.Dispose();
                }
            }
            finally
            {
                playerLoadTransition.Finish(succeeded);
            }
        }

        GameResourceHost SelectProfile(BattleDifficulty difficulty)
        {
            if (live.HasStableGameplayDifficulty(difficulty))
            {
                return live;
            }
            // Save reconstruction can still fail after preparing the selected mod profile.
            candidate = live.OpenIndependentGameplayProfile(difficulty);
            candidate.ConfigureGlobalSceneClock(globalSettings);
            return candidate;
        }
    }

    private GameState RestoreStandaloneFf8Selection(FileStream source, bool original, GameResourceHost live, Func<BattleDifficulty, GameResourceHost> selectProfile)
    {
        GameAssets? sharedAssets = world?.ValidationAssets;
        GameState state;
        if (original)
        {
            // The original save format imports the original gameplay difficulty.
            GameResourceHost selected = selectProfile(BattleDifficulty.Normal);
            state = OriginalPlayerSaveLoader.Load(source, options.GameDirectory, ReferenceEquals(live, selected) ? sharedAssets : null, selected.Resources, options.MediaToolsDirectory, selected.ResolveGameFile);
        }
        else
        {
            state = PlayerStateLoader.LoadForPlayer(source, source.Name, options.GameDirectory, live, sharedAssets, selectProfile);
        }
        if (state.Scene == SceneKind.Title && (original || state.CompletedGame is null))
        {
            throw new InvalidDataException("This save contains no active game.");
        }
        return state;
    }

    private async Task LoadFf8ContinuationAsync(GameState state, CombinedSessionSave? savedCrossover, GameResourceHost live, GameResourceHost selected)
    {
        GameSession replacement = new(ChocoboWorldSettings.Migrate(state, selected.Resources.Source.Edition));
        MovieClock? preparedClock = new(replacement, options.GameDirectory, options.MediaToolsDirectory, selected.ResolveGameFile);
        GameWorld? preparedWorld = null;
        Ff7Scene? preparedFf7 = null;
        CrossoverAppearance? preparedAppearance = null;
        try
        {
            if (state.Scene != SceneKind.Movie || state.EventState is not null)
            {
                preparedWorld = AllocatePlayerWorld(replacement, preparedClock, selected);
                preparedWorld.PrepareSavedBattleLoadouts();
                preparedWorld.EnsureField();
            }
            if (savedCrossover is not null)
            {
                bool? extendedRosterEnabled = savedCrossover.ActiveGame == SessionGame.Ff8 ? replacement.State.CharacterVitals?.ExtendedRosterEnabled : null;
                savedCrossover = CrossoverSaveAdapter.RemoveDisabledExtendedRosterBindings(savedCrossover, extendedRosterEnabled);
                if (savedCrossover.ActiveGame == SessionGame.Ff7)
                {
                    preparedFf7 = PrepareFf7Scene(savedCrossover, selected);
                }
            }
            preparedAppearance = PrepareCrossoverAppearance(savedCrossover);
            await playerLoadTransition.PresentProgressAsync(0.8f);

            bool replacingResources = !ReferenceEquals(live, selected);
            if (replacingResources)
            {
                live.PersistGlobalSceneClock();
                BindReopenedResourcePresentation(live, selected, replacement, preparedClock, preparedWorld);
                DiscardResourceRebindCandidate();
                failedResourceRebind = null;
                resourceRebindBlockers = null;
            }
            StopAutoPlayForPlayerSession();
            ReplacePlayerSession(replacement, preparedClock, preparedWorld, menusPrepared: replacingResources);
            preparedClock = null;
            preparedWorld = null;
            CommitCrossover(savedCrossover, preparedFf7, preparedAppearance);
            preparedAppearance = null;
            preparedFf7 = null;
            if (replacingResources)
            {
                live.Dispose();
            }
            ResumeGameplayAudio();
        }
        finally
        {
            preparedAppearance?.Dispose();
            preparedFf7?.Dispose();
            preparedWorld?.Dispose();
            preparedClock?.Dispose();
        }
    }

    private void LoadFf7PlayerSlot(int slot)
    {
        CombinedSessionSave saved = playerSaves.LoadFf7(slot);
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
        controllerFeedback?.Stop();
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
        if (playerLoadTransition.UsesClassicLayout)
        {
            DrawClassicPlayerSavesUi(bounds, playerLoadTransition.Progress);
        }
        else
        {
            PlayerLoadView.Draw(uiCanvas, new UiRect(bounds.X, bounds.Y, bounds.Width, bounds.Height), playerLoadTransition.Progress, LocalizeAuthored("save.operation.loading", "Loading game…"), uiPreferences.UiFontFamily, WindowTextScale);
        }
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
