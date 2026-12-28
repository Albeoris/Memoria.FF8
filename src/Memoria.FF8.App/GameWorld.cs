using System.Numerics;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;
using Memoria.FF8.Resources;
using Memoria.FF8.Mods;
using Memoria.FF8.Ui;

namespace Memoria.FF8;

/// <summary>The live host and diagnostic commands share one persistent VM across field loads.</summary>
internal sealed partial class GameWorld : IDisposable
{
    private readonly GameSession session;
    private readonly MovieClock movieClock;
    private readonly bool ownsMovieClock;
    private readonly GameAssets assets;
    public ITextTermSource TextTerms => assets.ReadNativeTextTerms();
    internal IReadOnlyDictionary<int, string> FieldDialogueNames(string encoded)
    {
        IReadOnlyDictionary<int, string> names = crossoverAppearance is CrossoverAppearance guests ? guests.DialogueNames(encoded, Events.Scene.Names, visitingWorlds?.Read()?.Ff8CharacterNameOverrides, ReadNameDefault) : Events.Scene.Names;
        return DialogueTextFormatter.LocalizedCharacterNames(encoded, names, assets.Resources);
    }
    private readonly bool ownsAssets;
    private readonly ResourceService? resources;
    private readonly IModelOverrideSource? modelOverrides;
    private readonly Func<BattleDefinition, EncounterBindingContext, BattleDefinition>? applyEncounterMods;
    private readonly bool validateWorldPresentation;
    private readonly IDisposable snapshotPreparation;
    private bool diagnosticAllocationFaulted;
    private FieldRenderer? renderer;
    private readonly FieldRenderer.BackgroundAtlasCache backgroundAtlases = new();
    private WorldMapScene? worldScene;
    private SpuWaveAudioOutput? spuAudio;
    private int renderWidth = FieldRenderer.Width;
    private int renderHeight = FieldRenderer.Height;

    internal static GameSession CreateColdProcess(string gameDirectory)
    {
        return CreateColdProcess(gameDirectory, NativeExecutionStackSelection.ConfiguredPath);
    }

    internal static GameSession CreateColdProcess(LaunchOptions options)
    {
        using IResourceSource source = GameDataSourceFactory.Open(options.GameDirectory, options.ModelSourceDirectory, options.ResourceLanguage);
        using GameAssets assets = new(options.GameDirectory, resources: new ResourceService(source, options.ResourceLanguage));
        return CreateColdProcess(assets);
    }

    internal static GameSession CreateColdProcess(string gameDirectory, string? selectedExecutionStackPath)
    {
        using GameAssets assets = new(gameDirectory);
        return CreateColdProcess(assets, selectedExecutionStackPath);
    }

    internal static GameSession CreateColdProcess(GameAssets assets)
    {
        return CreateColdProcess(assets, NativeExecutionStackSelection.ConfiguredPath);
    }

    private static GameSession CreateColdProcess(GameAssets assets, string? selectedExecutionStackPath)
    {
        if (assets.Resources.Source.Edition == GameDataEdition.Remastered)
        {
            _ = GameDataResources.RequireNativeRuntimeProfile(assets.Resources);
        }
        NativeBattleRetainedMemory memory = assets.ReadColdProcessNativeBattleMemory();
        return GameSession.CreateColdProcess(NativeExecutionStackSelection.Apply(memory, NativeExecutionStackSelection.Read(selectedExecutionStackPath)));
    }

    public GameWorld(GameSession session, string gameDirectory, MovieClock? movieClock = null, ResourceService? resources = null, bool audioEnabled = false, bool validateWorldPresentation = true, Func<string, string>? resolveGameFile = null, GameAssets? sharedAssets = null, Func<FieldSceneMods>? readSceneMods = null, IModelOverrideSource? modelOverrides = null, Func<GameplayTuningPolicy>? readGameplayPolicy = null, Func<BattleDefinition, EncounterBindingContext, BattleDefinition>? applyEncounterMods = null, GameplaySaveSceneFacts? gameplaySaveFacts = null, bool legacyGameplayProjection = false, int? expandedBattleAllyCount = null, PcmAudioOutput? audioOutput = null)
    {
        this.session = session;
        string? expandedRoster = Environment.GetEnvironmentVariable("MEMORIA_FF8_BATTLE_ROSTER");
        defaultExpandedRandomAllyCount = expandedBattleAllyCount ?? (expandedRoster switch
        {
            "4x6" => 4,
            "8x8" => 8,
            "11x8" or "11x11" => 11,
            _ => 0
        });
        if (!GameplayPreferences.IsBattleAllyCountSupported(defaultExpandedRandomAllyCount))
        {
            throw new ArgumentOutOfRangeException(nameof(expandedBattleAllyCount));
        }
        defaultAdditionalEnemyCount = expandedRoster == "11x11" ? 10 : 0;
        this.legacyGameplayProjection = legacyGameplayProjection;
        this.readGameplayPolicy = readGameplayPolicy;
        this.readSceneMods = readSceneMods;
        this.resources = resources;
        this.modelOverrides = modelOverrides;
        this.applyEncounterMods = applyEncounterMods;
        this.validateWorldPresentation = validateWorldPresentation;
        BattleDifficulty difficulty = session.State.GameplayPreferences.Difficulty;
        if (session.State.Scene != SceneKind.Title && modelOverrides is GameResourceHost host && !host.HasGameplayDifficulty(difficulty))
        {
            if (session.State.Scene == SceneKind.Movie || session.HasActiveBattle || session.State.PendingBattleEncounter is not null || !host.TryPrepareGameplayDifficulty(difficulty))
            {
                throw host.DifficultyPreparationException(difficulty);
            }
        }
        ownsAssets = sharedAssets is null;
        assets = sharedAssets ?? new GameAssets(gameDirectory, resources: resources, modelOverrides: modelOverrides);
        session.RestoreLegacyInputConfiguration(assets.ReadNewGameInputConfiguration);
        if (session.HasDormantScriptedWorldEndpoint)
        {
            try
            {
                session.RestoreDormantScriptedWorldEndpoint(packet => WorldAssets.ReadDormantScriptedPath(assets.Resources, packet));
            }
            catch
            {
                if (ownsAssets)
                {
                    assets.Dispose();
                }
                throw;
            }
        }
        session.RestoreLegacyLimitProgress(assets.ReadNewGameLimitProgress);
        if (NativeCharacterInitialization.NeedsLegacyGuardianForceDefinitions(session.State))
        {
            GameState restored = NativeCharacterInitialization.RestoreLegacyGuardianForceDefinitions(session.State, assets.ReadNewGameCharacterVitals());
            if (restored.CharacterVitals is { } vitals)
            {
                session.SetCharacterVitals(vitals);
            }
            session.SetEventState(restored.EventState);
            session.SetDepartingFieldState(restored.DepartingFieldState);
        }
        if (session.State.CharacterVitals is { } savedVitals && savedVitals.Definitions.CharacterStatusPassiveFlags.IsDefault)
        {
            GameState restored = NativeCharacterInitialization.RestoreMissingStatusPassiveFlags(session.State, assets.ReadNewGameCharacterVitals());
            session.SetCharacterVitals(restored.CharacterVitals!);
            session.SetEventState(restored.EventState);
            session.SetDepartingFieldState(restored.DepartingFieldState);
        }
        bool initializedNativeParty = false;
        if (session.State.KnownMagic is null && session.State.Scene == SceneKind.Field && session.State.FieldId == 74 && session.State.EventState is null && session.State.SavedWorld?.Origin.Kind == NativeSavedWorldOriginKind.NativeNewGame)
        {
            session.InitializeNewGameKnownMagic(assets.ReadNewGameKnownMagic());
        }
        if (session.State.ScannedModels is null && session.State.Scene == SceneKind.Field && session.State.FieldId == 74 && session.State.EventState is null && session.State.SavedWorld?.Origin.Kind == NativeSavedWorldOriginKind.NativeNewGame)
        {
            session.InitializeNewGameScannedModels(assets.ReadNewGameScannedModels());
        }
        if (session.State.SavedBattleFlags is null && session.State.Scene == SceneKind.Field && session.State.FieldId == 74 && session.State.EventState is null && session.State.SavedWorld?.Origin.Kind == NativeSavedWorldOriginKind.NativeNewGame)
        {
            session.InitializeNewGameSavedBattleFlags(assets.ReadNewGameSavedBattleFlags());
        }
        if (session.State.LimitProgress is null && session.State.Scene == SceneKind.Field && session.State.FieldId == 74 && session.State.EventState is null && session.State.SavedWorld?.Origin.Kind == NativeSavedWorldOriginKind.NativeNewGame)
        {
            session.InitializeNewGameLimitProgress(assets.ReadNewGameLimitProgress());
        }
        if (session.State.PocketStation is null && session.State.Scene == SceneKind.Field && session.State.FieldId == 74 && session.State.EventState is null && session.State.SavedWorld?.Origin.Kind == NativeSavedWorldOriginKind.NativeNewGame)
        {
            session.InitializeNewGamePocketStation(assets.ReadNewGamePocketStation());
        }
        if (session.State.GlobalRandom is null && session.State.Scene == SceneKind.Field && session.State.FieldId == 74 && session.State.EventState is null && session.State.SavedWorld?.Origin.Kind == NativeSavedWorldOriginKind.NativeNewGame)
        {
            session.InitializeNewGameGlobalRandom(assets.ReadNewGameGlobalRandom());
        }
        if (session.State.WeaponRecipes is null && session.State.Scene == SceneKind.Field && session.State.FieldId == 74 && session.State.EventState is null && session.State.SavedWorld?.Origin.Kind == NativeSavedWorldOriginKind.NativeNewGame)
        {
            session.InitializeNewGameWeaponRecipes(assets.ReadNewGameWeaponRecipes());
        }
        if (session.State.ShopHistory is null && session.State.Scene == SceneKind.Field && session.State.FieldId == 74 && session.State.EventState is null && session.State.SavedWorld?.Origin.Kind == NativeSavedWorldOriginKind.NativeNewGame)
        {
            session.InitializeNewGameShopHistory(assets.ReadNewGameShopHistory());
        }
        if (session.State.ShotAvailability is null && session.State.Scene == SceneKind.Field && session.State.FieldId == 74 && session.State.EventState is null && session.State.SavedWorld?.Origin.Kind == NativeSavedWorldOriginKind.NativeNewGame)
        {
            session.InitializeNewGameShotAvailability(assets.ReadNewGameShotAvailability());
        }
        if (session.State.InputConfiguration is null && session.State.Scene == SceneKind.Field && session.State.FieldId == 74 && session.State.EventState is null && session.State.SavedWorld?.Origin.Kind == NativeSavedWorldOriginKind.NativeNewGame)
        {
            session.InitializeNewGameInputConfiguration(assets.ReadNewGameInputConfiguration());
        }
        if (session.State.SeeD is { SalaryTable: null } && session.State.Scene == SceneKind.Field && session.State.FieldId == 74 && session.State.EventState is null && session.State.SavedWorld?.Origin.Kind == NativeSavedWorldOriginKind.NativeNewGame)
        {
            session.InitializeNewGameSalaryTable(assets.ReadNativeSalaryTable());
        }
        if (session.State.Economy is null && session.State.Scene == SceneKind.Field && session.State.FieldId == 74 && session.State.EventState is null && session.State.SavedWorld?.Origin.Kind == NativeSavedWorldOriginKind.NativeNewGame)
        {
            session.InitializeNewGameEconomy(assets.ReadNewGameEconomy());
        }
        if (session.State.CharacterVitals is null && session.State.Scene == SceneKind.Field && session.State.FieldId == 74 && session.State.EventState is null && session.State.SavedWorld?.Origin.Kind == NativeSavedWorldOriginKind.NativeNewGame)
        {
            session.InitializeNewGameCharacterVitals(assets.ReadNewGameCharacterVitals());
            initializedNativeParty = true;
        }
        if (session.State.CharacterAppearance is null && session.State.Scene == SceneKind.Field && session.State.FieldId == 74 && session.State.EventState is null && session.State.SavedWorld?.Origin.Kind == NativeSavedWorldOriginKind.NativeNewGame)
        {
            session.InitializeNewGameCharacterAppearance(assets.ReadNewGameCharacterAppearance());
        }
        MovieClock clock = movieClock ?? new MovieClock(session, gameDirectory);
        this.movieClock = clock;
        ownsMovieClock = movieClock is null;
        if (resolveGameFile is not null)
        {
            clock.ResolveGameFile = resolveGameFile;
        }
        if (modelOverrides is GameResourceHost guardianHost)
        {
            session.SynchronizeGuardianRoster(guardianHost.GuardianRules.Roster);
        }
        Events = new EventEngine(session);
        Events.ResolveNativeMenuRules = () => GameplayPolicy.MenuRules;
        Events.ResolveNameDefault = ReadNameDefault;
        Events.ResolveNamePresentation = VisitorNamePresentation;
        Events.ReadBattlePartyCapacity = () => EffectiveBattleAllyCount;
        Events.PreparingCheckpoint += CaptureNativeTutorialPlayback;
        Events.IsInspectionScriptEnabled = (objectId, scriptId) => !inspectionDisabledScripts.Contains((objectId, scriptId));
        Events.PrepareSpuAudio = () => (spuAudio ??= new SpuWaveAudioOutput(assets.GameDirectory, assets.ResolveMusicCue(MusicCue.EyesOnMe), audioEnabled, clock.ToolsDirectory, audioOutput)).Prepare();
        Events.StopSpuAudio = () => spuAudio?.Stop();
        Events.HasLiveSpuAudio = () => spuAudio?.HasLiveAudio == true;
        Events.ReadFieldMagicStatRules = (vitals, row) => BattleResources.ReadPlayerNativeStatRules(vitals, row, session.State.BattleLoadouts?.ResolveWeaponId(vitals.Records[row].CharacterId));
        Events.IsFieldMagicAvailable = (spell, seals) => FieldItemCatalog.IsFieldMagic(spell, seals);
        Events.ResolveNativeFieldItem = id => FieldItemCatalog.FieldItem(id);
        Events.ResolveBlueMagicLearningCost = BlueMagicLearningCost;
        Events.PreserveOtherGuardianCompatibility = () => (modelOverrides as GameResourceHost)?.GuardianRules.PreserveOtherCompatibility == true;
        Events.ResolveNativeFieldItemStatRules = assets.ReadFieldItemStatRules;
        Events.ResolveNativeAutoJunction = (vitals, row, priority) => assets.ReadNativeTutorialCatalog().AutoJunction(vitals, row, priority);
        ConfigureTripleTriadHost();
        ConfigureBattleHost();
        ConfigureRandomEncounterHost();
        Events.OperationCompleted += ObservePendingBattle;
        if (assets.NativeRuntimeProfile is { IsVerified: true })
        {
            if (assets.Resources.Source.Edition == GameDataEdition.Remastered || assets.Resources.HasEncodedReplacement(NativeTableResources.Salary))
            {
                Events.SelectedSalaryTable = assets.ReadNativeSalaryTable();
            }
            Events.ShakeTables = assets.ReadNativeShakeTables();
            Events.DrawPointParticleTables = assets.ReadNativeDrawPointParticleTables();
            Events.ReadNativeFieldParticleDefinition = id => ReadFieldParticleResources(id)?.Definition;
            Events.NativeFieldParticleRandomTable = Enumerable.Range(0, 256).Select(Events.DrawPointParticleTables.Random).ToArray();
            Events.ResolveNativeDrawPointDirection = FieldNativeScriptDirectionProbe.ResolveFacing;
        }
        if (initializedNativeParty)
        {
            // Native470560 writes field-party DWORD1CFE990=FFFFFF00 after actual New Game.
            Events.Scene.Party.Clear();
            Events.Scene.Party.AddRange([0, 255, 255]);
        }
        if (gameplaySaveFacts is null && session.State.EventState is null && session.State.DepartingFieldState is null && session.State.WorldEventState is null && (session.State.FieldLoadContext?.Origin is NativeFieldLoadOrigin.GameplaySave or NativeFieldLoadOrigin.GameplayContinuation || session.State.Scene == SceneKind.WorldMap && session.State.OriginalSave is null))
        {
            gameplaySaveFacts = session.State.GameplaySceneFacts;
        }
        if (gameplaySaveFacts is not null)
        {
            Events.InitializeGameplaySave(assets.NativeRuntimeProfile ?? throw new NotSupportedException("Gameplay save loading requires a supported installed native runtime profile."), gameplaySaveFacts);
            if (session.State.Scene == SceneKind.WorldMap)
            {
                session.SetWorldEventState(Events.CaptureWorldEventState());
            }
        }
        else if (session.State.EventState is null && session.State.DepartingFieldState is null && (session.State.WorldEventState is not null || session.State.Scene == SceneKind.WorldMap))
        {
            NativeFieldRuntimeProfile profile = assets.NativeRuntimeProfile ?? throw new NotSupportedException("World save loading requires a supported installed native runtime profile.");
            bool capture = session.State.WorldEventState is null;
            if (session.State.WorldEventState is { } retainedWorldEvents)
            {
                Events.RestoreWorldEventState(retainedWorldEvents, profile);
            }
            else
            {
                Events.InitializeWorldSave(profile);
            }
            if (session.State is { Scene: SceneKind.WorldMap, OriginalSave: not null, WorldArrival: { } arrival } && Events.Scene.MusicProcess is { Bootstrap.Rule: NativeMusicBootstrap.OriginalSaveRule, SelectionAuthority: null })
            {
                PrepareInstalledWorldMusic(arrival)();
                capture = true;
            }
            if (capture)
            {
                session.SetWorldEventState(Events.CaptureWorldEventState());
            }
        }
        else if (session.State.OriginalSave is not null && session.State.EventState is null && session.State.FieldLoadContext?.Origin == NativeFieldLoadOrigin.OriginalSave)
        {
            Events.InitializeOriginalSave(assets.NativeRuntimeProfile ?? throw new NotSupportedException("Original PC save loading requires a supported installed native runtime profile."));
        }
        Events.MoviePlayback = () => clock.State;
        clock.AdvanceFrame = AdvanceMovieFrame;
        Events.AdvanceMovieFrames = clock.AdvanceFrames;
        Events.ReadMovieCameraFlags = ReadNativeMovieCameraFlags;
        Events.MovieSkipRequested += clock.Skip;
        Events.LoadSoundResource = _ => SoundResourceStatus.Muted;
        Events.ResolveGlobalSoundResource = ResolveGlobalSound;
        Events.PrepareWorldTransition = PrepareNativeWorldEntry;
        Events.ReadNativeVibrationBank = () => assets.ReadVibrationProfiles().Field;
        Events.ResolveNativeShopDefinitions = assets.ReadNativeShopDefinitions;
        Events.ResolveNativeWeaponShopDefinitions = assets.ReadNativeWeaponShopDefinitions;
        Events.ResolveNativeMagazinePage = (itemId, pageId) => FieldItemCatalog.MagazinePage(itemId, pageId);
        Events.ResolveNativeRefinementDefinitions = assets.ReadNativeRefinementDefinitions;
        Events.ReadNativeDrawPointCatalog = assets.ReadNativeDrawPointCatalog;
        Events.ReadNativeActorInfoArena = assets.ReadNativeActorInfoArena;
        Events.ReadSteamDiscMount = selectedDisc => NativeSteamDiscMountReader.Read(assets.GameDirectory, selectedDisc, assets.Resources);
        SynchronizeGameplayTuning();
        snapshotPreparation = session.BindSnapshotPreparation(PrepareSnapshot);
    }

    private GameState PrepareSaveScene(GameState state)
    {
        Events.RequireClosedAbilityShop();
        state = PrepareSceneLightingSnapshot(state);
        if (diagnosticBattle is not null)
        {
            throw new NotSupportedException("Diagnostic battle lifecycle persistence is unsupported; retain the declared recipe and restart a fresh process instead.");
        }
        return state;
    }

    private GameState PrepareSnapshot(GameState state)
    {
        state = PrepareSaveScene(state);
        if (!Events.HasFieldProgram && state.WorldEventState is not null)
        {
            return state with { WorldEventState = Events.CaptureWorldEventState() };
        }
        if (state.Scene == SceneKind.Field && state.DepartingFieldState is null && Field is not null && Events.NextTrigger.Kind == PlayerTriggerKind.FieldTransition)
        {
            // Until the destination is allocated the outgoing VM still owns the completed callback.
            return state with { DepartingFieldState = Events.Capture() };
        }
        if (state.Scene is SceneKind.Field or SceneKind.Movie && HasCurrentFieldAllocation || state.Scene == SceneKind.WorldMap && HasSuspendedWorldField || battle is not null && Events.PendingMenuBattle is not null || tutorial is not null)
        {
            // Suspended exploration publishes its current shared owners and battle callbacks only for persistence.
            return state with { EventState = Events.Capture(), WorldEventState = null };
        }
        return state;
    }

    internal void PublishEventProcess()
    {
        if (Events.HasFieldProgram)
        {
            session.SetEventState(Events.Capture());
        }
        else
        {
            session.SetWorldEventState(Events.CaptureWorldEventState());
        }
    }

    public EventEngine Events { get; }

    internal event Action<WorldVehicleSoundFrame?>? WorldVehicleSound;

    internal GameAssets ValidationAssets => assets;

    internal event Action<GameWorld>? BeforeFieldAllocation;

    internal bool HasCurrentFieldAllocation => session.State.Scene != SceneKind.WorldMap && worldScene is null && Events.FieldId == session.State.FieldId && Events.NextTrigger.Kind is not (PlayerTriggerKind.FieldTransition or PlayerTriggerKind.WorldMap);

    private bool HasSuspendedWorldField => Field is not null && worldScene is not null;

    internal bool AdvanceMovieFrame(MoviePlaybackState playback, double seconds) => AdvanceMovieFrame(playback, seconds, 0, 0);

    internal bool AdvanceMovieFrame(MoviePlaybackState playback, double seconds, float horizontal, float vertical, int vibrationClockUnits = 4)
    {
        int field = session.State.FieldId;
        int movie = session.State.MovieIndex;
        NativeMovieSource source = MovieClock.RequireSource(session.State);
        session.SetMoviePlayback(playback);
        session.SetMoviePosition(seconds);
        // MOVIE owns startup records0/1; later decoded records each own one ordinary callback.
        // A resumed decoder first redisplays the saved frame. Its executed CAM receipt already
        // owns that callback: running it twice repeats scripts and violates consecutive CAM order.
        bool alreadyExecuted = Events.Scene.NativeMovieMask?.Playback?.AppliedRecord == playback.FrameIndex;
        if (playback.FrameIndex >= 2 && !alreadyExecuted)
        {
            RefreshSceneMods();
            Events.StepMovieFrame(horizontal, vertical, vibrationClockUnits);
        }
        return session.IsMoviePlaying && session.State.MovieIndex == movie && session.State.FieldId == field && session.State.MovieSource == source;
    }

    internal void ResumeVibrationAfterPause(bool vibrationEnabled)
    {
        if (battle is { } active)
        {
            active.ResumeVibrationAfterPause();
        }
        else
        {
            session.ResumeVibrationAfterPause(assets.ReadVibrationProfiles().System, vibrationEnabled);
        }
    }
    public FieldAssets? Field { get; private set; }
    private IDisposable? activeFieldLease;
    private WorldMapLocations? worldLocations;

    internal static WorldState? GetWorldPlaceArrival(SceneEventState departingScene, GameState state)
    {
        if (state.Scene != SceneKind.Field || state.FieldArrival?.FieldId != state.FieldId)
        {
            return null;
        }
        return state.FieldLoadContext switch
        {
            { Origin: NativeFieldLoadOrigin.WorldReturn } context when context.FieldId == state.FieldId => state.DepartingWorldState,
            // Older standalone arrivals retain the departing field's request but have no load context.
            null when departingScene.WorldTransitionRequest is not null => state.DepartingWorldState,
            _ => null
        };
    }

    internal DiagnosticHostPhaseTiming? HostPhaseTiming { get; set; }
    internal EventEngine.PreparedFieldRestore? PendingFieldRestore { get; set; }
    internal bool DeferFieldDepartureCapture { get; set; }

    public WorldMapScene? WorldScene => worldScene;
    public DialogueState? CurrentDialogue => session.State.Scene == SceneKind.WorldMap ? worldScene?.CurrentDialogue : Events.CurrentDialogue;
    public PlayerTrigger NextTrigger => PendingEntityName is { } pendingName ? new(PlayerTriggerKind.Dialogue, session.State.FieldId, Events.Frame, null, pendingName.DefaultName) : session.State.RandomEncounters?.Pending is { } random ? new(PlayerTriggerKind.Battle, random.FieldId, random.Frame, null, null) : worldScene is not null && session.State.Scene == SceneKind.WorldMap ? worldScene.CurrentDialogue is { } dialogue ? new PlayerTrigger(PlayerTriggerKind.Dialogue, session.State.FieldId, worldScene.State.Frame, dialogue.MessageId, dialogue.Text) : new PlayerTrigger(PlayerTriggerKind.WorldMap, session.State.FieldId, worldScene.State.Frame, null, null) : Events.FieldId != session.State.FieldId ? new PlayerTrigger(PlayerTriggerKind.FieldTransition, session.State.FieldId, worldScene?.LastDeparture?.Frame ?? Events.Frame, null, null) : Events.NextTrigger;

    public bool EnsureField()
    {
        if (session.State.Scene == SceneKind.WorldMap)
        {
            CancelGatewayPreparation();
            if (worldScene is not null)
            {
                if (pendingWorldDepartureCapture)
                {
                    // The prepared entry runs inside the field callback. Capture only after it returns,
                    // so direct graphical steps retain the completed VM and music-loader state too.
                    Events.RestoreWorldPartySelection();
                    session.SetDepartingFieldState(Events.Capture());
                    pendingWorldDepartureCapture = false;
                }
                if (session.State.DepartingFieldState is System.Text.Json.JsonElement departure)
                {
                    session.SetEventState(departure);
                    session.SetDepartingFieldState(null);
                }
                return false;
            }
            if (Field is null && (session.State.DepartingFieldState ?? session.State.EventState) is System.Text.Json.JsonElement savedField)
            {
                LoadField(savedField.GetProperty("FieldId").GetInt32(), null, savedField, restoreDeparting: true);
            }
            else if (battle?.ReadDefinition().AddedEnemySources is { Count: > 0 })
            {
                ValidateBattleHostState();
            }
            if (Events.Scene.WorldMusicLoad is null)
            {
                throw new NotSupportedException("World restoration requires its executed native music-loader receipt; migrate this save explicitly.");
            }
            worldScene = new WorldMapScene(session, assets.GameDirectory, assets.Resources, modelOverrides: modelOverrides, nativeSourceFieldName: Field?.Name)
            {
                ReadBattlePartyCapacity = () => EffectiveBattleAllyCount
            };
            ConfigureWorldScene(worldScene);
            if (session.State.DepartingFieldState is System.Text.Json.JsonElement frozenDeparture)
            {
                session.SetEventState(frozenDeparture);
            }
            session.SetDepartingFieldState(null);
            if (Events.RestoreWorldPartySelection())
            {
                PublishEventProcess();
            }
            session.DismissDialog();
            return true;
        }
        bool returningFromWorld = worldScene is not null;
        if (returningFromWorld)
        {
            WorldVehicleSound?.Invoke(null);
            worldScene!.Dispose();
            worldScene = null;
        }
        // A world arrival starts a new visit even when its packet names the frozen departing field.
        if (!returningFromWorld && Field?.Id == session.State.FieldId && HasCurrentFieldAllocation)
        {
            RefreshSceneMods();
            UpdateGatewayPreparation();
            return false;
        }
        if (Field is null && session.State.DepartingFieldState is System.Text.Json.JsonElement departing)
        {
            LoadField(departing.GetProperty("FieldId").GetInt32(), null, departing, restoreDeparting: true);
        }
        if (Field is not null)
        {
            BeforeFieldAllocation?.Invoke(this);
        }
        LoadField(session.State.FieldId, session.State.FieldArrival, session.State.EventState);
        session.SetDepartingFieldState(null);
        return true;
    }

    private void LoadField(int fieldId, FieldTransition? arrival, System.Text.Json.JsonElement? snapshot, bool restoreDeparting = false, EventEngine.PreparedFieldRestore? preparedRestore = null)
    {
        using DiagnosticHostPhaseTiming.Scope timing = HostPhaseTiming?.Measure(DiagnosticHostPhase.FieldAllocation) ?? default;
        ClearSceneInspection();
        ValidateDiscJumpArrival(arrival, snapshot is null);
        if (restoreDeparting && (session.EventRandom is null || session.VibrationProcess is null || session.FieldFade is null || session.ShopHistory is null || session.MenuRandom is null || session.WeaponRecipes is null))
        {
            throw new NotSupportedException("Restoring a dormant field cannot supply the unknown current world event/menu random, vibration, fade or shop owners from its earlier snapshot.");
        }
        if (PendingFieldRestore is { } pending)
        {
            PendingFieldRestore = null;
            if (snapshot is System.Text.Json.JsonElement source && pending.Matches(source))
            {
                preparedRestore = pending;
            }
        }
        PreparedGateway? prepared = TakeGatewayPreparation(fieldId, arrival, snapshot is not null);
        HostPhaseTiming?.RecordFieldPreparation(prepared is not null);
        IDisposable lease = assets.PinField(fieldId, prepared?.Field, out FieldAssets next);
        try
        {
            if (prepared?.Atlas is { } atlas)
            {
                backgroundAtlases.Publish(atlas with { Tiles = next.Background });
            }
            LoadPinnedField(next, lease, arrival, snapshot, restoreDeparting, preparedRestore);
        }
        finally
        {
            if (!ReferenceEquals(activeFieldLease, lease))
            {
                lease.Dispose();
            }
        }
    }

    private void LoadPinnedField(FieldAssets next, IDisposable lease, FieldTransition? arrival, System.Text.Json.JsonElement? snapshot, bool restoreDeparting, EventEngine.PreparedFieldRestore? preparedRestore)
    {
        Events.ReadNativeFieldRegistrationResources = () => next.NativeRegistration;
        NativeFieldSoundTable ReadFieldSoundTable(int fieldId)
        {
            FieldSoundEffectTable? table = assets.LoadOptionalFieldSoundEffects(fieldId, out string memberName);
            return new NativeFieldSoundTable(memberName, table?.Sha256, table?.EffectIds ?? []);
        }
        Events.ReadNativeFieldSoundTable = ReadFieldSoundTable;
        Events.ResolveFieldSoundEffectTable = () => ReadFieldSoundTable(next.Id);
        Events.AnimationFrameCount = next.GetAnimationFrameCount;
        Events.ReadNativeEmptyAnimationTerminals = models => assets.ReadNativeEmptyAnimationTerminals(next, models);
        Events.ReadNativeEyes = model => (uint)model < next.Models.Count ? next.Models[model].NativeEyes : null;
        Events.ReadNativeModelParts = model => (uint)model < next.Models.Count ? next.Models[model].NativeParts : null;
        Events.ReadNativeModelRegistrationParts = model => (uint)model < next.Models.Count ? next.Models[model].NativeRegistrationParts ?? next.Models[model].NativeParts : null;
        Events.CaptureFootstepModelOrigin = query => query.CameraIndex is int savedCamera
            ? NativeFootstepSoundAdapter.Capture(next.GetCamera(savedCamera), savedCamera, query)
            : NativeFootstepSoundAdapter.Capture(ReadNativeFootstepCamera(next, false), Events.Scene.CameraIndex, query);
        Events.ResolveFootstepSound = (actor, mode, beforeCameraSelection) => NativeFootstepSoundAdapter.Resolve(ReadNativeFootstepCamera(next, beforeCameraSelection), actor, mode, () => assets.LoadFieldSoundEffects(next.Id));
        Events.ReadFaceBaseline = actor =>
        {
            next.GetAnimationFrameCount(actor.RenderModelId, actor.AnimationId);
            Vector3 rotation = next.Models[actor.RenderModelId].ReadFirstControlRotation(actor.AnimationId, 0);
            return new FaceDirectionBaseline((int)MathF.Round(rotation.Y * 4096 / MathF.Tau) / 16, (int)MathF.Round(rotation.Z * 4096 / MathF.Tau) / 16, (int)MathF.Round(rotation.X * 4096 / MathF.Tau) / 16);
        };
        Events.ReadFaceAnchorHeight = actor => next.Models[actor.RenderModelId].GetFirstControlBoneHeight(actor.AnimationId, actor.AnimationFrame, actor.RootTranslationZ, actor.FirstControlRotation);
        Events.CanDisableAdditionalControl = actor =>
        {
            FieldModel model = next.Models[actor.RenderModelId];
            int additional = model.ControlBones.Additional;
            return (uint)additional >= model.Bones.Count || !model.Bones.Any(bone => bone.Parent == additional);
        };
        Events.ResolveWalkmesh = (x, y) => next.Walkmesh.TryPosition(x, y, out Vector3 position, out int triangle, Events.Scene.LockedTriangles) ? new WalkmeshPosition(position, triangle) : null;
        Events.CanSetBackgroundScroll = (layer, settings) => BackgroundScrollCertificate.CanSetForState(next, Events.Scene, Events.Actors, layer, settings);
        Events.CanSetBackgroundScrollRatio = (layer, settings) => BackgroundScrollCertificate.CanSetRatioForState(next, Events.Scene, Events.Actors, layer, settings);
        Events.CanSetBackgroundScrollPosition = (layer, x, y) => DirectBackgroundScrollCertificate.CanSet(next, Events.Scene, layer, x, y) || NativeNonselectedBackgroundScrollCertificate.CanSetDirect(next, Events.Scene, layer, x, y) || NativeWrappedBackgroundScrollCertificate.CanSetDirect(next, Events.Scene, layer, x, y);
        Events.ResolveNativeActorScrollCenter = nativeActor => ActorBackgroundScrollCertificate.Resolve(next, Events.Scene, Events.Actors, nativeActor);
        Events.ResolveNativeLayerActorScrollCenter = (layer, nativeActor) => ActorBackgroundScrollCertificate.Resolve(next, Events.Scene, Events.Actors, nativeActor, layer);
        Events.CanSetNativeLayerActorLinearBackgroundScroll = (layer, actor, duration) => ActorBackgroundScrollCertificate.CanSetInterpolated(next, Events.Scene, Events.Actors, actor, duration, layer);
        Events.CanSetNativeLayerActorCosineBackgroundScroll = (layer, actor, duration) => ActorBackgroundScrollCertificate.CanSetInterpolated(next, Events.Scene, Events.Actors, actor, duration, layer);
        Events.CanRestoreNativeActorScroll = (scene, actors) => ActorBackgroundScrollCertificate.CanRestore(next, scene, actors);
        Events.CanSetNativeActorCosineBackgroundScroll = (actor, duration) => ActorBackgroundScrollCertificate.CanSetInterpolated(next, Events.Scene, Events.Actors, actor, duration);
        Events.CanSetNativeActorLinearBackgroundScroll = (actor, duration) => ActorBackgroundScrollCertificate.CanSetInterpolated(next, Events.Scene, Events.Actors, actor, duration);
        Events.CanSetPartyBackgroundScroll = (partySlot, nativeActorId, duration) => BackgroundScrollCertificate.CanSetPartyPosition(next, Events.Scene, Events.Actors, partySlot, nativeActorId, duration);
        Events.CanSetExplicitCosineBackgroundScroll = (query, scene) => ExplicitCosineScrollCertificate.CanSet(next, query, scene);
        Events.CanSetCosineBackgroundScroll = (layer, x, y, duration) => BackgroundScrollCertificate.CanSetCosinePosition(next, Events.Scene, layer, x, y, duration);
        Events.ResolveNativeNormalBackgroundScrollCenter = () => DirectBackgroundScrollCertificate.ResolveNormalCenter(next, Events.Scene, Events.Actors);
        Events.ResolvePartyTraceTriangle = (x, y, z) => FieldPartyTraceGeometry.Resolve(next.Walkmesh, x, y, z);
        Events.ResolveNativeTriangleHeight = (triangle, x, y) => FieldPartyTraceGeometry.ResolveTriangleHeight(next.Walkmesh, triangle, x, y);
        Events.ResolveNativeTriangleCentroid = triangle => FieldPartyTraceGeometry.ResolveTriangleCentroid(next.Walkmesh, triangle);
        Events.CanUseNativeFieldEntryStack = arrival => NativeFieldEntryStackAdapter.Supports(next, arrival);
        Events.NativeFieldWalkmeshHash = next.WalkmeshHash;
        Events.CanSetLinearBackgroundScroll = query => DirectBackgroundScrollCertificate.CanSetLinear(next, query) || NativeWrappedBackgroundScrollCertificate.CanSet(next, query, Events.Scene.CameraIndex) || NativeNonselectedBackgroundScrollCertificate.CanSetLinear(next, query);
        Events.CanRestoreLinearBackgroundScroll = scene => DirectBackgroundScrollCertificate.SupportsLinearPhase(next, scene) || NativeWrappedBackgroundScrollCertificate.SupportsLinearPhase(next, scene) || NativeNonselectedBackgroundScrollCertificate.SupportsLinearPhase(next, scene);
        Events.CanBeginLinearBackgroundScroll = (query, scene) => DirectBackgroundScrollCertificate.CanBeginLinear(next, query, scene) || NativeWrappedBackgroundScrollCertificate.CanBegin(next, query, scene) || NativeNonselectedBackgroundScrollCertificate.CanBeginLinear(next, query, scene);
        Events.CanUseNativeJoinMovement = actor => NativeJoinMovementAdapter.Supports(next, Events.Scene, actor);
        Events.ResolveNativeJoinMovement = query => NativeJoinMovementAdapter.Resolve(next, Events.Scene, query);
        Events.CanUseNativePlayerMovement = actor => NativePlayerMovementAdapter.Supports(next, Events.Scene, actor);
        Events.SetNativePlayerMovementProviders(query => NativePlayerMovementAdapter.Resolve(next, Events.Scene, query), query => NativePlayerMovementAdapter.ResolveEndpoint(next, Events.Scene, query));
        Events.CanUseNativeScriptMove = actor => NativeScriptMovementAdapter.Supports(next, Events.Scene, actor);
        Events.CanRestoreNativeScriptMovementPlacement = (actor, position) => NativeScriptMovementAdapter.CanRestorePlacement(next, Events.Scene, actor, position);
        Events.ResolveNativeActorFacing = query => FieldNativeScriptDirectionProbe.ResolveFacing(query.FixedX, query.FixedY, query.TargetX, query.TargetY);
        Events.ResolveNativeScriptDirection = query => NativeScriptMovementAdapter.ResolveDirection(next, Events.Scene, query, Events.Actors.FirstOrDefault(actor => actor.ObjectId == query.ObjectId));
        Events.ResolveNativeScriptMovement = query => NativeScriptMovementAdapter.ResolveGeometry(next, Events.Scene, query, Events.Actors.FirstOrDefault(actor => actor.ObjectId == query.ObjectId));
        Events.ResolveFieldArrival = arrival =>
        {
            HashSet<int> locked = Enumerable.Range(0, next.Walkmesh.Triangles.Count).Where(index => index != arrival.Triangle).ToHashSet();
            return next.Walkmesh.TryPosition(arrival.X, arrival.Y, out Vector3 position, out int triangle, locked) ? new WalkmeshPosition(position, triangle) : null;
        };
        Events.InitInputAxisDirection = next.Information?.ControlDirection ?? 0;
        Events.ReadCameraInputAxisDirection = next.Information is { } cameraInformation ? cameraInformation.GetCameraControlDirection : null;
        NativeFieldLoadContext? loadContext = snapshot is null ? session.State.FieldLoadContext : null;
        if (loadContext is not null)
        {
            loadContext.Validate();
            if (loadContext.FieldId != next.Id)
            {
                throw new InvalidDataException("The native field allocation request does not match the selected original resource.");
            }
        }
        WorldState? worldPlaceArrival = !restoreDeparting && snapshot is null ? GetWorldPlaceArrival(Events.Scene, session.State) : null;
        ushort? inheritedPlaceId = worldPlaceArrival is not null ? unchecked((ushort)(worldLocations ??= WorldMapLocations.Read(assets.Resources)).GetPlaceId(worldPlaceArrival.X, worldPlaceArrival.Z)) : null;
        if (snapshot is null && session.FieldRequestPacket is { } requestPacket)
        {
            session.SetFieldRequestPacket(requestPacket.WithConsumedRequest());
        }
        if (snapshot is null && loadContext?.Origin == NativeFieldLoadOrigin.BattleDefeat)
        {
            NativeBattleAbandonment abandoned = session.State.AbandonedNativeBattles is { Length: > 0 } history ? history[^1] : throw new InvalidDataException("Fresh defeat allocation lost its actual result1 writer.");
            Events.BindNativeFreshDefeatOutcome(abandoned);
        }
        if (snapshot is null && EditorInitialScene is { } editorScene)
        {
            Events.InitializeEditorEntryScene(editorScene);
            EditorInitialScene = null;
        }
        if (preparedRestore is null && snapshot is System.Text.Json.JsonElement source && !legacyGameplayProjection && session.WorldConfiguration is not null)
        {
            // Field allocation and VM restore consume the same checkpoint, including the dormant native memory.
            preparedRestore = EventEngine.PrepareFieldRestore(source);
        }
        Events.LoadField(next.Id, next.Jsm, next.Messages, arrival, previousFieldId: snapshot is null ? session.State.PreviousFieldId : null, nativeRuntimeProfile: SelectFieldRuntimeProfile(snapshot), worldEntityAllocationContext: snapshot, inheritedPlaceId: inheritedPlaceId, restoringCheckpoint: snapshot is not null, fieldLoadReason: loadContext?.Reason, preparedRestore: preparedRestore, scriptBindings: next.ScriptBindings, scriptActors: next.ScriptActors);
        if (snapshot is null && EditorInitialParty is { } editorParty)
        {
            Events.InitializeEditorParty(editorParty);
            EditorInitialParty = null;
        }
        if (snapshot is null && EditorInitialLocalMemory is { } editorLocals)
        {
            Events.InitializeEditorLocalMemory(editorLocals);
            EditorInitialLocalMemory = null;
        }
        if (snapshot is null && EditorInitialNamedMemory is { Length: > 0 } editorNames)
        {
            Events.InitializeEditorNamedMemory(editorNames.Select(entry => (entry.Package, entry.Name, entry.Value, entry.FieldLocal)).ToArray());
            EditorInitialNamedMemory = null;
        }
        if (next.Information is FieldInformation information)
        {
            Events.InfGateways = information.Gateways.Select((gateway, index) => (Gateway: gateway, Index: index)).Where(item => item.Gateway.Defined || item.Gateway.DestinationField < 72).Select(item => CreateInfGateway(item.Gateway, item.Index)).ToArray();
            Events.InfAreaTriggers = information.AreaTriggers.Select((trigger, index) => (Trigger: trigger, Index: index)).Where(item => item.Trigger.AreaId != 255).Select(item => new InfAreaTrigger(item.Trigger.Start, item.Trigger.End, item.Trigger.AreaId, item.Trigger.Side, item.Index)).ToArray();
        }
        if (snapshot is System.Text.Json.JsonElement saved)
        {
            if (legacyGameplayProjection)
            {
                Events.RestoreLegacyGameplayState(saved, restoreSharedState: !restoreDeparting);
            }
            else if (restoreDeparting)
            {
                Events.RestoreFieldState(saved, preparedRestore);
            }
            else
            {
                Events.Restore(saved, preparedRestore);
            }
            Events.CompleteNativeFieldParticleMigration();
            Events.BindNativeFieldSoundWord();
        }
        if (!legacyGameplayProjection && snapshot is not null && !session.HasActiveBattle && !HasRetiredWorldBattleFieldAllocation() && Events.Scene.NativeFieldRegistration is { } registration)
        {
            Events.RehydrateNativeModelResources();
            registration = Events.Scene.NativeFieldRegistration!;
            NativeBattleRetainedMemory memory = restoreDeparting && Events.Scene.NativeEyeProcess is { } dormantEyes ? dormantEyes.Memory : session.CurrentNativeBattleMemory ?? throw new InvalidDataException("Registered field restore lost its shared physical resource memory.");
            Events.ValidateNativeBattleFieldRegistrationMemory(memory);
        }
        Field = next;
        fieldPaletteSlots = new();
        IDisposable? previousLease = activeFieldLease;
        activeFieldLease = lease;
        previousLease?.Dispose();
        registeredTextureRegistration = null;
        registeredTextureSource = null;
        registeredTextureModels = null;
        registeredTextureState = null;
        registeredTextureAnimations = null;
        if (snapshot is not null && !restoreDeparting)
        {
            SynchronizeExtendedRoster(GameplayPolicy);
        }
        if (snapshot is null && session.State.RandomEncounters is { } encounter)
        {
            session.SetRandomEncounters(encounter with { Native = encounter.Native with { WorldInitialized = false } });
        }
        ValidateBattleHostState();
        RefreshSceneMods();
    }

    public int RenderWidth => renderWidth;
    public int RenderHeight => renderHeight;
    internal bool AllocateSoftwareFieldFramebuffer { get; init; } = true;
    internal PixelBounds? FieldContentBounds => renderer?.ContentBounds;

    private NativeFieldPaletteSlots fieldPaletteSlots = new();

    private ICrossoverAppearance? crossoverAppearance;

    internal void SetCrossoverAppearance(ICrossoverAppearance? appearance)
    {
        crossoverAppearance = appearance;
        if (worldScene is not null)
        {
            worldScene.AppearanceProvider = appearance;
        }
        if (renderer != null)
        {
            renderer.AppearanceProvider = appearance;
        }
    }

    private FieldRenderer CreateFieldRenderer(FieldAssets field, int width, int height)
    {
        return new(field, width, height, AllocateSoftwareFieldFramebuffer) { SharedBackgroundAtlas = backgroundAtlases, NativePaletteSlots = fieldPaletteSlots, AppearanceProvider = crossoverAppearance };
    }

    public bool SetRenderSize(int width, int height)
    {
        if (renderWidth == width && renderHeight == height)
        {
            return false;
        }
        if (session.State.Scene != SceneKind.WorldMap)
        {
            renderer = CreateFieldRenderer(presentationField ?? Field ?? throw new InvalidOperationException("A field must be loaded before selecting its render target."), width, height);
        }
        renderWidth = width;
        renderHeight = height;
        return true;
    }

    public byte[] Render(TimeSpan elapsed, bool rareCardMarkers = true, ITriangleRenderer? triangleRenderer = null, float worldInterpolation = 1, float fieldInterpolation = 1, bool smoothFieldAnimation = false, bool nativeFieldShadows = true, FieldCamera? inspectionCamera = null, bool previewInspectionBackdrop = false, UiTheme? menuTheme = null)
    {
        if (Events.PendingTripleTriad is not null)
        {
            return RenderTripleTriad(menuTheme);
        }
        RequireSupportedMovieMaskRender();
        SceneLightingState? lighting = ReadSceneLighting();
        SceneColorGradeMods grades = (modelOverrides as GameResourceHost)?.SceneColorGrades ?? SceneColorGradeMods.Empty;
        if (session.State.Scene == SceneKind.WorldMap)
        {
            EnsureField();
            SceneColorGrade grade = grades.Resolve("world", lighting);
            return worldScene!.Render(renderWidth, renderHeight, triangleRenderer, worldInterpolation, grade with { LinearTint = lighting?.Look is null ? null : lighting.Tint }, SceneDirectionalLighting.Resolve(lighting));
        }
        FieldPresentationFrame frame = frozenLightingPresentationFrame ?? CaptureFieldPresentation();
        FieldPresentationSample sample = frozenLightingPresentationSample ?? fieldPresentation.Sample(frame, fieldInterpolation, smoothFieldAnimation);
        lastLightingPresentationFrame = frame;
        lastLightingPresentationSample = sample;
        lastLightingPresentationField = Field;
        BackgroundScrollFrame scroll = frame.Scroll;
        DebugSceneView? view = session.State.DebugView;
        NativeFieldShake shake = Events.FieldShake ?? throw new NativeShakeRenderException("Native field rendering requires its authentic shake process owner; migrate this save explicitly.");
        shake.Validate();
        NativeFieldFadeState fade = Events.FieldFade ?? throw new NotSupportedException("Native field rendering requires its actual fade process owner.");
        fade.Validate();
        renderer!.TriangleRenderer = triangleRenderer;
        renderer.CaptureEditorPicking = CaptureEditorPicking;
        renderer.UsePinnedBackgroundRevision(assets.Resources.CatalogGeneration);
        renderer.ActiveLighting = ActiveLighting;
        renderer.ColorGrade = grades.Resolve("field/" + ReadFieldResourceName(session.State), lighting);
        renderer.NativeFieldShadows = nativeFieldShadows;
        renderer.InspectionCamera = inspectionCamera;
        renderer.InspectionBackdropEnabled = previewInspectionBackdrop;
        FieldSceneView? customView = PrepareScene3D(frame, elapsed, triangleRenderer, inspectionCamera);
        bool revealHiddenDrawPoint = Events.Scene.DrawPointEnabled != 0 && (Events.Scene.DrawPointDisplayParameter & 1) == 0 && session.CharacterVitals?.HasActivePassiveAbility(79) == true;
        byte[] pixels = renderer.Render(Events.BackgroundStates, EditorDecorationIsolated ? [] : sample.Actors, elapsed, cameraIndex: Events.Scene.CameraIndex, backgroundModuleShades: sample.BackgroundShades, backgroundVisible: customView?.Background != FieldSceneBackgroundMode.Replace && (view?.BackgroundVisible ?? true), hiddenBackgroundModules: Scene3DHiddenModules(customView, view?.HiddenBackgroundModules), backgroundScrollOffsets: scroll.LayerOffsets, actorScrollOffset: scroll.ActorOffset, nativeWrapFrame: scroll.NativeWrap, drawingJitterX: shake.X.Output, drawingJitterY: shake.Y.Output, cardMarkers: rareCardMarkers && !EditorDecorationIsolated ? CreateCardMarkers(elapsed) : null, drawPointParticles: frame.DrawPointParticles, drawPointBlend: sample.DrawPointBlend, drawPointParticleTables: Events.DrawPointParticleTables, drawPointDisplayMask: Events.Scene.NativeDrawPointDisplayMask, fade: fade.Draw, backgroundVisibility: SceneBackgroundVisibility(), backgroundBlend: sample.Background, backgroundLayerScales: scroll.LayerScales, backgroundTileVisibility: modBackgroundVisibility, revealHiddenDrawPoint: revealHiddenDrawPoint, fieldParticles: frame.FieldParticleSprites, fieldParticleBlend: sample.FieldParticles, presentationFade: sample.Fade, fieldParticleTexture: Events.FieldParticleSprites.Count > 0 ? ReadFieldParticleTexture() : null);
        if (triangleRenderer is null)
        {
            SceneFadeComposite.Apply(pixels, sample.Fade ?? FieldFadeSample.FromNative(fade.Draw), renderWidth, renderer.ContentBounds);
        }
        return pixels;
    }

    public PlayerActionResult Apply(PlayerAction action)
    {
        EnsureField();
        if ((action.HasOrbitInput || action.CameraSettings is not null) && (session.State.Scene != SceneKind.WorldMap || action.Kind is not (PlayerActionKind.Move or PlayerActionKind.Wait or PlayerActionKind.WorldButtons)))
        {
            throw new ArgumentException("World camera controls require a world movement, wait or vehicle action.", nameof(action));
        }
        if (PendingEntityName is not null)
        {
            if (action.Kind == PlayerActionKind.EnterName)
            {
                if (action.Value != 0 || action.Quantity is not null || action.Frames != 1 || action.Horizontal != 0 || action.Vertical != 0 || action.CameraHorizontal != 0)
                {
                    throw new ArgumentException("Entity naming accepts only its name text.", nameof(action));
                }
                CompleteEntityName(action.Text ?? PendingEntityName.DefaultName);
                return new PlayerActionResult(true, NextTrigger, 0);
            }
            return new PlayerActionResult(false, new PlayerTrigger(PlayerTriggerKind.Dialogue, session.State.FieldId, Events.Frame, null, PendingEntityName.DefaultName), 0, "Complete the required entity name before continuing.");
        }
        if (Events.Scene.NativeTutorial is not null || Events.Scene.NativeMenuTutorial is not null)
        {
            return ApplyNativeTutorial(action);
        }
        if (NativeFieldMenuSeals.Blocks(action.Kind, session.InputConfiguration))
        {
            return new PlayerActionResult(false, NextTrigger, 0, NativeFieldMenuSeals.BlockedMessage);
        }
        if (action.Kind is PlayerActionKind.OpenCallShop or PlayerActionKind.OpenJunkShop or PlayerActionKind.CloseAbilityShop || Events.HasAbilityShop)
        {
            bool worldMap = session.State.Scene == SceneKind.WorldMap;
            bool available = !HasPendingBattle && battle is null && ActiveTripleTriad is null && (!worldMap || worldScene!.CurrentDialogue is null);
            bool accepted = available && Events.ApplyAbilityShop(action, worldMap);
            return new PlayerActionResult(accepted, NextTrigger, 0, accepted ? null : "The current menu cannot perform this shop action.");
        }
        if (action.Kind == PlayerActionKind.UseFieldItem && FieldItemCatalog.FieldItem(action.Value) is { SupportsBattleUse: true } battleItem)
        {
            return ApplyMenuBattleItem(action, battleItem);
        }
        if (action.Kind == PlayerActionKind.UseFieldItem && FieldItemCatalog.FieldItem(action.Value) is { SupportsNameUse: true } namingItem)
        {
            return ApplyItemNaming(action, namingItem);
        }
        if (action.Kind == PlayerActionKind.UseFieldItem && ReadBlueMagicLearningStockMessage(action) is { } insufficientStock)
        {
            return new PlayerActionResult(false, NextTrigger, 0, insufficientStock) { PresentMenuRejection = true };
        }
        using VisitorRecovery? visitors = BeginVisitorRecovery(action);
        if (visitors is not null && action.Kind == PlayerActionKind.UseFieldItem && action.Quantity is int target &&
            FieldItemCatalog.FieldItem(action.Value) is { SupportsRecovery: false } item && (item.SupportsBlueMagicUse || item.SupportsCharacterUse) && visitors.Read(target) is not null)
        {
            return new PlayerActionResult(false, NextTrigger, 0, "This item requires an FFVIII character.") { PresentMenuRejection = true };
        }
        int acquiredBeforeItem = action.Kind == PlayerActionKind.UseFieldItem ? AcquiredGuardianForceMask() : 0;
        if (action.Kind is PlayerActionKind.TriadSelectCard or PlayerActionKind.TriadPlaceCard or PlayerActionKind.TriadAutoMove or PlayerActionKind.TriadTradeCard || Events.PendingTripleTriad is not null && action.Kind is PlayerActionKind.Confirm or PlayerActionKind.Cancel or PlayerActionKind.Wait)
        {
            return ApplyTripleTriad(action);
        }
        if (session.State.Scene == SceneKind.WorldMap)
        {
            PlayerActionResult worldResult = action.Kind == PlayerActionKind.ReadMagazinePage ? worldScene!.ReadMagazinePage(action, FieldItemCatalog.MagazinePage(action.Value, action.Quantity ?? -1)) : action.Kind == PlayerActionKind.UseFieldItem ? worldScene!.UseFieldItem(action, FieldItemCatalog.FieldItem(action.Value) ?? throw new NotSupportedException("World item use requires original installed metadata."), assets.ReadFieldItemStatRules, BlueMagicLearningCost(action.Value)) : action.Kind == PlayerActionKind.RefineItems ? worldScene!.RefineItems(action, assets.ReadNativeRefinementDefinitions()) : worldScene!.Apply(action);
            ObservePendingBattle();
            if (Field is not null && session.State.Scene != SceneKind.WorldMap)
            {
                session.SetDepartingFieldState(Events.Capture());
            }
            if (worldResult.Accepted && action.Kind == PlayerActionKind.UseFieldItem)
            {
                QueueItemGuardianForceNames(action.Value, acquiredBeforeItem);
            }
            visitors?.Commit(worldResult);
            return worldResult;
        }
        PlayerActionResult result = Events.Apply(action);
        visitors?.Commit(result);
        if (result.Accepted && action.Kind == PlayerActionKind.UseFieldItem)
        {
            QueueItemGuardianForceNames(action.Value, acquiredBeforeItem);
        }
        return PublishFieldAction(result);
    }

    private PlayerActionResult PublishFieldAction(PlayerActionResult result)
    {
        if (Events.FieldId != session.State.FieldId || Events.NextTrigger.Kind == PlayerTriggerKind.FieldTransition || session.State.Scene == SceneKind.WorldMap)
        {
            using DiagnosticHostPhaseTiming.Scope departure = HostPhaseTiming?.Measure(DiagnosticHostPhase.FieldDeparture) ?? default;
            Events.RestoreWorldPartySelection();
            // Diagnostic action callers consume the intermediate checkpoint directly. The player
            // continues on this same VM and only needs its serialized form if a save intervenes.
            if (!DeferFieldDepartureCapture || session.State.Scene != SceneKind.Field)
            {
                session.SetDepartingFieldState(Events.Capture());
            }
            pendingWorldDepartureCapture = false;
            return result;
        }
        ActorState? player = Events.PlayerActor;
        if (player is { Active: true, Visible: true })
        {
            session.SetPosition(player.X, player.Y);
        }
        return result;
    }

    public void Dispose()
    {
        try
        {
            if (Events.HasAbilityShop)
            {
                Events.ApplyAbilityShop(new PlayerAction(PlayerActionKind.CloseAbilityShop), session.State.Scene == SceneKind.WorldMap);
            }
            if (diagnosticBattle is not null)
            {
                EndDiagnosticBattle();
                snapshotPreparation.Dispose();
            }
            else if (diagnosticAllocationFaulted || battle?.EncounterAllocation is { Phase: BattleEncounterAllocationPhase.Loading } || battle?.Presentation is { HasActiveAction: true })
            {
                session.AbandonSnapshotPreparation(snapshotPreparation);
            }
            else
            {
                session.CompleteSnapshotPreparation(snapshotPreparation);
            }
        }
        finally
        {
            Events.PreparingCheckpoint -= CaptureNativeTutorialPlayback;
            Events.OperationCompleted -= ObservePendingBattle;
            gatewayPreparation?.Dispose();
            gatewayPreparation = null;
            spuAudio?.Dispose();
            if (ownsMovieClock)
            {
                movieClock.Dispose();
            }
            sceneImports?.Dispose();
            activeFieldLease?.Dispose();
            if (ownsAssets)
            {
                assets.Dispose();
            }
            battleAssets?.Dispose();
            preparedWorldEntry?.Dispose();
            worldScene?.Dispose();
        }
    }
}
