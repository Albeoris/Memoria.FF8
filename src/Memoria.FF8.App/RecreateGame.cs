using System.Diagnostics;
using Memoria.FF8.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Platform;
using Memoria.FF8.Platform.FieldEditing;
using Memoria.FF8.Rendering;
using Memoria.FF8.TitleScene;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8;

internal sealed partial class RecreateGame : GamePresentationHost
{
    private readonly WorldMapFade worldMapFade = new();
    private LaunchOptions options;
    private GameResourceHost? resourceHost;
    private GameSession session;
    private KeyboardInput keyboard = new();
    private readonly HostPhysicalInput physicalInput;
    private ControllerDevice? controller;
    private ControllerFeedback? controllerFeedback;
    private bool capturingControls;
    private GameplayClock gameplayClock = new();
    private MovieClock movieClock;
    private FieldAudioPresentation? fieldAudio;
    private bool resumeGameplayAudio;
    private readonly PlayerSaveStore ff8PlayerSaves;
    private readonly PlayerSaveStore ff7PlayerSaves;
    private PlayerSaveStore playerSaves => InFf7 ? ff7PlayerSaves : ff8PlayerSaves;
    private readonly PlayerSaveMenu saveMenu;
    private SpriteBatch batch = null!;
    private SystemTextRenderer text = null!;
    private Texture2D pixel = null!;
    private MoviePresentation? movie;
    private readonly MovieSkipGesture movieSkipGesture = new();
    private (int Field, int Movie, NativeMovieSource? Source)? movieSkipIdentity;
    private int movieIndex = -1;
    private int movieDiscIndex = -1;
    private int titleSelection;
    private TitleSceneRenderer? titleScene;
    private TitleArtworkRenderer? titleArtwork;
    private string? error;
    private GameWorld? world;
    private FieldAssets? field => world?.Field;
    private EventEngine? events => world?.Events;
    private bool CanInteractWithCurrentField =>
        !InFf7 && SceneInspectorAvailable && !startup.Active && !updateSave.Paused && worldTransfer is null && crossoverSetup is null && battleEntryTransition is null &&
        !saveMenu.IsOpen && modelBrowser is null && sceneInspector is null && !localizationWorkbench.CapturesSimulation && authoringCandidates is null &&
        events?.PartyMenu is null && events?.Scene.NativeMenuTutorial is null && events?.Scene.NativeTutorial is null && world?.HasPendingBattle != true;

    private EventEngine? ScriptedFieldInputOwner =>
        events is { IsScriptedInterface: true } engine && CanInteractWithCurrentField && !options.ControlStep && !userPaused && autoPlay?.Running != true &&
        !ErrorReportOwnsInput && gameMenus?.IsOpen != true && textureBrowser is null && lightingEditor is null ? engine : null;
    private Texture2D fieldTexture = null!;
    private GpuTriangleRenderer? fieldGpu;
    private GpuTriangleRenderer? battleGpu;
    private Texture2D? presentedFieldTexture;
    private FieldSideBarBlur? fieldSideBarBlur;
    private PixelBounds? presentedFieldContentBounds;
    private Texture2D? PresentedFieldTexture => presentedFieldTexture is { IsDisposed: false } texture ? texture : null;
    private DialogueState? presentedDialogue;
    private int selectedChoice;
    private string enteredName = "Squall";
    private int updateFrames;
    private readonly FixedStepClock worldSimulationClock = new();
    private WorldMapScene? worldSimulationOwner;
    private bool frameCaptured;
    private bool fieldFaulted;
    private bool fieldRenderFaulted;
    private bool worldPresentationDeferred;
    private double fieldSeconds;
    private ControlQueue? controls;
    private ControlQueue? updateControls;
    private string? pendingCapture;
    private readonly GameLoopMetrics metrics = new();
    private readonly GameUi.NoticeWindow noticeWindow = new();
    private double drawPointNoticeSeconds;
    private SceneEventState? drawPointNoticeScene;
    private DrawPointStockAward drawPointAward;
    private bool userPaused;
    private readonly UpdateSaveHandoff updateSave;

    public RecreateGame(LaunchOptions options, GameSession session, bool playerSession = false, Memoria.FF7.Runtime.CombinedSessionSave? initialCrossover = null, EffectComponentPreviewSource? effectComponentSource = null, HostPhysicalInput? inputSource = null, FieldEditorBridge? fieldEditor = null)
    {
        this.options = options;
        this.initialCrossover = initialCrossover;
        this.effectComponentSource = effectComponentSource;
        this.fieldEditor = fieldEditor;
        ff7InstallationIssue = new(() => GetFf7InstallationIssue(options.Ff7GameDirectory, options.Ff7ResourceLanguage));
        physicalInput = inputSource ?? (fieldEditor is null
            ? new(options.AcceptsPhysicalInput, HasPhysicalInputFocus, Keyboard.GetState, () => controller?.Read() ?? default, Mouse.GetState)
            : new(true, () => fieldEditor.Focused, fieldEditor.ReadKeyboard, () => controller?.Read() ?? default, fieldEditor.ReadMouse));
        globalSettings = new GlobalSettingsPaths(isolatedDirectory: options.SettingsDirectory);
        this.session = session;
        autoSave.Reset(ReadAutoSaveLocation(session.State));
        achievementToolSession = !playerSession || options.IsAchievementToolSession;
        updateSave = new UpdateSaveHandoff(CaptureUpdateState, ValidatePlayerState, EnsureUpdateSaveIsSafe, writeGameplay: WritePlayerGameplaySave);
        startup = new StartupSequence(StartupSequence.ShouldPlay(options));
        movieClock = new MovieClock(session, options.GameDirectory, options.MediaToolsDirectory);
        bool useOriginalSaveBanks = ApplicationPaths.Current.RecompLauncherData is null && !options.ControlExclusive;
        ff8PlayerSaves = new PlayerSaveStore(options.SavePath, directory: options.IsolatedPlayerSaveDirectory, locationName: state =>
        {
            EnsureLiveMenuCatalog();
            return liveMenuCatalog!.LocationName(state);
        }, originalDirectory: useOriginalSaveBanks && fieldEditor is null ? ReadOriginalSaveDirectory() : null, loadOriginal: LoadOriginalPlayerState, discoverOriginalSaves: useOriginalSaveBanks && fieldEditor is null, loadMemoria: ReadPlayerState, gameDirectory: options.GameDirectory);
        ff7PlayerSaves = new PlayerSaveStore(options.SavePath, directory: options.IsolatedPlayerSaveDirectory, originalDirectory: useOriginalSaveBanks ? ReadOriginalSaveDirectory(ff7: true) : null, discoverOriginalSaves: useOriginalSaveBanks, gameDirectory: options.Ff7GameDirectory, game: Memoria.FF7.Runtime.SessionGame.Ff7, ff7ResourceLanguage: options.Ff7ResourceLanguage) { ResolveFf7Installation = () => ff7Mount.Open(options, ActiveResourceHost.Mods.Catalog) };
        saveMenu = new PlayerSaveMenu(playerSaves);
        saveMenu.BeforeBankChange = EnsurePlayerSaveBank;
        saveMenu.SoundRequested += cue => fieldAudio?.PlayUiSound(cue);
        if (options.SettingsDirectory is null && ApplicationPaths.Current.RecompLauncherData is null)
        {
            globalSettings.ImportLegacyFiles(options.SavePath);
        }
        uiPreferences = GameUi.UiPreferences.Load(UiPreferencesPath);
        ff8PlayerSaves.SetQuickSaveCount(uiPreferences.QuickSaveCount);
        ff7PlayerSaves.SetQuickSaveCount(uiPreferences.QuickSaveCount);
        WorldProcessHandoff? transfer = WorldProcessHandoff.Current;
        bool maximize = !options.IsDiagnosticGraphicalHost && !options.ResolutionSpecified && !options.ControlExclusive;
        ConfigurePresentation(uiPreferences, options, () => uiPreferences, fieldEditor is null ? "Memoria - Final Fantasy VIII" : "Memoria - Field Preview", maximize, transfer?.Specification.Window, offscreen: fieldEditor is not null);
        Window.TextInput += OnTextInput;
        session.StateChanged += LogSessionState;
        LogSessionState(session.State);
        achievementsSuspended = transfer is not null;
        InitializeAchievements();
    }

    protected override void LoadGameContent()
    {
        fieldEditor?.ReportLoadStage(FieldEditorLoadStage.OpeningResources);
        Memoria.FF7.Runtime.CombinedSessionSave? initialWorlds = ReadInitialCrossover();
        BattleDifficulty? startupDifficulty = initialWorlds is { ActiveGame: Memoria.FF7.Runtime.SessionGame.Ff7 } ? Ff7Scene.ReadOriginGameplayDifficulty(initialWorlds) : null;
        startupDifficulty ??= session.State.Scene == SceneKind.Title ? null : session.State.GameplayPreferences.Difficulty;
        resourceHost = new GameResourceHost(options.GameDirectory, modsDirectory: options.ModsDirectory, resourceLanguage: options.ResourceLanguage, modelSourceDirectory: options.ModelSourceDirectory, modLocations: options.ModLocations, startupDifficulty: startupDifficulty, fieldScriptContentLanguage: fieldEditor?.ContentLanguage);
        Console.WriteLine(resourceHost.DescribeStartupLanguage());
        resourceHost.ConfigureGlobalSceneClock(globalSettings);
        movieClock.ResolveGameFile = resourceHost.ResolveGameFile;
        fieldEditor?.ReportLoadStage(FieldEditorLoadStage.PreparingGraphics);
        controller = new ControllerDevice();
        controllerFeedback = options.AcceptsPhysicalInput ? new ControllerFeedback(controller.SetVibration) : null;
        batch = GraphicsHostReadiness.Initialize(() => new SpriteBatch(GraphicsDevice));
        text = new SystemTextRenderer(GraphicsDevice);
        pixel = GraphicsHostReadiness.Initialize(() => new Texture2D(GraphicsDevice, 1, 1));
        pixel.SetData([Color.White]);
        fieldTexture = GraphicsHostReadiness.Initialize(() => new Texture2D(GraphicsDevice, FieldRenderer.Width, FieldRenderer.Height));
        if (options.AudioEnabled)
        {
            fieldAudio = new FieldAudioPresentation(options.GameDirectory, movieClock.ToolsDirectory, () => resourceHost.Mods.Catalog)
            {
                OutputFactory = () => audioOutput,
                OwnsSoundOutput = false,
                FindVorbisMusic = path => resourceHost.FindVorbisMusic(path)
            };
        }
        InitializeGameUi(startupDifficulty, initialWorlds?.ActiveGame == Memoria.FF7.Runtime.SessionGame.Ff7);
        if (initialWorlds is not null)
        {
            RestoreCrossover(initialWorlds);
        }
        if (options.ControlDirectory is not null)
        {
            controls = new ControlQueue(options.ControlDirectory, DispatchControl);
        }
        if (options.UpdateControlDirectory is not null)
        {
            updateControls = new ControlQueue(options.UpdateControlDirectory, DispatchUpdateControl);
        }
        if (!options.SoftwareRenderer)
        {
            fieldGpu = GraphicsHostReadiness.Initialize(() => new GpuTriangleRenderer(GraphicsDevice));
            battleGpu = GraphicsHostReadiness.Initialize(() => GpuTriangleRenderer.CreateBattleRenderer(GraphicsDevice));
        }
        resourceHost.PrepareTexturePublication = PrepareTexturePublication;
        if (options.BattleTestPath is not null)
        {
            StartDiagnosticBattleHost();
        }
        else if (options.EffectPreviewPath is not null)
        {
            StartEffectPreviewHost();
        }
        PrepareIncomingWorldTransfer();
        Console.WriteLine($"graphics={GraphicsDevice.Adapter.Description} scene-renderer={(options.SoftwareRenderer ? "software-diagnostic" : "gpu")} cwd={Environment.CurrentDirectory}");
    }

    private readonly GameDialogContext dialogContext = new();
    private readonly SdlDesktopDialogs desktopDialogs = new();
    private SynchronizationContext? previousDialogContext;
    private bool dialogInputBlocked;
    private long sliderInputFrame;
    private readonly WorldCameraInput worldCameraInput = new();
    private bool worldCameraActive;
    private bool? cursorWasVisible;

    private bool CanReadWorldCamera => keyboard.Profile.WorldCamera.Modern && session.State.Scene == SceneKind.WorldMap && session.State.World is { } state
        && !locationMovement.Blocked && WorldMapScene.CanControlOrbit(state) && world?.CurrentDialogue is null
        && physicalInput.CanRead && fieldEditor is null && !userPaused && !capturingControls && !fieldFaulted && !fieldRenderFaulted
        && !UsesFf8MenuFrameLimit && !ErrorReportOwnsInput && sceneInspector is null && modelBrowser is null && textureBrowser is null
        && ActiveBattle is null && autoPlay?.Running != true && !options.ControlStep && pendingCapture is null;

    private void UpdateCameraCursor(Point? target)
    {
        if (worldCameraInput.Captured && cursorWasVisible is null)
        {
            cursorWasVisible = IsMouseVisible;
            IsMouseVisible = false;
        }
        else if (!worldCameraInput.Captured && cursorWasVisible is bool visible)
        {
            IsMouseVisible = visible;
            cursorWasVisible = null;
        }
        if (target is Point position && physicalInput.CanRead)
        {
            Mouse.SetPosition(position.X, position.Y);
        }
    }

    private void ResetWorldCameraInput()
    {
        worldCameraActive = false;
        UpdateCameraCursor(worldCameraInput.Reset());
    }

    protected override void Update(GameTime gameTime)
    {
        if (DeferUpdateForBattleNativeWork(ref gameTime))
        {
            return;
        }
        bool updated = false;
        worldCameraActive = false;
        try
        {
            updated = UpdateHostFrame(gameTime);
        }
        finally
        {
            if (!worldCameraActive || !CanReadWorldCamera)
            {
                ResetWorldCameraInput();
            }
            if (pendingBattleNative is null && recordedBattle is not null && (ActiveBattle is not { } target || !CanRecordBattle(target)))
            {
                SuspendRecordedBattle();
            }
            if (updated && physicalInput.CanRead && !userPaused && !capturingControls && !fieldFaulted && !fieldRenderFaulted && gameMenus?.IsOpen != true && playerMenuTransition is null && !saveMenu.IsOpen && pendingCapture is null && battleEntryTransition is null && !playerLoadTransition.Active && worldTransfer is null)
            {
                NativeVibrationProcessState? vibration = InFf7 ? ff7Scene?.VibrationProcess : debugBattle is null ? session.State.VibrationProcess : debugBattle.NativeVibrationProcess;
                controllerFeedback?.Update(vibration, keyboard.Profile.Controller);
            }
            else
            {
                controllerFeedback?.Stop();
            }
        }
    }

    private bool UpdateHostFrame(GameTime gameTime)
    {
        sliderInputFrame++;
        SynchronizeAppearancePresets();
        if (displayedTutorial is null)
        {
            gameMenus?.AdvanceClassicJunctionTransition(gameTime.ElapsedGameTime);
        }
        saveMenu.AdvanceClassicPresentation(gameTime.ElapsedGameTime);
        diagnosticHostPhaseTiming.CaptureEnabled = performanceTrace.IsRecording || frameCosts is not null;
        BeginPresentationUpdate();
        using DiagnosticHostPhaseTiming.Scope updateTiming = diagnosticHostPhaseTiming.Measure(DiagnosticHostPhase.Update);
        if (fieldEditor is not null && UpdateFieldEditor(gameTime.ElapsedGameTime))
        {
            PauseChocoboJourneyInput();
            return false;
        }
        physicalInput.BeginFrame();
        WindowShortcut? shortcut = fieldEditor is null ? WindowHotkeys.Read(physicalInput, allowModeToggle: lightingEditor is null && lightingRebinding is null) : null;
        if (shortcut == WindowShortcut.Close && !playerLoadTransition.Active && renderedAutoPlayLoad is null)
        {
            if (ConfirmWindowClose())
            {
                ExitGame();
            }
            return false;
        }
        if (windowCloseDecision is null && !playerLoadTransition.Active && UpdatePerformanceTraceUi())
        {
            PauseChocoboJourneyInput();
            PollModalRecoveryControls();
            return false;
        }
        if (worldTransferIncoming && UpdateWorldTransfer(gameTime))
        {
            PollModalRecoveryControls();
            return false;
        }
        presentationTiming.BeginPresentationFrame(ActiveBattle, CanAdvanceBattleRenderPhase);
        SynchronizationContext.SetSynchronizationContext(dialogContext);
        using (diagnosticHostPhaseTiming.Measure(DiagnosticHostPhase.HostContinuations))
        {
            dialogContext.Drain();
        }
        autoPlay?.PollBackgroundCapture();
        if (autoPlay is { Error: not null } && !autoPlayFailureHeld)
        {
            ShowAutoPlayFailure();
        }
        if (renderedAutoPlayLoad is not null)
        {
            PollRenderedAutoPlayLoad();
            if (renderedAutoPlayLoad is not null)
            {
                controls?.Poll(AllowsPendingRenderedAutoPlayObservation);
                return false;
            }
            controls?.FlushCompletedResponses();
        }
        if (autoPlayBattleEntryPreparation is not null || autoPlay?.FieldRestorePending == true)
        {
            // Draw only the already rendered surface while the next native owner is prepared.
            controls?.Poll(AllowsPendingAutoPlayBattleControl);
            fieldAudio?.Update();
            base.Update(gameTime);
            return false;
        }
        desktopDialogs.PumpPendingEvents();
        localizationWorkbench.Poll();
        if (authoringWorkspaceInitialized)
        {
            PollAuthoringWorkspace();
        }
        if (UpdateWorldTransfer(gameTime))
        {
            PollModalRecoveryControls();
            return false;
        }
        // Keep launcher handoff and recovery responsive during native pickers and exit confirmation.
        updateControls?.Poll();
        SynchronizePhysicalInputFocus();
        if (UpdatePlayerLoadTransition(gameTime.ElapsedGameTime))
        {
            PauseChocoboJourneyInput();
            return false;
        }
        if (UpdateWindowCloseConfirmation())
        {
            PauseChocoboJourneyInput();
            PollModalRecoveryControls();
            return false;
        }
        worldMapFade.Advance(gameTime.ElapsedGameTime, texturePresentedScene);
        if (worldMapFade.HoldOutgoingFrame)
        {
            fieldAudio?.Update();
            return false;
        }
        if (authoringExitRequested && localizationWorkbench.Enabled && !dialogContext.IsBusy)
        {
            PollModalRecoveryControls();
            UpdateLocalizationAuthoring(gameTime.ElapsedGameTime);
            return false;
        }
        if (dialogContext.IsBusy)
        {
            PauseChocoboJourneyInput();
            PollModalRecoveryControls();
            dialogInputBlocked = true;
            UpdateGameConfirmation();
            return false;
        }
        if (dialogInputBlocked)
        {
            keyboard.SuppressHeldUiInput();
            drainUiButtons = true;
            dialogInputBlocked = false;
        }
        if (shortcut == WindowShortcut.ToggleMode)
        {
            ToggleWindowMode();
        }
        if (UpdateCrossover(gameTime))
        {
            return InFf7 && crossoverSetup is null && !focusPaused && !updateSave.Paused;
        }
        if (!chocoboJourneyActive)
        {
            UpdateAchievements();
        }
        if (UpdateFocusPause())
        {
            if (!chocoboJourneyActive && languageChange is null && lightingEditor is null && lightingRebinding is null && !updateSave.Paused)
            {
                PumpModPublications();
            }
            return false;
        }
        if (UpdateChocoboJourney(gameTime))
        {
            return false;
        }
        if (PollScene3DShortcut() || UpdateLightingAuthoring(gameTime))
        {
            return false;
        }
        if (PollPausedUpdateControls())
        {
            return false;
        }
        autoPlayAdvancedThisFrame = false;
        if (!userPaused)
        {
            world?.AdvanceSceneLighting(gameTime.ElapsedGameTime, battleEntryTransition is not null);
        }
        if (battleEntryTransition is not null)
        {
            resourceHost?.Pump(boundaryReason: GameResourceHost.BattlePublicationBoundary);
            UpdateBattleEntry(gameTime);
            return false;
        }
        ApplyDisplaySettings();
        try
        {
            SynchronizeGuardianModProfile();
            if (languageChange is null)
            {
                PumpModPublications();
            }
            else
            {
                UpdateLanguageChange();
            }
            bool extendedRosterEnabled = session.State.CharacterVitals?.ExtendedRosterEnabled == true;
            world?.SynchronizeGameplayTuning();
            if ((session.State.CharacterVitals?.ExtendedRosterEnabled == true) != extendedRosterEnabled)
            {
                SynchronizeExtendedRosterCrossover();
                gameMenus?.InvalidateLiveData();
            }
            if (languageChange is null)
            {
                RefreshLocalizationPresentation();
            }
            gameMenus?.RefreshModView();
            if (gameMenus is { IsOpen: true, IsLanguageScreen: true } && !languageInventoryHasProfiles && discoveredLanguages?.IsCompletedSuccessfully == true)
            {
                gameMenus.InvalidateLiveData();
            }
            SynchronizeFieldAudioPause();
            UpdateModLibraryNotifications();
            if (UpdatePlayerMenuTransition(gameTime.ElapsedGameTime))
            {
                presentationTiming.DiscardPendingTime();
                fieldAudio?.Update();
                base.Update(gameTime);
                return true;
            }
            // The display loop may run zero or several game updates against this same physical sample.
            worldCameraActive = CanReadWorldCamera;
            if (worldCameraActive)
            {
                Rectangle bounds = Window.ClientBounds;
                UpdateCameraCursor(worldCameraInput.SampleMouse(physicalInput.ReadMouse(), new Point(bounds.Width / 2, bounds.Height / 2)));
            }
            UpdateDisplayFrame(gameTime);
            SynchronizeFieldVoices();
            return true;
        }
        catch (Exception exception) when (autoPlay?.Running == true)
        {
            ReportAutoPlayHostFailure(exception);
            CaptureErrorIncident(exception, "game runtime");
            Console.Error.WriteLine(exception);
            return false;
        }
    }

    private void UpdateGameFrame(GameTime gameTime)
    {
        worldCameraActive = false;
        long updateStarted = Stopwatch.GetTimestamp();
        fieldAudio?.PumpPendingSegmentMusic();
        SynchronizeMenuPresentation();
        ControllerDevice inputController = controller ?? throw new InvalidOperationException("The graphical host requires its initialized input device.");
        GamePadState pad = physicalInput.ReadController();
        if (physicalInput.CanRead && gameMenus is not null)
        {
            gameMenus.NamingControllerConnected = pad.IsConnected;
        }
        if (autoPlay?.Running != true && !autoPlayFailureHeld)
        {
            SynchronizeNativeNamePrompt();
        }
        KeyboardState keys = physicalInput.ReadKeyboard();
        if (gameMenus?.IsLightingNameEditing == true)
        {
            if (pendingCapture is null)
            {
                controls?.Poll();
            }
            if (!gameMenus.IsLightingNameEditing)
            {
                return;
            }
            if (!lightingNameInputActive)
            {
                gameMenus.ResetLightingPackageNameInput(keys);
                lightingNameInputActive = true;
            }
            else
            {
                gameMenus.PollLightingPackageName(keys, gameTime.ElapsedGameTime);
            }
            keyboard.Read(keys, pad, false);
            keyboard.SuppressHeldUiInput();
            UpdateGameUi(gameTime.ElapsedGameTime, default);
            return;
        }
        lightingNameInputActive = false;
        if (lightingRebinding is not null)
        {
            keyboard.Read(keys, pad, false);
            return;
        }
        keyboard.ControllerPresentation = inputController.Presentation;
        keyboard.ControllerGeneration = inputController.Generation;
        bool wasCapturing = gameMenus?.IsCapturingControls == true;
        bool acceptsInput = physicalInput.CanRead;
        bool capturing = gameMenus?.UpdateControlsCapture(keys, pad, acceptsInput) == true;
        UpdateMenuPresentationHotkey(keys, wasCapturing || capturing || DuelOwnsInput);
        capturingControls = capturing;
        keyboard.RecoveryNavigationEnabled = gameMenus is { IsOpen: true, IsControlsScreen: true };
        bool typingName = gameMenus?.IsTypingName == true || gameMenus?.IsLocalizationTextEditing == true || modelBrowser?.SearchFocused == true || textureBrowser?.SearchFocused == true || gameMenus?.IsGuardianSearchEditing == true || gameMenus?.IsModSearchEditing == true;
        keyboard.GuardianEditorEnabled = gameMenus?.IsGuardianAbilityEditor == true;
        keyboard.ModsManagerEnabled = gameMenus is not null && (gameMenus.IsModManager || ModWorkspaceInput.Handles(gameMenus));
        bool namingNavigation = gameMenus?.IsEditingName == true;
        if (keyboard.TextEntryEnabled != typingName || keyboard.NamingNavigationEnabled != namingNavigation)
        {
            keyboard.SuppressHeldNameInput();
        }
        keyboard.TextEntryEnabled = typingName;
        keyboard.NamingNavigationEnabled = namingNavigation;
        keyboard.NativeButtonsOwnInput = !ErrorReportOwnsInput && DuelOwnsInput;
        EventEngine? scriptedField = ScriptedFieldInputOwner;
        InputFrame input = keyboard.Read(keys, pad, acceptsInput && !capturing, scriptedField?.Scene, mouse: physicalInput.ReadMouse(), worldCamera: CanReadWorldCamera);
        if (playerMenuTransition is not null)
        {
            keyboard.SuppressHeldUiInput();
            fieldAudio?.Update();
            base.Update(gameTime);
            metrics.Update(updateStarted);
            return;
        }
        var currentMovieIdentity = (session.State.FieldId, session.State.MovieIndex, session.State.MovieSource);
        if (session.State.Scene != SceneKind.Movie || movieSkipIdentity != currentMovieIdentity || !acceptsInput)
        {
            movieSkipGesture.Reset();
        }
        movieSkipIdentity = session.State.Scene == SceneKind.Movie ? currentMovieIdentity : null;
        if (capturing)
        {
            movieSkipGesture.Reset();
            UpdateControlsCapturePointer();
            base.Update(gameTime);
            metrics.Update(updateStarted);
            return;
        }
        if (UpdateErrorReport(input))
        {
            if (pendingCapture is null)
            {
                controls?.Poll();
            }
            base.Update(gameTime);
            metrics.Update(updateStarted);
            return;
        }
        if (keyboard.PauseRequested && !saveMenu.IsOpen && gameMenus?.IsOpen != true && sceneInspector is null && modelBrowser is null && textureBrowser is null && scriptedField?.TryPressScriptedStart() != true
            && ActiveBattle?.CanTogglePause(autoPlay?.Running == true ? autoPlay.Paused : userPaused) != false)
        {
            if (autoPlay?.Running == true)
            {
                if (autoPlay.Paused)
                {
                    autoPlay.Resume();
                }
                else
                {
                    autoPlay.Pause();
                }
            }
            else
            {
                userPaused = !userPaused;
                if (!userPaused && !InFf7)
                {
                    if (ActiveBattle is { } battle)
                    {
                        battle.ResumeVibrationAfterPause();
                    }
                    else
                    {
                        world?.ResumeVibrationAfterPause(keyboard.Profile.Controller.VibrationEnabled);
                    }
                }
            }
            SynchronizeUiMoviePause();
        }
        if (userPaused)
        {
            movieSkipGesture.Reset();
            base.Update(gameTime);
            metrics.Update(updateStarted);
            return;
        }
        gameplayClock.Configure(uiPreferences.FastForwardMultiplier, uiPreferences.BattleSpeedPercent);
        world?.ConfigureMovementSpeeds(uiPreferences.FieldMovementSpeedPercent, uiPreferences.WorldMovementSpeedPercent);
        if (keyboard.SpeedToggleRequested && gameMenus?.IsNamePrompt != true && !SlotsModalBlocksGameplay && !DuelOwnsInput)
        {
            gameplayClock.ToggleSpeed();
        }
        fieldAudio?.SetSoundSpeed(gameplayClock.EffectiveSpeed(session.State.Scene, events?.IsScriptedInterface == true, ActiveBattle is not null));
        // A capture fences the queue until Draw publishes that exact presented frame.
        if (pendingCapture is null)
        {
            controls?.Poll();
        }
        if (lightingEditor is not null || renderedAutoPlayLoad is not null)
        {
            return;
        }
        if (InFf7 || crossoverSetup is not null)
        {
            base.Update(gameTime);
            metrics.Update(updateStarted);
            return;
        }
        UpdateDiagnosticExit(gameTime);
        noticeWindow.Advance(gameTime.ElapsedGameTime);
        drawPointNoticeSeconds = Math.Max(0, drawPointNoticeSeconds - gameTime.ElapsedGameTime.TotalSeconds);
        if (session.State.Scene == SceneKind.Title)
        {
            RefreshCompletedDiscovery();
        }
        if (UpdateAutoPlay(gameTime, input))
        {
            base.Update(gameTime);
            metrics.Update(updateStarted);
            return;
        }
        if (UpdateCompletedGame(input))
        {
            base.Update(gameTime);
            metrics.Update(updateStarted);
            return;
        }
        if (UpdateStartup(gameTime.ElapsedGameTime, input))
        {
            base.Update(gameTime);
            metrics.Update(updateStarted);
            return;
        }
        if (session.State.NativeGameOver is not null)
        {
            UpdateAchievements(force: true);
            ReplacePlayerSession(resourceHost?.CreateColdSession() ?? GameWorld.CreateColdProcess(options));
            titleSelection = 0;
            drainUiButtons = true;
            PlayTitleMusic();
            base.Update(gameTime);
            metrics.Update(updateStarted);
            return;
        }
        if (session.State.Scene == SceneKind.Title)
        {
            PlayTitleMusic();
            OfferDisplayLanguageIfNeeded();
        }
        UpdateAutoSaveRequest(gameTime.ElapsedGameTime);
        UpdateNativeFontPresentation();
        if (UpdateLocalizationAuthoring(gameTime.ElapsedGameTime, input))
        {
            fieldAudio?.Update();
            base.Update(gameTime);
            metrics.Update(updateStarted);
            return;
        }
        if (fieldEditor is null && !BattleModalBlocksGameplay && gameMenus?.IsNamePrompt != true && (UpdateTextureBrowserUi(input) || UpdateModelBrowserUi(input, gameTime.ElapsedGameTime) || UpdateSceneInspectorUi(input) || UpdateBattleDebugUi(input)))
        {
            movieSkipGesture.Reset();
            fieldAudio?.Update();
            base.Update(gameTime);
            metrics.Update(updateStarted);
            return;
        }
        if (!BattleModalBlocksGameplay && (UpdateTripleTriadUi(gameTime.ElapsedGameTime, input) || UpdateGameUi(gameTime.ElapsedGameTime, input)))
        {
            movieSkipGesture.Reset();
            fieldAudio?.Update();
            base.Update(gameTime);
            metrics.Update(updateStarted);
            return;
        }
        if (!BattleModalBlocksGameplay && UpdatePlayerSaves(input))
        {
            movieSkipGesture.Reset();
            fieldAudio?.Update();
            base.Update(gameTime);
            metrics.Update(updateStarted);
            return;
        }
        if (!BattleModalBlocksGameplay)
        {
            TryAutoSave();
        }
        TimeSpan gameplayElapsed = gameplayClock.Advance(gameTime.ElapsedGameTime, session.State.Scene, events?.IsScriptedInterface == true, ActiveBattle is not null);
        world?.AdvanceDebug(gameplayElapsed);
        if (UpdateBattle(gameplayElapsed, input, gameTime.ElapsedGameTime))
        {
            if (battleEntryTransition is null)
            {
                fieldAudio?.Update();
            }
            base.Update(gameTime);
            metrics.Update(updateStarted);
            return;
        }
        if (session.State.Scene == SceneKind.Title)
        {
            if (input.MenuVertical != 0)
            {
                int nextSelection = (titleSelection + (input.MenuVertical > 0 ? 1 : -1) + titleActions.Length) % titleActions.Length;
                if (titleSelection != nextSelection)
                {
                    fieldAudio?.PlayUiSound(GameUi.MenuSound.Move);
                }
                titleSelection = nextSelection;
            }
            if (input.Confirm || ReadTitlePointer())
            {
                fieldAudio?.PlayUiSound(GameUi.MenuSound.Confirm);
                if (titleActions[titleSelection].Action == TitleAction.NewGamePlus)
                {
                    if (playerSaves.ReadCompletedEntries().Count == 0)
                    {
                        RefreshCompletedDiscovery(force: true);
                        ShowSaveNotice(LocalizeUiText("ngplus.no-sources", "No compatible Completed Game saves are available. Choose another save or return after completing the game."));
                    }
                    else
                    {
                        saveMenu.Open(PlayerSaveMenuMode.CompletedSource, uiPreferences.SaveLoadLayout);
                        keyboard.SuppressHeldMenuNavigation();
                    }
                }
                else if (titleActions[titleSelection].Action == TitleAction.NewGame)
                {
                    newGameMagicPreferences = newGameMagicPreferences with { ChocoboWorldMode = DefaultChocoboWorldMode };
                    gameMenus!.Open("new-game-options", false);
                }
                else if (titleActions[titleSelection].Action == TitleAction.Continue)
                {
                    OpenPlayerSaveMenu(PlayerSaveMenuMode.Load);
                }
                else if (titleActions[titleSelection].Action == TitleAction.Language)
                {
                    gameMenus!.Open("language");
                }
                else
                {
                    gameMenus!.Open("config", false);
                }
            }
            if (input.Cancel)
            {
                fieldAudio?.PlayUiSound(GameUi.MenuSound.Cancel);
                gameMenus!.ShowTitleExitConfirmation(ExitGame);
            }
        }
        else if (session.State.Scene == SceneKind.Movie)
        {
            UpdateMovie(gameTime, input);
        }
        else if (session.State.Scene == SceneKind.WorldMap)
        {
            UpdateWorldMap(gameplayElapsed, input);
        }
        else
        {
            UpdateField(gameplayElapsed, gameTime.ElapsedGameTime, input);
        }
        PreserveCompletedMovieFrame();
        if (session.State.Scene != SceneKind.Movie && movie is not null)
        {
            movie.Dispose();
            movie = null;
            movieIndex = -1;
            world?.ReleaseMovieRenderer();
        }
        ResumeGameplayAudio();
        fieldAudio?.Update();
        base.Update(gameTime);
        metrics.Update(updateStarted);
    }

    private void PollModalRecoveryControls()
    {
        if (pendingCapture is null)
        {
            controls?.Poll(ModalRecoveryControlPolicy.Allows);
        }
    }

    internal void ResumeGameplayAudio()
    {
        if (!resumeGameplayAudio || world is null || world.Field is null && world.WorldScene is null)
        {
            return;
        }
        fieldAudio?.SetPlaybackResumePositions(session.State.AudioPresentation);
        fieldAudio?.ResumeMusic(session.State.GlobalSoundProcess?.MusicPlayback);
        if (session.State.Scene != SceneKind.WorldMap)
        {
            world.Events.ResumeGameplayLoopSounds();
        }
        session.SetAudioPresentation(null);
        resumeGameplayAudio = false;
    }

    private GameWorld CreateWorld()
    {
        GameWorld next = AllocatePlayerWorld(session, movieClock);
        next.PendingFieldRestore = incomingAutoPlayFieldRestore;
        incomingAutoPlayFieldRestore = null;
        next.PrepareSavedBattleLoadouts();
        ConfigureWorldPresentation(next);
        return next;
    }

    private GameWorld AllocatePlayerWorld(GameSession owner, MovieClock clock, GameResourceHost? selected = null)
    {
        selected ??= resourceHost;
        selected?.PrepareStartupGameplayDifficulty(owner.State.GameplayPreferences.Difficulty);
        return new GameWorld(owner, options.GameDirectory, clock, selected?.Resources, options.AudioEnabled, readSceneMods: () => selected?.SceneMods ?? Memoria.FF8.Mods.FieldSceneMods.Empty, modelOverrides: selected, readGameplayPolicy: () => selected?.GameplayPolicy ?? GameplayTuningPolicy.Empty, applyEncounterMods: selected is null ? null : selected.ApplyEncounterMods, audioOutput: audioOutput)
        {
            ReadTutorialPreferences = ReadCurrentUiPreferences,
            ReadCrossoverCardArt = ReadCrossoverCardArtwork,
            AllocateSoftwareFieldFramebuffer = options.SoftwareRenderer,
            PrepareGatewayBackgroundAtlas = !options.SoftwareRenderer,
            CaptureEditorPicking = fieldEditor is not null,
            EditorInitialScene = fieldEditor?.StartupScene,
            EditorInitialParty = fieldEditor is null ? null : FieldEditorStartup.FieldParty(options, fieldEditor.TestState),
            EditorInitialLocalMemory = fieldEditor is null ? null : EditorLocals(fieldEditor.TestState),
            EditorInitialNamedMemory = fieldEditor?.TestState?.NamedVariables
        };
    }

    private void ConfigureWorldPresentation(GameWorld next)
    {
        next.SetCrossoverAppearance(crossWorldAppearance);
        next.ConfigureCrossover(() => crossover, saved => crossover = saved, () => ff7Mount.Open(options, ActiveResourceHost.Mods.Catalog), options.Ff9GameDirectory);
        next.DeferFieldDepartureCapture = true;
        next.HostPhaseTiming = diagnosticHostPhaseTiming;
        next.ConfigureMovementSpeeds(uiPreferences.FieldMovementSpeedPercent, uiPreferences.WorldMovementSpeedPercent);
        fieldAudio?.Attach(next.Events);
        drawPointNoticeSeconds = 0;
        next.Events.DrawPointMagicAcquired += _ =>
        {
            if (next.Events.Scene.DrawPointInteraction is { SharedSelection: true } && next.Events.ReadDrawPointStockAward() is { } award)
            {
                drawPointAward = award;
                drawPointNoticeScene = next.Events.Scene;
                drawPointNoticeSeconds = 2.5;
            }
        };
        next.WorldVehicleSound += frame => fieldAudio?.PresentWorldVehicleSounds(frame);
        resumeGameplayAudio = session.State.EventState is not null || session.State.DepartingFieldState is not null || session.State.WorldEventState is not null;
    }

    private void UpdateMovie(GameTime gameTime, InputFrame input, bool automatic = false)
    {
        try
        {
            if (!automatic && movieSkipGesture.Update(gameTime.ElapsedGameTime, keyboard.CancelHeld, skipAllowed: !InteractiveFieldMovies.RequiresPlayerInput(session.State)))
            {
                world ??= CreateWorld();
                world.EnsureField();
                world.Apply(new PlayerAction(PlayerActionKind.SkipMovie));
                return;
            }
            if (world is null && session.State.EventState is not null)
            {
                world = CreateWorld();
                world.EnsureField();
            }
            if (movie is null || movieIndex != session.State.MovieIndex || movieDiscIndex != movieClock.SourceDiscIndex)
            {
                movie?.Dispose();
                string directory = movieClock.ToolsDirectory;
                string path = movieClock.SourcePath;
                Memoria.FF8.Media.MovieInformation information = movieClock.Prepare();
                Memoria.FF8.Media.MovieInformation presentationInformation = movieClock.PreparePresentation();
                // Resume from the actual last decoded frame. Wall-clock/audio position can be ahead
                // when drawing falls behind and must not skip native callbacks on decoder restart.
                double startSeconds = movieClock.State.FrameIndex / information.FramesPerSecond;
                var subtitles = resourceHost?.ResolveMovieSubtitles(movieClock.SourceDiscIndex, session.State.MovieIndex);
                movie = new MoviePresentation(GraphicsDevice, audioOutput, directory, path, startSeconds, presentationInformation, options.AudioEnabled, information, subtitles);
                movieIndex = session.State.MovieIndex;
                movieDiscIndex = movieClock.SourceDiscIndex;
                error = null;
            }
            if (!automatic && world?.HasCurrentFieldAllocation == true)
            {
                UpdateFieldDialogueInput(input, keyboard.HeldFieldButtons, allowVoiceAdvance: false);
            }
            int playbackField = session.State.FieldId;
            int playbackMovie = session.State.MovieIndex;
            NativeMovieSource playbackSource = MovieClock.RequireSource(session.State);
            movie.Update((playback, seconds) =>
            {
                if (world is not null && !fieldFaulted)
                {
                    long before = world.Events.Frame;
                    bool active = world.AdvanceMovieFrame(playback, seconds, options.ControlStep ? 0 : -input.Horizontal, options.ControlStep ? 0 : input.Vertical);
                    if (world.Events.Frame != before)
                    {
                        metrics.Simulate(1);
                    }
                    return active;
                }
                session.SetMoviePlayback(playback);
                session.SetMoviePosition(seconds);
                return session.State.Scene == SceneKind.Movie && session.State.MovieIndex == playbackMovie && session.State.FieldId == playbackField && session.State.MovieSource == playbackSource;
            }, movieClock.SetPresentationFrame);
            if (session.State.Scene != SceneKind.Movie || session.State.MovieIndex != playbackMovie || session.State.FieldId != playbackField || session.State.MovieSource != playbackSource)
            {
                fieldSeconds = 0;
                return;
            }
            if (world?.HasCurrentFieldAllocation == true)
            {
                UpdateDialoguePages(gameTime.ElapsedGameTime);
            }
            session.SetMoviePlayback(movie.Playback);
            session.SetMoviePosition(movie.PositionSeconds);
            if (movie.Error is string playbackError)
            {
                if (automatic)
                {
                    throw new InvalidDataException(playbackError);
                }
                if (error != playbackError)
                {
                    Console.Error.WriteLine(playbackError);
                }
                error = playbackError;
            }
            if (movie.Finished)
            {
                Console.WriteLine($"movie-complete={movieIndex} position={movie.PositionSeconds:F3} video-eof=true audio-drained=true");
                session.CompleteMovie();
            }
        }
        catch (EventScriptException exception) when (!automatic)
        {
            error = exception.Message;
            fieldFaulted = true;
            CaptureErrorIncident(exception, "game runtime");
            Console.Error.WriteLine(exception);
        }
        catch (Exception exception) when (!automatic)
        {
            error = $"Movie playback failed: {exception.Message}";
            CaptureErrorIncident(exception, "game runtime");
            Console.Error.WriteLine(exception);
        }
    }

    private readonly LocationMovementGate locationMovement = new();

    private void UpdateField(TimeSpan elapsed, TimeSpan realElapsed, InputFrame input)
    {
        using DiagnosticHostPhaseTiming.Scope sceneUpdate = diagnosticHostPhaseTiming.Measure(DiagnosticHostPhase.SceneUpdate);
        if (fieldFaulted && field?.Id == session.State.FieldId)
        {
            return;
        }
        try
        {
            fieldEditor?.ReportLoadStage(FieldEditorLoadStage.LoadingField);
            world ??= CreateWorld();
            if (world.EnsureField())
            {
                presentedDialogue = null;
                dialoguePages.Clear();
                error = null;
                fieldFaulted = false;
                fieldRenderFaulted = false;
                Console.WriteLine($"loaded={field!.Id}:{field.Name} models={field.Models.Count} tiles={field.Background.Count}");
            }
            fieldEditor?.ReportLoadStage(FieldEditorLoadStage.InitializingField);
            locationMovement.Observe(events!.Scene, realElapsed, events.FieldFade?.Physical.Mode is not (null or 0));
            if (!options.ControlStep)
            {
                input = locationMovement.Filter(input);
            }
            if (SynchronizeNativeNamePrompt())
            {
                return;
            }
            // Loading or restoring a field can reveal an input owner after the clock was sampled.
            if (elapsed > realElapsed && events!.IsScriptedInterface)
            {
                elapsed = realElapsed;
            }
            if (events!.PartyMenu is not null)
            {
                UpdatePartyMenu(elapsed, input);
                return;
            }
            SynchronizeFieldVoices();
            NativeLimitProgress? previousLimits = session.State.LimitProgress;
            bool handledDialogue = UpdateFieldDialogueInput(input, locationMovement.FilterButtons(keyboard.HeldFieldButtons), allowVoiceAdvance: true);
            UpdateDialoguePages(elapsed);
            if (!handledDialogue && events.IsUserControlEnabled)
            {
                ActorState? player = events.PlayerActor;
                if (player is { Active: true, Visible: true })
                {
                    if (keyboard.UiDetailRequested)
                    {
                        metrics.Simulate(world.Apply(new PlayerAction(PlayerActionKind.CardChallenge, Value: -1)).FramesAdvanced);
                    }
                    else if (input.Confirm)
                    {
                        metrics.Simulate(world.Apply(new PlayerAction(PlayerActionKind.Confirm)).FramesAdvanced);
                    }
                    else if (input.Cancel)
                    {
                        metrics.Simulate(world.Apply(new PlayerAction(PlayerActionKind.Cancel)).FramesAdvanced);
                    }
                }
            }
            if (PresentAngeloLearning(previousLimits) || events.NextTrigger.Kind == PlayerTriggerKind.FieldTransition)
            {
                fieldSeconds = 0;
                return;
            }
            fieldSeconds += options.ControlStep ? 0 : elapsed.TotalSeconds;
            while (fieldSeconds + 1e-9 >= 1d / EventEngine.SimulationFps)
            {
                fieldSeconds -= 1d / EventEngine.SimulationFps;
                previousLimits = session.State.LimitProgress;
                if ((input.Horizontal != 0 || input.Vertical != 0) && events.IsUserControlEnabled && !events.IsMovementBlockedByDialogue)
                {
                    metrics.Simulate(world.Apply(new PlayerAction(PlayerActionKind.Move, Horizontal: -input.Horizontal, Vertical: input.Vertical)).FramesAdvanced);
                }
                else
                {
                    events.Step();
                    metrics.Simulate(1);
                }
                world.CommitFieldPresentation();
                if (PresentAngeloLearning(previousLimits))
                {
                    fieldSeconds = 0;
                    return;
                }
                if (session.State.Scene != SceneKind.Field || session.State.FieldId != field!.Id || events.NextTrigger.Kind is PlayerTriggerKind.FieldTransition or PlayerTriggerKind.NativeGameOver || events.PendingInteractiveBattle is not null || events.PendingTripleTriad is not null || events.Scene.NativeTutorial is not null || events.CurrentDialogue?.IsNamePrompt == true)
                {
                    SynchronizeNativeNamePrompt();
                    fieldSeconds = 0;
                    return;
                }
                if (elapsed > realElapsed && events.IsScriptedInterface)
                {
                    // Let the next host update sample input at real time before advancing this interface.
                    fieldSeconds = 0;
                    return;
                }
            }
        }
        catch (Exception exception)
        {
            error = exception.Message;
            fieldFaulted = true;
            if (!CanOpenEditorLayout)
            {
                CaptureErrorIncident(exception, "game runtime");
            }
            Console.Error.WriteLine(exception);
        }
    }

    private void OnTextInput(object? sender, TextInputEventArgs args)
    {
        if (!physicalInput.CanRead || playerLoadTransition.Active || TraceModalOpen || windowCloseDecision is not null)
        {
            return;
        }
        if (lightingEditor is not null)
        {
            lightingEditor.OnTextInput(args.Character);
            return;
        }
        if (scene3DTransformMode is not null)
        {
            TypeScene3DTransform(args.Character);
            return;
        }
        if (gameMenus?.IsLightingNameEditing == true)
        {
            gameMenus.EnterLightingPackageName(args.Character);
            return;
        }
        if (lightingRebinding is not null)
        {
            return;
        }
        if (InFf7)
        {
            ff7Scene?.EnterText(args.Character, args.Key);
            return;
        }
        if (localizationWorkbench.Enabled && localizationWorkbench.OwnsKeyboard)
        {
            if (!char.IsControl(args.Character))
            {
                authoringTextInput?.ReceiveCharacter(args.Character);
            }
            return;
        }

        if (DuelOwnsInput)
        {
            return;
        }
        if (textureBrowser?.SearchFocused == true)
        {
            if (args.Character == '\b')
            {
                textureBrowser.Backspace();
            }
            else
            {
                textureBrowser.TextInput(args.Character);
            }
            return;
        }
        if (modelBrowser?.SearchFocused == true)
        {
            if (args.Character == '\b')
            {
                modelBrowser.Backspace();
            }
            else
            {
                modelBrowser.TextInput(args.Character);
            }
            return;
        }
        if (gameMenus?.IsCatalogSearchEditing == true && args.Character is '\b' or '\u007f')
        {
            return;
        }
        if (keyboard.AllowsNameText(args.Key))
        {
            if (gameMenus?.EnterGameplayNumberCharacter(args.Character) != true && gameMenus?.EnterLocalizationCharacter(args.Character) != true && gameMenus?.EnterFontSearchCharacter(args.Character) != true && gameMenus?.EnterModSearchCharacter(args.Character) != true && gameMenus?.EnterGuardianSearchCharacter(args.Character) != true)
            {
                gameMenus?.EnterNameCharacter(args.Character);
            }
        }
    }

    private void UpdateWorldMap(TimeSpan elapsed, InputFrame input)
    {
        using DiagnosticHostPhaseTiming.Scope sceneUpdate = diagnosticHostPhaseTiming.Measure(DiagnosticHostPhase.SceneUpdate);
        if (fieldFaulted)
        {
            return;
        }
        try
        {
            world ??= CreateWorld();
            if (world.EnsureField())
            {
                presentedDialogue = null;
                dialoguePages.Clear();
                worldSimulationClock.Reset();
                error = null;
                Console.WriteLine($"loaded=world entry={session.State.WorldArrival}");
            }
            if (!ReferenceEquals(worldSimulationOwner, world.WorldScene))
            {
                worldSimulationOwner = world.WorldScene;
                worldSimulationClock.Reset();
            }
            locationMovement.Observe(world.WorldScene!, elapsed, false);
            input = locationMovement.Filter(input);
            UpdateDialoguePages(elapsed);
            SynchronizeFieldVoices();
            DialogueState? dialogue = world.CurrentDialogue;
            if (dialogue != presentedDialogue)
            {
                presentedDialogue = dialogue;
                selectedChoice = dialogue?.InitialChoice ?? 0;
            }
            if (dialogue is { Operation: WorldMapScene.NativeEventChoiceOperation })
            {
                int choice = dialogue.InitialChoice ?? throw new InvalidDataException("Native world choice has no selected row.");
                PlayerAction? action = input.Confirm && dialogue.CanConfirm ? new PlayerAction(PlayerActionKind.Choose, choice) : null;
                if (action is null && world.WorldScene?.State.EventUi?.HasPendingChoice == true)
                {
                    ushort buttons = input.Confirm ? (ushort)0x40 : input.Cancel ? (ushort)0x10 : input.MenuVertical < 0 ? (ushort)0x1000 : input.MenuVertical > 0 ? (ushort)0x4000 : (ushort)0;
                    if (buttons != 0)
                    {
                        action = new PlayerAction(PlayerActionKind.Wait, WorldButtons: buttons);
                    }
                }
                if (action is not null)
                {
                    metrics.Simulate(world.Apply(action).FramesAdvanced);
                    return;
                }
            }
            else if (dialogue is { FirstChoice: not null, LastChoice: not null })
            {
                if (DialoguePresentation.ResolveInput(dialogue, input, ref selectedChoice, enteredName) is PlayerAction action && !AdvanceDialoguePages())
                {
                    metrics.Simulate(world.Apply(action).FramesAdvanced);
                    dialoguePages.Complete(dialogue);
                    return;
                }
            }
            else if (dialogue is { CanConfirm: true } && input.Confirm)
            {
                if (!AdvanceDialoguePages())
                {
                    metrics.Simulate(world.Apply(new PlayerAction(PlayerActionKind.Confirm)).FramesAdvanced);
                    dialoguePages.Complete(dialogue);
                }
                return;
            }
            WorldCameraSettings? settings = keyboard.Profile.WorldCamera.Modern ? keyboard.Profile.WorldCamera : null;
            worldCameraActive = CanReadWorldCamera;
            if (worldCameraActive)
            {
                worldCameraInput.SampleButtons(input.CameraCenter, keyboard.HeldControlButtons);
            }
            worldSimulationClock.Accumulate(options.ControlStep ? TimeSpan.Zero : elapsed);
            while (worldSimulationClock.TryStep(WorldMapScene.SimulationFps))
            {
                NativeLimitProgress? previousLimits = session.State.LimitProgress;
                ushort buttons = locationMovement.FilterButtons(keyboard.HeldControlButtons);
                InputFrame step = input;
                if (settings is not null)
                {
                    if (worldCameraActive && CanReadWorldCamera)
                    {
                        step = worldCameraInput.Consume(input, ref buttons);
                    }
                    else
                    {
                        worldCameraActive = false;
                        step = input with { CameraHorizontal = 0, CameraVertical = 0, CameraZoom = 0, CameraCenter = false };
                        buttons = (ushort)(buttons & ~2);
                    }
                }
                WorldOrbitCamera? previousCamera = session.State.World?.OrbitCamera;
                PlayerAction action = ControllerGameplayInput.CreateWorldAction(step, session.State, buttons, settings);
                metrics.Simulate(world.Apply(action).FramesAdvanced);
                NotifyCameraChange(previousCamera, action.CameraSettings);
                if (PresentAngeloLearning(previousLimits) || session.State.Scene != SceneKind.WorldMap)
                {
                    worldSimulationClock.Reset();
                    return;
                }
            }
        }
        catch (Exception exception)
        {
            error = exception.Message;
            fieldFaulted = true;
            CaptureErrorIncident(exception, "game runtime");
            Console.Error.WriteLine(exception);
        }
    }

    private void SaveCheckpoint(string path)
    {
        if (ActiveBattle is not null || session.HasActiveBattle)
        {
            throw new InvalidOperationException("Research checkpoints require a boundary outside battle.");
        }
        CaptureSession();
        session.Save(path);
    }

    private void CaptureSession()
    {
        world?.CaptureBattleState();
        if (world?.PendingEntityName is not null && gameMenus?.IsNamePrompt == true)
        {
            session.SetEntityNameDraft(gameMenus.NameDraft);
        }
        if (session.State.Scene == SceneKind.WorldMap)
        {
            world?.EnsureField();
            // Persistence prepares the dormant field snapshot once, after all live owners have been captured.
        }
        else if (events is not null && world?.HasCurrentFieldAllocation == true)
        {
            DialogueState? dialogue = events.CurrentDialogue;
            session.SetDialogueDraft(dialogue is null ? null : new DialogueDraft(dialogue.Channel, dialogue.MessageId, selectedChoice, gameMenus?.IsNamePrompt == true ? gameMenus.NameDraft : enteredName));
        }
        else if (events?.HasFieldProgram == true)
        {
            session.SetDepartingFieldState(events.Capture());
        }
    }

    private bool UpdatePlayerSaves(InputFrame input)
    {
        if (saveMenu.IsOpen)
        {
            UpdatePlayerSavePointer();
            UpdatePlayerSaveMenuAsync(input);
            return true;
        }
        if (input.LoadMenu || input.SaveMenu)
        {
            if (!input.LoadMenu && session.InputConfiguration?.CommandSeals.HasFlag(NativeCommandSeal.Save) == true)
            {
                ShowSaveNotice(NativeFieldMenuSeals.BlockedMessage);
                return true;
            }
            OpenPlayerSaveMenu(input.LoadMenu ? PlayerSaveMenuMode.Load : PlayerSaveMenuMode.Save);
            return true;
        }
        if (input.Save || input.QuickLoad)
        {
            try
            {
                if (input.QuickLoad)
                {
                    OpenPlayerSaveMenu(PlayerSaveMenuMode.QuickLoad);
                }
                else
                {
                    SavePlayerSlot(0);
                    if (!InFf7)
                    {
                        fieldAudio?.PlayUiSound(GameUi.MenuSound.SaveLoadComplete);
                    }
                }
            }
            catch (Exception exception)
            {
                if (!InFf7 && !input.QuickLoad)
                {
                    fieldAudio?.PlayUiSound(GameUi.MenuSound.Error);
                }
                ShowSaveNotice($"{(input.QuickLoad ? "Quick load" : "Quick save")} failed: {exception.Message}");
                Console.Error.WriteLine(exception);
            }
            return true;
        }
        return false;
    }

    private void OpenPlayerSaveMenu(PlayerSaveMenuMode mode)
    {
        if (mode is PlayerSaveMenuMode.Save or PlayerSaveMenuMode.QuickSave)
        {
            try
            {
                if (InFf7)
                {
                    if (ff7Scene?.CanSaveMemoria != true)
                    {
                        throw new InvalidOperationException("Saving is unavailable at the current FFVII boundary.");
                    }
                }
                else
                {
                    if (world is null || session.State.Scene == SceneKind.Title || PlayerSaveFaulted)
                    {
                        throw new InvalidOperationException("Start or load a running game before saving.");
                    }
                    _ = world.CaptureGameplaySave();
                }
            }
            catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException or InvalidDataException)
            {
                ShowSaveNotice(exception.Message);
                return;
            }
        }
        if (movie is not null)
        {
            session.SetMoviePosition(movie.PositionSeconds);
            session.SetMoviePlayback(movie.Playback);
            movie.Dispose();
            movie = null;
            movieIndex = -1;
        }
        saveMenu.SetStore(playerSaves);
        savesWindowUi = null;
        saveMenu.Open(mode, uiPreferences.SaveLoadLayout);
        keyboard.SuppressHeldMenuNavigation();
    }

    private bool PlayerSaveFaulted => fieldFaulted || fieldRenderFaulted || events?.LastFault is not null;

    private void PreparePlayerSlotSave()
    {
        if (PlayerSaveFaulted)
        {
            throw new InvalidOperationException("The game stopped at a script or rendering fault. Load a running save before saving.");
        }
        if (movie is not null)
        {
            session.SetMoviePosition(movie.PositionSeconds);
            session.SetMoviePlayback(movie.Playback);
        }
        CaptureSession();
    }

    private void SavePlayerSlot(int slot)
    {
        if (InFf7)
        {
            var saved = ff7Scene!.CapturePlayerSave(slot);
            playerSaves.SaveFf7(slot, saved);
            crossover = saved;
            ff7Scene.ShowNotice(slot == 0 ? "Quick Saved" : "Saved", slot == 0 ? GameUi.NoticeWindow.QuickSaveDurationSeconds : GameUi.NoticeWindow.DefaultDurationSeconds);
            return;
        }
        PreparePlayerSlotSave();
        if (achievements is { HasPendingProfileWrite: true })
        {
            UpdateAchievements(force: true);
        }
        playerSaves.Save(slot, session, ValidatePlayerState, writeGameplay: WritePlayerGameplaySave, combinedSession: crossover is not null);
        if (slot == 0)
        {
            ShowSaveNotice("Quick Saved", GameUi.NoticeWindow.QuickSaveDurationSeconds);
        }
        else
        {
            noticeWindow.Clear();
        }
    }

    private GameState WritePlayerGameplaySave(string path, Action<GameState>? validateContinuation, DateTime? savedAtUtc)
    {
        if (InFf7)
        {
            if (ff7Scene?.CanSave != true)
            {
                throw new InvalidOperationException("Saving is unavailable at the current FFVII boundary.");
            }
            Memoria.FF7.Runtime.CombinedSessionSave saved = ff7Scene.Capture();
            GameState ff8 = ReadWithPlayerProfile(resourceHost!, selectProfile => RestoreFf8Payload(saved, selectProfile));
            validateContinuation?.Invoke(ff8);
            Memoria.FF7.Runtime.CombinedSessionCodec.Save(path, saved);
            crossover = saved;
            return ff8;
        }
        if (world is null)
        {
            throw new InvalidOperationException("Start or load a game before saving.");
        }
        return crossover is null ? world.WriteGameplaySave(path, validateContinuation, savedAtUtc, fieldAudio?.CapturePlaybackPositions()) : WriteCombinedPlayerSave(path, validateContinuation, savedAtUtc);
    }

    private GameState ReadPlayerState(string path)
    {
        if (resourceHost is not { } live)
        {
            return PlayerStateLoader.LoadConfigured(path, options);
        }
        using FileStream source = File.OpenRead(path);
        return ReadWithPlayerProfile(live, selectProfile => PlayerStateLoader.LoadForPlayer(source, path, options.GameDirectory, live, world?.ValidationAssets, selectProfile));
    }

    private static GameState ReadWithPlayerProfile(GameResourceHost live, Func<Func<BattleDifficulty, GameResourceHost>, GameState> read)
    {
        GameResourceHost? independent = null;
        try
        {
            return read(difficulty => (independent ??= OpenIndependentPlayerReadProfile(live, difficulty)) ?? live);
        }
        finally
        {
            independent?.Dispose();
        }
    }

    private static GameResourceHost? OpenIndependentPlayerReadProfile(GameResourceHost? live, BattleDifficulty difficulty)
    {
        // A save read must preserve any difficulty change already queued by the live session.
        return live is not null && !live.HasStableGameplayDifficulty(difficulty) ? live.OpenIndependentGameplayProfile(difficulty, watch: false) : null;
    }

    private void ValidatePlayerState(GameState state)
    {
        if (state.Scene == SceneKind.Movie && state.EventState is null)
        {
            return;
        }
        GameResourceHost? live = resourceHost;
        using GameResourceHost? independent = state.CompletedGame is null ? OpenIndependentPlayerReadProfile(live, state.GameplayPreferences.Difficulty) : null;
        GameResourceHost? selected = independent ?? live;
        GameSession candidateSession = new(state);
        using MovieClock candidateClock = new(candidateSession, options.GameDirectory, options.MediaToolsDirectory, selected is null ? null : selected.ResolveGameFile);
        using GameWorld candidate = AllocateDetachedPlayerWorld(candidateSession, candidateClock, selected);
        candidate.EnsureField();
    }

    private GameWorld AllocateDetachedPlayerWorld(GameSession candidateSession, MovieClock candidateClock, GameResourceHost? selected)
    {
        GameAssets? sharedAssets = ReferenceEquals(selected, resourceHost) ? world?.ValidationAssets : null;
        return new(candidateSession, options.GameDirectory, candidateClock, selected?.Resources, sharedAssets: sharedAssets, readSceneMods: () => selected?.SceneMods ?? Memoria.FF8.Mods.FieldSceneMods.Empty, modelOverrides: selected, readGameplayPolicy: () => selected?.GameplayPolicy ?? GameplayTuningPolicy.Empty, applyEncounterMods: selected is null ? null : selected.ApplyEncounterMods);
    }

    private readonly SessionSceneLog sceneLog = new(Console.WriteLine);

    private void LogSessionState(GameState state)
    {
        sceneLog.Write(session, state);
    }

    private EventEngine.PreparedFieldRestore? incomingAutoPlayFieldRestore;

    private void RestorePreparedAutoPlayField(GameState state, EventEngine.PreparedFieldRestore prepared)
    {
        RestorePlayerState(state);
        incomingAutoPlayFieldRestore = prepared;
    }

    private void RestorePlayerState(GameState state)
    {
        ReplacePlayerSession(new GameSession(ChocoboWorldSettings.Migrate(state, resourceHost!.Resources.Source.Edition)));
    }

    private void ReplacePlayerSession(GameSession replacement, MovieClock? preparedClock = null, GameWorld? preparedWorld = null, bool menusPrepared = false)
    {
        if (achievements is { HasPendingProfileWrite: true })
        {
            UpdateAchievements(force: true);
        }
        fieldLocationAutosave.Reset();
        controllerFeedback?.Stop();
        ExitChocoboJourney();
        EndStartup();
        ClearBattlePresentation();
        sceneInspector = null;
        ResetPlayerMenuTransition();
        gameMenus?.Close();
        nativeNamePrompt = null;
        queuedEntityName = null;
        returnToItemMenuAfterNaming = false;
        suppressNativeNameInput = false;
        SynchronizeUiMoviePause();
        movie?.Dispose();
        movie = null;
        movieIndex = -1;
        fieldAudio?.StopAll();
        world?.Dispose();
        world = preparedWorld;
        incomingAutoPlayFieldRestore = null;
        movieClock.Dispose();
        session.StateChanged -= LogSessionState;
        session.CaptureAchievementOwner = null;
        session = replacement;
        nextOriginalAchievementObservation = DateTime.MinValue;
        completedTransfer = null;
        autoSave.Reset(ReadAutoSaveLocation(session.State));
        session.StateChanged += LogSessionState;
        LogSessionState(session.State);
        if (achievements is not null)
        {
            session.CaptureAchievementOwner = achievements.CaptureOwner;
        }
        movieClock = preparedClock ?? new MovieClock(session, options.GameDirectory, options.MediaToolsDirectory, resourceHost is null ? null : resourceHost.ResolveGameFile);
        autoPlay?.BindSession(session);
        gameplayClock = new();
        worldSimulationClock.Reset();
        worldSimulationOwner = null;
        keyboard = new() { Profile = keyboard.Profile };
        movieSkipGesture.Reset();
        movieSkipIdentity = null;
        movieDiscIndex = -1;
        displayedTutorial = null;
        tutorialParentMenu = null;
        nativeTutorialBrowserOpen = false;
        tutorialSeconds = 0;
        guardianPendingModReview = null;
        guardianAcceptedModReview = null;
        guardianAcceptedModState = null;
        updateSave.Cancel();
        userPaused = false;
        capturingControls = false;
        uiMovieSuspended = false;
        resumeGameplayAudio = false;
        presentedFieldTexture = null;
        playerLoadSurfacePending = preparedWorld is not null;
        worldPresentationDeferred = false;
        presentedDialogue = null;
        dialoguePages.Clear();
        selectedChoice = 0;
        enteredName = "Squall";
        noticeWindow.Clear();
        fieldSeconds = 0;
        error = null;
        fieldFaulted = false;
        fieldRenderFaulted = false;
        presentationTiming.DiscardPendingTime();
        presentationPacer.Reset();
        if (!menusPrepared && gameMenus is not null)
        {
            InitializeSessionMenus();
        }
        if (world is not null)
        {
            ConfigureWorldPresentation(world);
        }
    }

    private void ShowSaveNotice(string message, double durationSeconds = GameUi.NoticeWindow.DefaultDurationSeconds)
    {
        ShowSaveNotice(() => message, durationSeconds);
    }

    private void ShowSaveNotice(Func<string> message, double durationSeconds = GameUi.NoticeWindow.DefaultDurationSeconds)
    {
        if (InFf7)
        {
            ff7Scene?.ShowNotice(message, durationSeconds);
            return;
        }
        noticeWindow.Show(message, durationSeconds);
    }

    private GameplayPreferences NewGamePreferences()
    {
        return newGameMagicPreferences with { BattleAllyCount = uiPreferences.BattleAllyCount, AdditionalEnemies = uiPreferences.AdditionalEnemies, ChocoboWorldMode = newGameMagicPreferences.ChocoboWorldMode ?? DefaultChocoboWorldMode, WeaponMagazineRequired = uiPreferences.WeaponMagazineRequired, WeaponUpgradeOrder = uiPreferences.WeaponUpgradeOrder, CardModOnce = uiPreferences.CardModOnce, LimitOncePerTurn = uiPreferences.LimitOncePerTurn, InvincibilityOncePerBattle = uiPreferences.InvincibilityOncePerBattle, SelphieCardSlots = uiPreferences.SelphieCardSlots, DrawOncePerSpell = uiPreferences.DrawOncePerSpell, Difficulty = uiPreferences.Difficulty, AtbMode = uiPreferences.AtbMode, GunbladeMode = uiPreferences.GunbladeMode, BattleAssist = uiPreferences.BattleAssist, TripleTriad = uiPreferences.TripleTriad, GuardianFormsEnabled = uiPreferences.GuardianFormsEnabled };
    }

    private void StartNewGameSession(Memoria.FF7.Runtime.CombinedSessionSave? setup = null)
    {
        if (resourceHost is not null && !resourceHost.TryPrepareGameplayDifficulty(uiPreferences.Difficulty))
        {
            ShowSaveNotice(resourceHost.DifficultyPreparationException(uiPreferences.Difficulty).Message);
            gameMenus?.Open("mods", true);
            return;
        }
        GameSession fresh = resourceHost?.CreateColdSession() ?? GameWorld.CreateColdProcess(options);
        fresh.StartNewGame(fresh.State.NativeBattleMemory);
        fresh.SetGameplayPreferences(NewGamePreferences());
        StopAutoPlayForPlayerSession();
        if (setup != null)
        {
            GameplaySaveComponentDocument roster = CrossoverSaveAdapter.ReadFf8(setup);
            using GameWorld seed = new(fresh, options.GameDirectory, resources: ActiveResourceHost.Resources, modelOverrides: ActiveResourceHost, readGameplayPolicy: () => ActiveResourceHost.GameplayPolicy);
            fresh.Restore(GameplaySaveSessionLoader.RestoreInitialRoster(roster, fresh.State));
        }
        CrossoverAppearance? preparedAppearance = PrepareCrossoverAppearance(setup);
        try
        {
            ReplacePlayerSession(fresh);
            if (setup != null || crossover?.Ff8Payload != null)
            {
                CommitCrossover(setup, null, preparedAppearance);
                preparedAppearance = null;
            }
        }
        finally
        {
            preparedAppearance?.Dispose();
        }
        autoSave.Reset();
        BattleInput[] battleSettingsInputs = uiPreferences.CreateBattleSettingsInputs();
        if (battleSettingsInputs.Length > 0)
        {
            world = CreateWorld();
            foreach (BattleInput input in battleSettingsInputs)
            {
                world.ApplyBattleInput(input);
            }
        }
        presentedDialogue = null;
        dialoguePages.Clear();
        fieldSeconds = 0;
        error = null;
        fieldFaulted = false;
        fieldRenderFaulted = false;
    }

    private object DispatchControl(ControlRequest request)
    {
        if ((autoPlayFieldFrame is not null || autoPlay?.FieldRestorePending == true) && !AllowsPendingAutoPlayBattleControl(request) && !request.Command.Equals("capture", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The automatic field action is still running. Wait for its current movement to finish.");
        }
        if (request.Command.StartsWith("scene3d-", StringComparison.OrdinalIgnoreCase))
        {
            return DispatchScene3DControl(request);
        }
        if (scene3DDraft is not null && request.Command.ToLowerInvariant() is not ("status" or "capture" or "quit" or "ui-input" or "ui-pointer" or "ui-status"))
        {
            throw new InvalidOperationException("Close the current field scene editor before changing gameplay or resources.");
        }
        if (request.Command.StartsWith("lighting-", StringComparison.OrdinalIgnoreCase))
        {
            return DispatchLightingControl(request);
        }
        if (lightingEditor is not null && request.Command.ToLowerInvariant() is not ("status" or "capture" or "quit"))
        {
            throw new InvalidOperationException("The current-scene lighting editor owns the frozen scene. Close it before changing gameplay or resources.");
        }
        CrossoverControlPolicy.EnsureAllowed(request.Command, InFf7, updateSave.Paused);
        if (InFf7 && request.Command.Equals("status", StringComparison.OrdinalIgnoreCase))
        {
            return DispatchCrossoverControl(request with { Command = "world-status" });
        }
        if (InFf7 && request.Command.Equals("capture", StringComparison.OrdinalIgnoreCase))
        {
            pendingCapture = Path.GetFullPath(request.Path ?? Path.Combine(options.ControlDirectory!, "captures", Path.GetFileName(request.Id) + ".png"));
            return new { CapturePath = pendingCapture, ActiveGame = "FFVII", Field = ff7Scene?.Session?.Field.Name, Tick = ff7Scene?.Session?.Machine.Tick, Error = ff7Scene?.Error };
        }
        if (crossover is not null && request.Command.Equals("save", StringComparison.OrdinalIgnoreCase))
        {
            string path = Path.GetFullPath(request.Path ?? options.SavePath);
            WritePlayerGameplaySave(path, ValidatePlayerState, DateTime.UtcNow);
            return new { Path = path, ActiveGame = InFf7 ? "FFVII" : "FFVIII" };
        }
        if (request.Command.StartsWith("world-", StringComparison.OrdinalIgnoreCase))
        {
            return DispatchCrossoverControl(request);
        }
        if (diagnosticDriver is { Finished: false } && request.Command.ToLowerInvariant() is not ("status" or "battle-status" or "quit"))
        {
            throw new InvalidOperationException("The in-process diagnostic driver owns command submission until it exits.");
        }
        if (request.Command.Equals("cancel-update", StringComparison.OrdinalIgnoreCase))
        {
            updateSave.Cancel();
            ff7Scene?.SetFocusPaused(focusPaused);
            SynchronizeUiMoviePause();
            return new { Resumed = true };
        }
        if (request.Command.Equals("quit", StringComparison.OrdinalIgnoreCase))
        {
            if (renderedAutoPlayLoad is not null || autoPlay?.CapturePending == true)
            {
                throw new InvalidOperationException("The automatic exploration checkpoint operation must finish before the host can quit.");
            }
            ExitGame();
            return new { Exiting = true };
        }
        if (request.Command.Equals("graphics-restart", StringComparison.OrdinalIgnoreCase))
        {
            return RestartGraphicsBackend(Memoria.FF8.Platform.GraphicsBackendSelection.Parse(request.Name ?? throw new ArgumentException("A graphics backend is required.")), request.ExpiresAt);
        }
        if (updateSave.Paused && !request.Command.Equals("status", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The game is paused for an update. Cancel the update before changing the game.");
        }
        if (request.Command.Equals("autoplay", StringComparison.OrdinalIgnoreCase))
        {
            return DispatchRenderedAutoPlay(request);
        }
        if (request.Command.Equals("save-for-update", StringComparison.OrdinalIgnoreCase))
        {
            UpdateSaveResult saved = updateSave.Save(request.Path, request.ExpiresAt);
            ff7Scene?.SetFocusPaused(focusPaused || updateSave.Paused);
            SynchronizeUiMoviePause();
            return saved;
        }
        if (SlotsModalBlocksGameplay && request.Command.ToLowerInvariant() is not ("status" or "capture" or "battle-status" or "battle-input" or "battle-native-input"))
        {
            throw new InvalidOperationException("The pending Slots card choice owns gameplay input.");
        }
        if (request.Command.StartsWith("battle-", StringComparison.OrdinalIgnoreCase))
        {
            return DispatchBattleControl(request);
        }
        if (request.Command.Equals("debug-room", StringComparison.OrdinalIgnoreCase) || request.Command.StartsWith("ui-", StringComparison.OrdinalIgnoreCase))
        {
            return DispatchUiControl(request);
        }
        if (request.Command.Equals("new-game", StringComparison.OrdinalIgnoreCase))
        {
            StartNewGameSession();
        }
        else if (request.Command.Equals("save", StringComparison.OrdinalIgnoreCase))
        {
            string path = Path.GetFullPath(request.Path ?? options.SavePath);
            if (playerSaves.ContainsPath(path))
            {
                throw new ArgumentException("Research checkpoints cannot target the player-saves directory.");
            }
            SaveCheckpoint(path);
        }
        else if (request.Command.Equals("capture", StringComparison.OrdinalIgnoreCase))
        {
            pendingCapture = Path.GetFullPath(request.Path ?? Path.Combine(options.ControlDirectory!, "captures", Path.GetFileName(request.Id) + ".png"));
        }
        else if (request.Command.Equals("draft", StringComparison.OrdinalIgnoreCase))
        {
            if (world?.CurrentDialogue is not DialogueState dialogue)
            {
                throw new InvalidOperationException("No dialogue is open.");
            }
            if (request.Name is string name)
            {
                if (!dialogue.IsNamePrompt || !GameNames.IsValidDraft(name))
                {
                    throw new ArgumentException("Name drafts require a name prompt and at most twelve printable characters.");
                }
                enteredName = name;
                if (gameMenus?.IsNamePrompt == true)
                {
                    gameMenus.SetNameDraft(name);
                }
            }
            if (request.Selection is int selection)
            {
                if (dialogue.FirstChoice is not int first || dialogue.LastChoice is not int last || selection < first || selection > last)
                {
                    throw new ArgumentOutOfRangeException(nameof(request), "Selection is outside the current choice lines.");
                }
                selectedChoice = selection;
            }
        }
        else if (request.Command.Equals("debug-scene", StringComparison.OrdinalIgnoreCase))
        {
            if (session.State.Scene == SceneKind.Title)
            {
                throw new InvalidOperationException("A field is required for debug presentation overrides.");
            }
            world ??= CreateWorld();
            world.ApplyDebug(request.Debug ?? throw new ArgumentException("A typed Debug payload is required."));
        }
        else if (request.Command.Equals("action", StringComparison.OrdinalIgnoreCase) || request.Command.Equals("advance", StringComparison.OrdinalIgnoreCase))
        {
            if (startup.Active && request.Action is { Kind: PlayerActionKind.Confirm or PlayerActionKind.Cancel } startupAction)
            {
                startup.HandleInput(startupAction.Kind == PlayerActionKind.Confirm, startupAction.Kind == PlayerActionKind.Cancel);
                ReleaseStartupStage();
                return ControlStatus(request.Compact);
            }
            if (world?.Tutorial is INativeTutorialPresentation player)
            {
                PlayerAction tutorialAction = request.Command.Equals("advance", StringComparison.OrdinalIgnoreCase) ? new PlayerAction(PlayerActionKind.Wait, Frames: request.Frames) : request.Action ?? throw new ArgumentException("An action payload is required.");
                if (tutorialAction.Kind is not (PlayerActionKind.Wait or PlayerActionKind.Confirm or PlayerActionKind.Cancel))
                {
                    throw new InvalidOperationException("The native tutorial owns input until its original close boundary.");
                }
                PresentTutorial(player);
                ApplyTutorialInput(tutorialAction);
                return ControlStatus(request.Compact);
            }
            if (gameMenus?.IsOpen == true || modelBrowser is not null || sceneInspector is not null)
            {
                throw new InvalidOperationException("Close the UI before advancing the game-owned simulation.");
            }
            if (session.State.Scene == SceneKind.Title)
            {
                throw new InvalidOperationException("Start a new game before applying player actions.");
            }
            if (fieldFaulted)
            {
                throw new InvalidOperationException("The VM stopped at a script fault. Resume a safe checkpoint or start a new game.");
            }
            world ??= CreateWorld();
            world.EnsureField();
            PlayerAction action = request.Command.Equals("advance", StringComparison.OrdinalIgnoreCase) ? new PlayerAction(PlayerActionKind.Wait, Frames: request.Frames) : request.Action ?? throw new ArgumentException("An action payload is required.");
            PlayerActionResult result;
            try
            {
                result = world.Apply(action);
                metrics.Simulate(result.FramesAdvanced);
            }
            catch (EventScriptException exception)
            {
                fieldFaulted = true;
                error = exception.Message;
                CaptureErrorIncident(exception, "field control");
                throw;
            }
            if (result.Accepted && action.Kind is PlayerActionKind.Confirm or PlayerActionKind.Choose or PlayerActionKind.EnterName or PlayerActionKind.Cancel)
            {
                session.SetDialogueDraft(null);
            }
            return new { ActionResult = result, Status = ControlStatus(request.Compact) };
        }
        else if (!request.Command.Equals("status", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Commands: status, new-game, action, advance, draft, save, save-for-update, cancel-update, quit, capture, debug-scene.");
        }
        return ControlStatus(request.Compact);
    }

    private object ControlStatus(bool compact = false)
    {
        bool fieldDialogue = DialogueField is not null;
        string StatusText(string text)
        {
            IReadOnlyDictionary<int, string>? names = fieldDialogue ? world!.FieldDialogueNames(text) : events?.Scene.Names;
            return DialogueTextFormatter.Format(text, names, events?.MessageVariables, keyboard.NativeButtonBindingHint, world?.TextTerms);
        }
        DialogueState StatusDialogue(DialogueState dialogue)
        {
            string text = fieldDialogue ? LocalizedDialogue(dialogue).Text : dialogue.Text;
            return dialogue with { Text = StatusText(text) };
        }
        DialogueState? currentDialogue = world?.CurrentDialogue;
        DialogueState? displayedDialogue = currentDialogue is null ? null : StatusDialogue(currentDialogue);
        return new
        {
            session.State.Scene,
            Startup = new { Stage = startup.Stage.ToString(), Seconds = startup.Elapsed.TotalSeconds, HasMovieFrame = startupMovie?.HasFrame == true, Configured = startup.IsConfigured, Policy = startup.Policy },
            session.State.FieldId,
            FieldName = field?.Id == session.State.FieldId ? field.Name : session.State.FieldName,
            WindowTitle = Window.Title,
            session.State.MovieIndex,
            session.State.MovieSeconds,
            session.State.MoviePlayback,
            MoviePresentation = new
            {
                HasFrame = movie?.HasFrame == true,
                DecodedFrame = compact ? null : movie?.InspectDecodedFrame(),
                ContentBounds = world?.MovieContentBounds,
                CanPresentCurrentField = world?.CanPresentCurrentField,
                FieldCallbackClock = events?.Scene.FieldCallbackClock,
                MovieMaskPlayback = events?.Scene.NativeMovieMask?.Playback,
                FieldGpuPresented = PresentedFieldTexture is RenderTarget2D,
                FieldGpuPresentationVersion = fieldGpu?.PresentationVersion,
                FieldGpuFrameTextureUploads = fieldGpu?.FrameTextureUploads,
                FieldGpuFrameTextureUploadBytes = fieldGpu?.FrameTextureUploadBytes,
                PreparedGatewayFieldId = world?.PreparedGatewayField?.Id,
                FieldBackgroundPreloadUploadBytes = fieldBackgroundPreloadUploadBytes
            },
            ExamTimer = session.State.ExamTimer is NativeExamTimerState timer ? new { timer.DisplayEnabled, timer.DisplayX, timer.DisplayY, Text = timer.FieldDisplayText(), RemainingMinimum = timer.Alternatives.Min(alternative => alternative.Remaining), RemainingMaximum = timer.Alternatives.Max(alternative => alternative.Remaining) } : null,
            session.State.FieldArrival,
            session.State.WorldArrival,
            World = session.State.World,
            FieldFaulted = fieldFaulted,
            FieldRenderFaulted = fieldRenderFaulted,
            UpdatePaused = updateSave.Paused,
            LastFault = events?.LastFault,
            Performance = metrics.Latest,
            EventSpeedMultiplier = gameplayClock.SpeedMultiplier,
            DebugPresentation = session.State.DebugView,
            GameUi = GameUiStatus(),
            Battle = BattleStatus(),
            DebugActionLog = world?.DebugActions,
            Trigger = world?.NextTrigger is PlayerTrigger trigger ? trigger with { Text = trigger.Text is string triggerText ? trigger.Kind == PlayerTriggerKind.Dialogue && triggerText == currentDialogue?.Text ? displayedDialogue?.Text : StatusText(triggerText) : null } : null,
            Dialogue = displayedDialogue,
            Dialogues = session.State.Scene == SceneKind.WorldMap ? currentDialogue is not null ? new[] { currentDialogue } : [] : events?.Dialogues.OrderBy(dialogue => dialogue.Channel).Select(StatusDialogue).ToArray(),
            RawDialogueText = world?.CurrentDialogue?.Text,
            IsUserControlEnabled = session.State.Scene == SceneKind.WorldMap || events?.IsUserControlEnabled == true,
            CameraIndex = events?.Scene.CameraIndex,
            SceneRenderer = options.SoftwareRenderer ? "software-diagnostic" : "gpu",
            WorldRenderTarget = world is null ? null : new { Width = world.RenderWidth, Height = world.RenderHeight, Limit = options.WorldRenderLimit },
            LockedTriangles = events?.Scene.LockedTriangles,
            Actors = events?.Actors,
            Names = events?.Scene.Names,
            Party = events?.Scene.Party,
            Music = new { Loaded = events?.Scene.LoadedMusic, Playing = events?.Scene.MusicPlaying, Volume = events?.Scene.MusicVolume },
            FieldAudio = new { Effects = options.AudioEnabled ? "SDL3 PCM" : "Muted", Music = options.AudioEnabled ? "SGT/DLS + PCM" : "Muted", Error = fieldAudio?.Error, Resources = events?.Scene.LoadedSoundEffects, Requests = events?.Scene.SoundRequests, GlobalRequests = events?.Scene.GlobalSoundRequests, GlobalVoiceAttempts = events?.Scene.GlobalSoundLatestAttempts },
            Coverage = compact ? null : events?.Coverage,
            Decisions = compact ? null : events?.Decisions,
            DialogueOutcomes = compact ? null : events?.DialogueOutcomes,
            ActionLog = compact ? null : events?.ActionLog,
            PartyMenu = events?.PartyMenu,
            PartyMenuCandidates = events?.PartyMenuCandidates,
            TraceCounts = new { Coverage = events?.Coverage.Count ?? 0, Decisions = events?.Decisions.Count ?? 0, DialogueOutcomes = events?.DialogueOutcomes.Count ?? 0, Actions = events?.ActionLog.Count ?? 0 },
            Draft = new { SelectedChoice = selectedChoice, EnteredName = enteredName },
            CapturePath = pendingCapture,
            Error = error
        };
    }

    private void UploadField(TimeSpan elapsed, float worldInterpolation = 1)
    {
        if (events?.PartyMenu is not null)
        {
            return;
        }
        if (session.State.Scene != SceneKind.WorldMap && FieldPresentationReadiness.HasPendingInitialization(world!.Events.Scene.NativeFieldInitialization))
        {
            return;
        }
        if (world!.WorldScene?.IsPresentationDeferred == true)
        {
            return;
        }
        Rectangle viewport = GraphicsDevice.Viewport.Bounds;
        PixelBounds target = session.State.Scene == SceneKind.Field ? ViewportLayout.FieldRenderTarget(viewport.Width, viewport.Height, options.WorldRenderLimit) : ViewportLayout.WorldRenderTarget(viewport.Width, viewport.Height, options.WorldRenderLimit, session.State.Scene == SceneKind.WorldMap);
        world!.SetRenderSize(target.Width, target.Height);
        world.ActiveLighting = ResolveFieldLighting();
        world.ActiveSceneMods3D = resourceHost!.Mods.FieldScenes3D;
        ApplyScene3DPreview();
        if (fieldGpu is null && (fieldTexture.Width != target.Width || fieldTexture.Height != target.Height))
        {
            Texture2D next = new(GraphicsDevice, target.Width, target.Height);
            fieldTexture.Dispose();
            fieldTexture = next;
            presentedFieldContentBounds = null;
        }
        long started = Stopwatch.GetTimestamp();
        bool smoothField = session.State.Scene == SceneKind.Field && CommittedPresentationTime.ShouldInterpolate(uiPreferences.FieldFps, EventEngine.SimulationFps) && !options.ControlStep;
        float fieldInterpolation = smoothField ? CommittedPresentationTime.Fraction(fieldSeconds, EventEngine.SimulationFps) : 1;
        if (fieldGpu is not null)
        {
            fieldGpu.PreviewGrayFieldMaterial = lightingEditor?.PreviewGrayMaterial == true;
            fieldGpu.PreviewWrappedFieldDiffuse = lightingEditor?.PreviewWrapLighting == true;
        }
        FieldCamera? sceneInspectionCamera = Scene3DInspectionCamera();
        FieldCamera? inspectionCamera = lightingEditor is { InspectionView: true } && world.Field is { } inspectionField ? lightingEditor.InspectionCamera(inspectionField.GetCamera(world.Events.Scene.CameraIndex)) : sceneInspectionCamera;
        byte[] pixels = world.Render(lightingEditor is not null ? lightingFrozenTime : scene3DDraft is not null ? scene3DFrozenTime : elapsed, uiPreferences.RareCardMarkers, fieldGpu, worldInterpolation, fieldInterpolation, smoothField, uiPreferences.NativeFieldShadows, inspectionCamera, lightingEditor?.PreviewInspectionBackdrop == true || sceneInspectionCamera is not null, events?.PendingTripleTriad is null ? null : uiTheme);
        if (world.ActiveTripleTriad is not null)
        {
            return;
        }
        double renderMilliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        started = Stopwatch.GetTimestamp();
        if (fieldGpu is null)
        {
            fieldTexture.SetData(pixels);
        }
        presentedFieldTexture = fieldGpu?.Target ?? fieldTexture;
        texturePresentedScene = session.State.Scene;
        presentedFieldContentBounds = texturePresentedScene == SceneKind.Field ? world.FieldContentBounds : null;
        texturePresentedField = world.Field?.Id ?? -1;
        texturePresentedWorldOwner = world;
        texturePresentedWorld = world.WorldScene;
        texturePresentedBattle = null;
        playerLoadSurfacePending = false;
        metrics.Render(renderMilliseconds, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }

    private void DrawGameFrame(GameTime gameTime)
    {
        if (DrawCrossover(gameTime))
        {
            InvalidateTexturePresentation();
            return;
        }
        if (startup.Active || session.State.Scene is SceneKind.Title or SceneKind.Movie || modelBrowser is not null || textureBrowser is not null || sceneInspector is not null || lightingEditor is not null || gameMenus is { IsOpen: true, IsDemo: true })
        {
            InvalidateTexturePresentation();
        }
        authoringHits.Clear();
        authoringDrawGroup = 0;
        uiCanvas?.BeginFrame(gameTime.TotalGameTime);
        if (modelBrowser is not null || textureBrowser is not null && !textureModsOpen)
        {
            RenderModelBrowserPreview(gameTime.TotalGameTime);
            BeginMeasuredFrame();
            GraphicsDevice.Clear(new Color(12, 14, 20));
            text.BeginFrame();
            batch.Begin(samplerState: SamplerState.LinearClamp);
            DrawModelBrowserUi(GraphicsDevice.Viewport.Bounds);
            DrawTextureBrowserUi(GraphicsDevice.Viewport.Bounds);
            if (authoringExitRequested)
            {
                DrawLocalizationAuthoring(GraphicsDevice.Viewport.Bounds);
            }
            DrawFps(GraphicsDevice.Viewport.Bounds);
            DrawGameConfirmation(GraphicsDevice.Viewport.Bounds);
            DrawWindowCloseConfirmation(GraphicsDevice.Viewport.Bounds);
            batch.End();
            CapturePresentedFrame(gameTime);
            base.Draw(gameTime);
            metrics.Draw();
            return;
        }
        if (battleEntryTransition is not null)
        {
            DrawBattleEntry(gameTime);
            return;
        }
        if (autoPlayBattleEntryPreparation is not null || autoPlay?.FieldRestorePending == true)
        {
            DrawHeldSurface(gameTime, autoPlayBattleEntrySurface ?? PresentedFieldTexture);
            return;
        }
        if (PresentedFieldTexture is not null && ReferenceEquals(texturePresentedWorldOwner, world) && !playerLoadTransition.Active && !playerLoadSurfacePending && !fieldFaulted && !fieldRenderFaulted && ActiveBattle is null && world?.ActiveTripleTriad is null && !startup.Active)
        {
            worldMapFade.Observe(texturePresentedScene, session.State.Scene);
            if (worldMapFade.HoldOutgoingFrame)
            {
                DrawHeldSurface(gameTime, PresentedFieldTexture, worldMapFade.BlackOpacity);
                return;
            }
        }
        else
        {
            worldMapFade.Reset();
        }
        UpdateLocationWindowTitle();
        AdvanceFieldBackgroundPreload();
        // Catch-up updates advance the VM only. Rasterize once for the frame actually presented.
        // A device reset can discard the held frame while menus or an update save freeze gameplay.
        bool restoreFieldSurface = presentedFieldTexture is { IsDisposed: true };
        bool renderFieldSurface = restoreFieldSurface || !updateSave.Paused && (gameMenus?.IsOpen != true || scene3DDraft is not null);
        if (renderFieldSurface && ActiveBattle is null && world?.ActiveTripleTriad is null && !fieldFaulted && !fieldRenderFaulted && world is not null && (session.State.Scene == SceneKind.WorldMap || world.CanPresentCurrentField))
        {
            try
            {
                switch (FieldPresentationReadiness.SelectRenderer(session.State.Scene, world.CanPresentCurrentField, movie?.HasFrame == true))
                {
                    case FieldPresentationRenderer.Movie:
                        // A resumed movie can present before the ordinary field target has been sized.
                        Viewport viewport = GraphicsDevice.Viewport;
                        byte[] moviePixels = world.RenderMovieFrame(movie!.DecodedPixels, movie.Width, movie.Height, fieldGpu, uiPreferences.NativeFieldShadows, (viewport.Width, viewport.Height), movie.FrameRevision);
                        if (fieldGpu is null)
                        {
                            if (fieldTexture.Width != viewport.Width || fieldTexture.Height != viewport.Height)
                            {
                                fieldTexture.Dispose();
                                fieldTexture = new Texture2D(GraphicsDevice, viewport.Width, viewport.Height);
                            }
                            fieldTexture.SetData(moviePixels);
                        }
                        presentedFieldTexture = fieldGpu?.Target ?? fieldTexture;
                        break;
                    case FieldPresentationRenderer.Field:
                        using (diagnosticHostPhaseTiming.Measure(DiagnosticHostPhase.SceneRender))
                        {
                            UploadField(gameplayClock.Total, options.ControlStep ? 1 : worldSimulationClock.Fraction(WorldMapScene.SimulationFps));
                        }
                        break;
                }
                if (worldPresentationDeferred)
                {
                    worldPresentationDeferred = false;
                    error = null;
                }
            }
            catch (NativeWorldPresentationDeferredException exception)
            {
                fieldGpu?.Abort();
                if (!worldPresentationDeferred || error != exception.Message)
                {
                    Console.Error.WriteLine(exception);
                }
                error = exception.Message;
                worldPresentationDeferred = true;
            }
            catch (Exception exception)
            {
                error = exception.Message;
                fieldFaulted = true;
                fieldRenderFaulted = true;
                if (!CanOpenEditorLayout)
                {
                    CaptureErrorIncident(exception, "field/world renderer");
                }
                fieldGpu?.Abort();
                ReportAutoPlayHostFailure(exception);
                Console.Error.WriteLine(exception);
            }
        }
        bool presentBattle = ActiveBattle is not null && !startup.Active && !autoPlayFailureHeld && !fieldFaulted && world?.ActiveTripleTriad is null;
        if (presentBattle)
        {
            PrepareBattleTexture(GraphicsDevice.Viewport.Bounds);
        }
        var fieldSideBars = PrepareFieldSideBars(presentBattle);
        BeginMeasuredFrame();
        GraphicsDevice.Clear(Color.Black);
        Rectangle bounds = GraphicsDevice.Viewport.Bounds;
        if (!startup.Active && session.State.Scene == SceneKind.Title)
        {
            string wordmark = LocalizeAuthored("title.wordmark", "FINAL FANTASY VIII");
            titleScene ??= GraphicsHostReadiness.Initialize(() => new TitleSceneRenderer(GraphicsDevice));
            titleArtwork ??= new TitleArtworkRenderer(GraphicsDevice, wordmark: wordmark);
            titleArtwork.SetWordmark(wordmark);
            titleScene.Draw(bounds, gameTime.TotalGameTime.TotalSeconds);
            titleArtwork.Draw(bounds, gameTime.TotalGameTime.TotalSeconds, GraphicsDeviceSettings.SceneMsaaSamples(GraphicsDevice));
        }
        RenderModelBrowserPreview(gameTime.TotalGameTime);
        float uiScale = ViewportLayout.UiScale(bounds.Width, bounds.Height);
        text.BeginFrame();
        batch.Begin(samplerState: SamplerState.LinearClamp);
        if (startup.Active)
        {
            DrawStartup(bounds);
        }
        else if (!autoPlayFailureHeld && world?.ActiveTripleTriad is { } cards)
        {
            Memoria.FF8.Ui.UiView view = cards.BuildView();
            view.Resize(bounds.Width, bounds.Height);
            view.Draw(uiCanvas!, uiTheme);
        }
        else if (presentBattle)
        {
            DrawBattle(bounds);
        }
        else if (session.State.Scene == SceneKind.Title)
        {
            DrawTitle(bounds);
        }
        else if (session.State.Scene == SceneKind.Movie && movie?.HasFrame == true)
        {
            if (!fieldRenderFaulted)
            {
                if (world?.Field is null)
                {
                    movie.Draw(batch, bounds);
                }
                else if (PresentedFieldTexture is { } movieSurface)
                {
                    PixelBounds fit = ViewportLayout.Fit(movieSurface.Width, movieSurface.Height, bounds.Width, bounds.Height);
                    Rectangle target = new(bounds.X + fit.X, bounds.Y + fit.Y, fit.Width, fit.Height);
                    batch.Draw(movieSurface, target, Color.White);
                    if (world.MovieContentBounds is { } content)
                    {
                        movie.DrawSubtitles(batch, target, content, movieSurface);
                    }
                }
            }
        }
        else if ((session.State.Scene == SceneKind.WorldMap || session.State.Scene == SceneKind.Field && world?.Field is not null) && ReadDrawableFieldTexture() is { } sceneSurface)
        {
            if (lightingEditor is not null)
            {
                DrawLightingField(bounds, sceneSurface);
            }
            else
            {
                Rectangle fieldBounds = bounds;
                if (sceneInspector is not null)
                {
                    UiPreferences preferences = ReadCurrentUiPreferences();
                    sceneInspector.TextScale = preferences.TextScale / 100f * preferences.UiFontSize / 24f;
                    fieldBounds = SceneInspectorPreviewBounds(sceneInspector, bounds);
                }
                PixelBounds fit = ViewportLayout.Fit(sceneSurface.Width, sceneSurface.Height, fieldBounds.Width, fieldBounds.Height);
                batch.Draw(sceneSurface, new Rectangle(fieldBounds.X + fit.X, fieldBounds.Y + fit.Y, fit.Width, fit.Height), Color.White);
                if (fieldSideBars is { } sideBars)
                {
                    fieldSideBarBlur!.Draw(batch, sideBars.Left, sideBars.Right);
                }
            }
        }
        if (lightingEditor is not null)
        {
            DrawLightingAuthoring(bounds);
            batch.End();
            CapturePresentedFrame(gameTime);
            base.Draw(gameTime);
            metrics.Draw();
            return;
        }
        if (sceneInspector is null && ActiveBattle is null && session.State.Scene is SceneKind.Field or SceneKind.Movie && session.State.FieldBars is { } bars)
        {
            DrawFieldBars(bounds, bars);
        }
        DrawPointStockAward? drawPointResult = null;
        if (sceneInspector is null && events is not null && session.State.DebugView?.DialogueVisible != false && DialoguePresentation.CanDraw(session.State.Scene, field?.Id == session.State.FieldId, presentBattle))
        {
            PixelBounds viewport = ViewportLayout.Fit(320, 240, bounds.Width, bounds.Height);
            foreach (DialogueState dialogue in DialoguePresentation.DrawOrder(VisibleDialogues))
            {
                DrawPointStockAward? award = ReadPresentedDrawPointAward(dialogue);
                if (award is not null)
                {
                    drawPointResult = award;
                }
                else
                {
                    DrawDialogueUi(bounds, viewport, dialogue, gameTime.TotalGameTime.TotalSeconds);
                }
            }
        }
        if (sceneInspector is null && ActiveBattle is null && session.State.Scene == SceneKind.Field && session.State.ExamTimer is { DisplayEnabled: true } timer)
        {
            DrawTimerUi(bounds, timer);
        }
        if (sceneInspector is null && ActiveBattle is null && session.State.Scene != SceneKind.Title && session.State.SalaryPresentation is { Scale9A: > 0 } salary)
        {
            DrawSalaryUi(bounds, salary);
        }
        if (!fieldFaulted && !fieldRenderFaulted && worldMapFade.BlackOpacity > 0)
        {
            batch.Draw(pixel, bounds, Color.Black * worldMapFade.BlackOpacity);
        }
        if (!BattleModalBlocksGameplay && sceneInspector is null && events?.PartyMenu is not null && gameMenus?.IsItemImageOpen != true)
        {
            DrawPartyMenu(bounds);
        }
        if (!InteractiveFieldMovies.RequiresPlayerInput(session.State))
        {
            MovieSkipHint.Draw(uiCanvas!, new Memoria.FF8.Ui.UiRect(bounds.X, bounds.Y, bounds.Width, bounds.Height), session.State.Scene, movieSkipGesture, keyboard.BindingPrompt(ControlAction.Cancel), uiPreferences.UiFontFamily, LocalizeUiText);
        }
        if (error is not null)
        {
            DrawNoticeUi(bounds, error, true);
        }
        if (!scene3DPreviewFullScreen)
        {
            DrawGameUi(bounds);
            DrawScene3DPreview(bounds);
        }
        if (drawPointResult is null && drawPointNoticeSeconds > 0 && noticeWindow.RemainingSeconds <= 0 && sceneInspector is null && ActiveBattle is null && session.State.Scene == SceneKind.Field && session.State.DebugView?.DialogueVisible != false && events?.CurrentDialogue is null && events?.Scene == drawPointNoticeScene)
        {
            drawPointResult = drawPointAward;
        }
        bool showDrawPointNotice = drawPointResult is not null && !saveMenu.IsOpen && gameMenus?.IsOpen != true;
        if (saveMenu.IsOpen)
        {
            DrawPlayerSaveMenu(bounds, uiScale);
        }
        else if (showDrawPointNotice && drawPointResult is { } result && world is not null)
        {
            EnsureLiveMenuCatalog();
            string recipient = LiveMenuData.CharacterName(session.State, result.CharacterId, events?.Scene.Names, liveMenuCatalog);
            string spell = liveMenuCatalog?.MagicName(result.MagicId) ?? world.ValidationAssets.ReadNativeDrawPointCatalog().MagicNames[result.MagicId];
            DrawNoticeUi(bounds, FormatAuthored("draw-point.stock-award.recipient", "{0} stocked {1} ({2}/100) {3}.", recipient, result.Acquired, result.Stock, spell), false);
        }
        else if (noticeWindow.Text is { } notice)
        {
            DrawNoticeUi(bounds, notice, false);
        }
        if (!showDrawPointNotice)
        {
            DrawAutoPlayStatus(bounds);
        }
        if (userPaused && sceneInspector is null)
        {
            DrawNoticeUi(bounds, LocalizeAuthored("game.paused", "Paused"), true);
        }
        DrawBattleDebugUi(bounds);
        DrawSceneInspectorUi(bounds);
        DrawLocalizationAuthoring(bounds);
        DrawModelBrowserUi(bounds);
        DrawLightingAuthoring(bounds);
        DrawFps(bounds);
        DrawGameConfirmation(bounds);
        DrawWindowCloseConfirmation(bounds);
        DrawPlayerLoadFade(bounds);
        batch.End();
        CapturePresentedFrame(gameTime);
        base.Draw(gameTime);
        metrics.Draw();
    }

    private (Rectangle Left, Rectangle Right)? PrepareFieldSideBars(bool presentBattle)
    {
        if (!uiPreferences.BlurFieldSideBars || startup.Active || presentBattle || world?.Field is null || world.ActiveTripleTriad is not null ||
            fieldEditor?.IsAuthoringPreview == true || lightingEditor is not null || sceneInspector is not null || scene3DDraft is not null ||
            session.State.Scene != SceneKind.Field || texturePresentedScene != SceneKind.Field || !ReferenceEquals(texturePresentedWorldOwner, world) || ReadDrawableFieldTexture() is not { } surface ||
            presentedFieldContentBounds is not { Width: > 0, Height: > 0 } content)
        {
            return null;
        }
        Viewport viewport = GraphicsDevice.Viewport;
        PixelBounds fit = ViewportLayout.Fit(surface.Width, surface.Height, viewport.Width, viewport.Height);
        Rectangle target = new(viewport.X + fit.X, viewport.Y + fit.Y, fit.Width, fit.Height);
        var (left, right) = FieldSideBarBlur.GetDestinations(content, surface.Width, surface.Height, target, linearSampling: true);
        if (left.Height == 0 || (left.Width == 0 && right.Width == 0))
        {
            return null;
        }
        fieldSideBarBlur ??= new FieldSideBarBlur(GraphicsDevice);
        fieldSideBarBlur.Prepare(batch, surface, content, left.Width > 0, right.Width > 0);
        return (left, right);
    }

    private Texture2D? ReadDrawableFieldTexture()
    {
        // A newly loaded session or a terminal defeat can still have the outgoing texture.
        if (playerLoadSurfacePending || texturePresentedScene is not (SceneKind.Field or SceneKind.WorldMap))
        {
            return null;
        }
        if (session.State.FieldLoadContext?.Origin == NativeFieldLoadOrigin.BattleDefeat &&
            (texturePresentedScene != SceneKind.Field || texturePresentedField != session.State.FieldId || !ReferenceEquals(texturePresentedWorldOwner, world)))
        {
            return null;
        }
        return PresentedFieldTexture;
    }

    private void CapturePresentedFrame(GameTime gameTime)
    {
        string? capturePath = pendingCapture ?? (!frameCaptured && gameTime.TotalGameTime.TotalSeconds >= options.CaptureAfterSeconds ? options.CaptureFramePath : null);
        if (capturePath is not null)
        {
            WriteBackBufferPng(capturePath);
            frameCaptured = true;
            pendingCapture = null;
            Console.WriteLine($"captured={capturePath} frame={updateFrames}");
        }
    }

    private void DrawTitle(Rectangle bounds)
    {
        DrawTitleUi(bounds);
    }

    private void DrawPlayerSaveMenu(Rectangle bounds, float scale)
    {
        DrawPlayerSavesUi(bounds);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ResetWorldCameraInput();
            CloseRecordedBattle();
            controllerFeedback?.Stop();
            editorSurface?.Dispose();
            AbandonRenderedAutoPlayPreparation();
            WriteTerminalRenderedAutoPlayProfile(disposing: true);
            autoPlay?.Stop();
            CancelAutoPlayFieldFrame();
            autoPlay?.Dispose();
            fieldLocationAutosave.Dispose();
            performanceTrace.Stop();
            tracePrompt.Dispose();
            traceReport?.Dispose();
            ff7Scene?.Dispose();
            crossoverCardArtwork?.Dispose();
            crossoverSetup?.Dispose();
            crossWorldAppearance?.Dispose();
            confirmationOverlay.Dispose();
            chocoboJourneyAudio?.Dispose();
            chocoboJourneyTexture?.Dispose();
            chocoboJourneyMapTexture?.Dispose();
            windowCloseConfirmation.Dispose();
            if (ModelBrowserDialogs.Confirmation?.Target == this)
            {
                ModelBrowserDialogs.Confirmation = null;
            }
            desktopDialogs.Dispose();
            dialogContext.Dispose();
            if (ReferenceEquals(SynchronizationContext.Current, dialogContext))
            {
                SynchronizationContext.SetSynchronizationContext(previousDialogContext);
            }
            focusDisposed = true;
            DisposeBattleEntry();
            DisposeStartup();
            DisposeModelBrowser();
            DisposeTextureTools();
            titleArtwork?.Dispose();
            gameMenus?.DisconnectMods();
            gameMenus?.DisposeLightingAuthoring();
            titleScene?.Dispose();
            controller?.Dispose();
            fieldAudio?.Dispose();
            movie?.Dispose();
            world?.Dispose();
            movieClock.Dispose();
            DisposeAchievements();
            worldTransfer?.Dispose();
            DisposeDiagnosticBattleImage();
            diagnosticTelemetry?.Dispose();
            authoringTextInput?.Dispose();
            ReleasePreparedErrorReport();
            gameMenus?.Close();
            authoringClipboard.Dispose();
            localizationWorkbench.Dispose();
            authoringSelection?.Inputs?.Dispose();
            authoringCancellation.Cancel();
            authoringCancellation.Dispose();
            Memoria.FF8.Resources.Localization.LocalizationTextTrace.Enabled = false;
            if (authoringTermsLoading is { } pendingTerms)
            {
                try
                {
                    pendingTerms.GetAwaiter().GetResult();
                }
                catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException)
                {
                    authoringNotice = exception.Message;
                }
            }
            nativeTextFont?.Dispose();
            DisposeLanguageChange();
            DiscardResourceRebindCandidate();
            resourceHost?.Dispose();
            ff7Mount.Dispose();
            DisposeBattlePresentation();
            DisposeFrameRate();
            fieldSideBarBlur?.Dispose();
            fieldTexture?.Dispose();
            fieldGpu?.Dispose();
            battleGpu?.Dispose();
            uiCanvas?.Dispose();
            pixel?.Dispose();
            text?.Dispose();
            batch?.Dispose();
        }
        base.Dispose(disposing);
    }
}
