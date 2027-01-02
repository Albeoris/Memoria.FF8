using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private GameResourceHost? resourceRebindCandidate;
    private string? resourceRebindCandidateKey;
    private (string Key, SceneKind Scene, int Field, long Refresh)? failedResourceRebind;
    private IReadOnlyList<ModDiagnostic>? resourceRebindBlockers;

    private long publishedModImageGeneration = -1;

    private void PumpModPublications()
    {
        if (resourceHost is not { } host)
        {
            return;
        }
        string? boundary = null;
        if (ActiveBattle is not null || battleEntryTransition is not null || world?.HasPendingBattle == true)
        {
            boundary = GameResourceHost.BattlePublicationBoundary;
        }
        else if (session.State.Scene == SceneKind.Movie)
        {
            boundary = GameResourceHost.MoviePublicationBoundary;
        }
        BattleDifficulty difficulty = session.State.Scene == SceneKind.Title ? uiPreferences.Difficulty : session.State.GameplayPreferences.Difficulty;
        if (boundary is null && resourceRebindCandidate is null)
        {
            host.RequestGameplayDifficulty(difficulty);
        }
        host.Pump(boundaryReason: boundary);
        if (host.Mods.Catalog.Generation != publishedModImageGeneration)
        {
            publishedModImageGeneration = host.Mods.Catalog.Generation;
            uiCanvas?.EvictStaleModImages();
        }
        if (boundary is null)
        {
            UpdateResourceRebind(host, difficulty);
        }
        else
        {
            DiscardResourceRebindCandidate();
        }
    }

    private void UpdateResourceRebind(GameResourceHost previous, BattleDifficulty difficulty)
    {
        if (previous.PendingResourceRebind is not { } key || !previous.Mods.Diagnostics.Any(diagnostic => diagnostic.Code == "resource-reload-required"))
        {
            DiscardResourceRebindCandidate();
            return;
        }
        var attempt = (key, session.State.Scene, session.State.FieldId, previous.Mods.ExplicitRefreshRevision);
        if (failedResourceRebind == attempt)
        {
            foreach (ModDiagnostic diagnostic in resourceRebindBlockers ?? [])
            {
                previous.Mods.ReportResourceRejection(diagnostic);
            }
            return;
        }
        bool title = session.State.Scene == SceneKind.Title && !startup.Active;
        SaveBoundaryStatus boundary = title ? SaveBoundaryStatus.Ready : ReadSaveBoundaryState().Assess();
        if (boundary != SaveBoundaryStatus.Ready || !title && world?.CanCaptureGameplaySave != true)
        {
            DiscardResourceRebindCandidate();
            string message = boundary switch
            {
                SaveBoundaryStatus.InterfaceOpen => "Close the current menu or editor to apply the selected resource changes.",
                SaveBoundaryStatus.BattleOrCardPending => "The selected resources will reopen after the current battle or card game.",
                SaveBoundaryStatus.AutomaticPlayActive => "Stop automatic play to reopen the selected resources.",
                SaveBoundaryStatus.Faulted => "Load a running save to reopen the selected resources.",
                _ => "The selected resources will reopen when the current scene returns to a playable save boundary."
            };
            previous.Mods.ReportResourceRebindBoundary(message);
            return;
        }

        try
        {
            if (resourceRebindCandidateKey != key)
            {
                DiscardResourceRebindCandidate();
                resourceRebindCandidate = previous.OpenResourceRebindCandidate(difficulty);
                resourceRebindCandidateKey = key;
            }
            GameResourceHost selected = resourceRebindCandidate!;
            bool prepared = selected.Mods.PreparePending(force: true);
            if (prepared && !selected.Mods.CommitPending(out bool superseded) && superseded)
            {
                return;
            }
            ModServiceView view = selected.Mods.View;
            if (view.Outcome is ModUpdateOutcome.Failed or ModUpdateOutcome.Blocked or ModUpdateOutcome.ReviewRequired)
            {
                throw new InvalidDataException(string.Join(" ", view.Diagnostics.TakeLast(3).Select(diagnostic => diagnostic.Message)));
            }
            if (view.IsReloadPending)
            {
                return;
            }
            selected.FinishLanguageStartup(CancellationToken.None);
            previous.PersistGlobalSceneClock();
            selected.ConfigureGlobalSceneClock(globalSettings);
            GameSession nextSession;
            if (title)
            {
                nextSession = selected.CreateColdSession();
            }
            else
            {
                if (previous.GuardianForceMods.Layers.Length != 0 || selected.GuardianForceMods.Layers.Length != 0)
                {
                    ModPreparationResult guardianReview = PrepareGuardianModPublication(selected.GuardianForceMods, selected.Mods.Catalog);
                    if (!guardianReview.Success)
                    {
                        failedResourceRebind = attempt;
                        resourceRebindBlockers = guardianReview.Diagnostics;
                        foreach (ModDiagnostic diagnostic in resourceRebindBlockers ?? [])
                        {
                            previous.Mods.ReportResourceRejection(diagnostic);
                        }
                        DiscardResourceRebindCandidate();
                        return;
                    }
                    guardianReview.Discard?.Invoke();
                }
                GameplaySaveComponentDocument document = world!.CaptureGameplaySave();
                document = document with { AudioPresentation = fieldAudio?.CapturePlaybackPositions() ?? document.AudioPresentation };
                nextSession = new GameSession(selected.RestoreResourceRebindState(document, session.State));
            }
            BindReopenedResources(previous, selected, nextSession, title);
            resourceRebindCandidate = null;
            resourceRebindCandidateKey = null;
            failedResourceRebind = null;
            resourceRebindBlockers = null;
        }
        catch (Exception exception) when (LanguageAcquisition.IsFailure(exception))
        {
            failedResourceRebind = attempt;
            DiscardResourceRebindCandidate();
            ModDiagnostic diagnostic = new("resource-rebind-failed", $"The selected resources could not be reopened. The current session is still running. {exception.Message}");
            resourceRebindBlockers = [diagnostic];
            previous.Mods.ReportResourceRejection(diagnostic);
            return;
        }
        previous.Dispose();
        ShowSaveNotice("Mod resources applied.");
    }

    private void BindReopenedResources(GameResourceHost previous, GameResourceHost selected, GameSession nextSession, bool title)
    {
        MovieClock nextClock = new(nextSession, options.GameDirectory, options.MediaToolsDirectory, selected.ResolveGameFile);
        GameWorld? nextWorld = null;
        try
        {
            if (!title)
            {
                nextWorld = new(nextSession, options.GameDirectory, nextClock, selected.Resources, options.AudioEnabled, readSceneMods: () => selected.SceneMods, modelOverrides: selected, readGameplayPolicy: () => selected.GameplayPolicy, applyEncounterMods: selected.ApplyEncounterMods, audioOutput: audioOutput);
                nextWorld.PrepareSavedBattleLoadouts();
                nextWorld.EnsureField();
            }
            BindReopenedResourcePresentation(previous, selected, nextSession, nextClock, nextWorld);
        }
        catch
        {
            nextWorld?.Dispose();
            nextClock.Dispose();
            throw;
        }

        GameSession previousSession = session;
        MovieClock previousClock = movieClock;
        GameWorld? previousWorld = world;
        session = nextSession;
        world = nextWorld;
        movieClock = nextClock;
        previousSession.StateChanged -= LogSessionState;
        previousSession.CaptureAchievementOwner = null;
        nextSession.StateChanged += LogSessionState;
        nextSession.CaptureAchievementOwner = achievements is null ? null : achievements.CaptureOwner;
        if (nextWorld is not null)
        {
            ConfigureWorldPresentation(nextWorld);
        }
        autoPlay?.BindSession(nextSession);
        worldSimulationOwner = null;
        worldSimulationClock.Reset();
        presentedFieldTexture = null;
        worldPresentationDeferred = false;
        fieldSeconds = 0;
        previousWorld?.Dispose();
        previousClock.Dispose();
    }

    private void BindReopenedResourcePresentation(GameResourceHost previous, GameResourceHost selected, GameSession nextSession, MovieClock nextClock, GameWorld? nextWorld)
    {
        GameSession previousSession = session;
        MovieClock previousClock = movieClock;
        GameWorld? previousWorld = world;
        MonoGameUiCanvas? previousCanvas = uiCanvas;
        MenuController? previousMenus = gameMenus;
        var previousTutorialCatalogs = nativeTutorialMenuCatalogs;
        MonoGameUiCanvas nextCanvas = new(GraphicsDevice, batch, pixel, text, options.GameDirectory, selected.Resources, itemId => FindInventoryItemOverride(itemId)?.Use?.Image, ReadCrossoverCardArtwork, FindEnemyPortrait);
        nextCanvas.SetCrossoverPortraits(crossWorldAppearance);
        bool libraryTransferred = false;
        try
        {
            if (previous.ExistingModLibrary is not null)
            {
                previous.TransferModLibrary(selected);
                libraryTransferred = true;
            }
            gameMenus = null;
            resourceHost = selected;
            session = nextSession;
            world = nextWorld;
            movieClock = nextClock;
            uiCanvas = nextCanvas;
            if (previousMenus is not null)
            {
                InitializeSessionMenus();
            }
        }
        catch
        {
            if (!ReferenceEquals(gameMenus, previousMenus))
            {
                gameMenus?.DisconnectMods();
            }
            if (libraryTransferred)
            {
                selected.TransferModLibrary(previous);
            }
            gameMenus = previousMenus;
            resourceHost = previous;
            uiCanvas = previousCanvas;
            nativeTutorialMenuCatalogs = previousTutorialCatalogs;
            nextCanvas.Dispose();
            throw;
        }
        finally
        {
            session = previousSession;
            world = previousWorld;
            movieClock = previousClock;
        }

        previousMenus?.DisconnectMods();
        selected.PrepareTexturePublication = PrepareTexturePublication;
        liveMenuCatalog = null;
        nativeRefinementDefinitions = null;
        presentationBattleCatalog = null;
        practiceBattleGameAssets?.Dispose();
        practiceBattleGameAssets = null;
        presentationBattleAssets?.Dispose();
        presentationBattleAssets = null;
        visibleLocalizationFingerprint = null;
        promptedLocalizationStack = null;
        nativeTextFont?.Dispose();
        nativeTextFont = null;
        languageInventory = null;
        previousCanvas?.Dispose();
    }

    private void DiscardResourceRebindCandidate()
    {
        resourceRebindCandidate?.Dispose();
        resourceRebindCandidate = null;
        resourceRebindCandidateKey = null;
    }
}
