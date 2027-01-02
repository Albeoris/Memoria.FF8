using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Memoria.FF8.Runtime;

public sealed partial class GameSession : IEventServices
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    private static readonly JsonSerializerOptions SnapshotJsonOptions = CreateSnapshotJsonOptions();
    private static readonly JsonSerializerOptions CompactJsonOptions = new(SnapshotJsonOptions) { WriteIndented = false, Converters = { new ImmutableBytesJsonConverter() } };
    private SceneKind movieReturnScene;
    private bool acceleratingMovie;
    private NativeBattleRetainedMemory? coldBattleMemory;

    private static JsonSerializerOptions CreateSnapshotJsonOptions()
    {
        DefaultJsonTypeInfoResolver resolver = new();
        resolver.Modifiers.Add(type =>
        {
            foreach (JsonPropertyInfo property in type.Properties)
            {
                if (property.AttributeProvider?.GetCustomAttributes(typeof(JsonIgnoreAttribute), true).OfType<JsonIgnoreAttribute>().Any(attribute => attribute.Condition == JsonIgnoreCondition.WhenWritingNull) == true)
                {
                    // Missing means use an initial value on load; an intentional null must therefore be written.
                    property.ShouldSerialize = (_, _) => true;
                }
            }
        });
        resolver.Modifiers.Add(SnapshotOwnership.ConfigureSerialization);
        resolver.Modifiers.Add(ConfigureBattleSnapshotSerialization);
        return new() { WriteIndented = true, TypeInfoResolver = resolver, Converters = { new JsonStringEnumConverter() } };
    }

    private static void ConfigureBattleSnapshotSerialization(JsonTypeInfo type)
    {
        if (type.Type != typeof(GameState))
        {
            return;
        }
        for (int index = 0; index < type.Properties.Count; index++)
        {
            JsonPropertyInfo member = type.Properties[index];
            if (member.Name != nameof(GameState.Battle))
            {
                continue;
            }
            // An object property keeps null snapshots from resolving the entire battle contract.
            JsonPropertyInfo deferred = type.CreateJsonPropertyInfo(typeof(object), member.Name);
            deferred.AttributeProvider = member.AttributeProvider;
            deferred.Get = member.Get;
            deferred.Set = member.Set;
            deferred.Order = member.Order;
            deferred.IsRequired = member.IsRequired;
            deferred.IsGetNullable = member.IsGetNullable;
            deferred.IsSetNullable = member.IsSetNullable;
            deferred.ShouldSerialize = member.ShouldSerialize;
            deferred.CustomConverter = new BattleSnapshotPropertyConverter();
            type.Properties[index] = deferred;
            return;
        }
    }

    private sealed class BattleSnapshotPropertyConverter : JsonConverter<object>
    {
        public override object? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => JsonSerializer.Deserialize<BattleSnapshot>(ref reader, options);

        public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
            => JsonSerializer.Serialize(writer, (BattleSnapshot)value, options);
    }

    public GameSession(GameState state)
    {
        state = ChocoboRewardTransactions.Reconcile(NormalizeGuardianForceCompatibilityState(state));
        if (state.ScannedModels is { } scans)
        {
            state = state with { ScannedModels = scans.AsNative() };
        }
        Validate(state);
        State = state;
        movieReturnScene = SceneKind.Field;
    }

    public static GameSession CreateColdProcess(NativeBattleRetainedMemory? battleMemory = null)
    {
        NativeBattleRetainedMemory coldMemory = battleMemory ?? NativeBattleRetainedMemory.FromColdProcess();
        return new GameSession(CreateColdProcessState(coldMemory)) { coldBattleMemory = coldMemory };
    }

    private static GameState CreateColdProcessState(NativeBattleRetainedMemory? battleMemory)
    {
        return new GameState { NativeBattleMemory = battleMemory ?? NativeBattleRetainedMemory.FromColdProcess(), Playtime = NativePlaytimeState.FromColdProcess(), CrtRandom = NativeCrtRandomState.FromColdProcess(), MenuRandom = NativeMenuRandomState.FromColdProcess(), FieldFade = NativeFieldFadeState.FromColdProcess(), VibrationProcess = NativeVibrationProcessState.FromColdProcess(), EventRandom = NativeEventRandomState.FromColdProcess(), ExamTimer = NativeExamTimerState.FromColdProcess(), MessageVariables = NativeMessageVariables.FromColdProcess(), GlobalSoundProcess = NativeGlobalSoundProcess.FromBufferlessColdProcess(), SalaryPresentation = NativeSalaryPresentation.FromColdProcess(), FieldShake = NativeFieldShake.FromColdProcess(), FieldBars = NativeFieldBarsState.FromColdProcess(), WorldProcess = NativeWorldProcess.FromColdProcess(), FieldButtonInput = NativeFieldButtonInput.FromColdProcess() };
    }

    private GameState state = null!;
    public GameState State
    {
        get => state;
        private set => state = UpdateGuardianUnlocks(ChocoboRewardTransactions.Reconcile(value), state);
    }

    public void BeginMovieAcceleration()
    {
        if (!IsMoviePlaying || acceleratingMovie)
        {
            throw new InvalidOperationException("Movie acceleration requires one active movie owner.");
        }
        acceleratingMovie = true;
    }

    public void EndMovieAcceleration(MovieSkipFrames? frames)
    {
        acceleratingMovie = false;
        frames?.Validate();
    }

    public NativeWorldControlState? WorldControls => State.WorldControls;
    public bool CanStoreNativeEventOwners => true;
    public NativeWorldConfiguration? WorldConfiguration => State.WorldConfiguration;
    public NativeExamTimerState? ExamTimer => State.ExamTimer;
    public NativeCharacterVitals? CharacterVitals => State.CharacterVitals;
    public NativeCharacterAppearance? CharacterAppearance => State.CharacterAppearance;
    public NativeEventMemory EventMemory => State.EventMemory;
    public IReadOnlyDictionary<int, NativeMemoryValue> NativeVariableValues => State.NativeVariableValues;
    public bool CanStoreEventMemory => true;
    public string? Dialog { get; private set; }
    public SceneKind CurrentScene => State.Scene;
    public MoviePlaybackState? CurrentMoviePlayback => State.MoviePlayback;
    public bool IsMoviePlaying => State.Scene == SceneKind.Movie;
    public bool HasActiveFieldScene => State.Scene == SceneKind.Field || IsMoviePlaying && movieReturnScene == SceneKind.Field;
    // Accepted RequestMovie models51F390->55A530; CompleteMovie models55A5C0 cleanup.
    public bool? NativeMovieClockFlag => IsMoviePlaying;
    public event Action<GameState>? StateChanged;

    private SnapshotPreparationBinding? snapshotPreparation;
    private bool preparingSnapshot;

    /// <summary>Binds the live allocation's snapshot preparation; disposing an older binding cannot remove its replacement.</summary>
    public IDisposable BindSnapshotPreparation(Func<GameState, GameState> prepare)
    {
        ArgumentNullException.ThrowIfNull(prepare);
        SnapshotPreparationBinding binding = new(this, prepare);
        snapshotPreparation = binding;
        return binding;
    }

    /// <summary>Retains the owning allocation's final snapshot before its live resources are released.</summary>
    public void CompleteSnapshotPreparation(IDisposable binding)
    {
        ArgumentNullException.ThrowIfNull(binding);
        if (!ReferenceEquals(snapshotPreparation, binding))
        {
            return;
        }
        try
        {
            State = PrepareSnapshot();
            liveBattle = null;
            AcceptBattleObservation(null);
            liveFieldMemory = null;
        }
        finally
        {
            AbandonSnapshotPreparation(binding);
        }
    }

    /// <summary>Releases a faulted allocation without capturing its invalid working state or changing the last published state.</summary>
    public void AbandonSnapshotPreparation(IDisposable binding)
    {
        ArgumentNullException.ThrowIfNull(binding);
        if (!ReferenceEquals(snapshotPreparation, binding))
        {
            return;
        }
        liveBattle = null;
            AcceptBattleObservation(null);
        liveFieldMemory = null;
        binding.Dispose();
    }

    /// <summary>Materializes live allocation state for persistence without publishing a gameplay change.</summary>
    public GameState PrepareSnapshot()
    {
        if (preparingSnapshot)
        {
            throw new InvalidOperationException("Snapshot preparation cannot recursively prepare another snapshot.");
        }
        preparingSnapshot = true;
        preparedFieldMemory = null;
        try
        {
            GameState snapshot = snapshotPreparation?.Prepare(State) ?? State;
            snapshot = CaptureLiveFieldMemory(snapshot);
            snapshot = CaptureLiveBattle(snapshot);
            // A prepared snapshot belongs to its caller until it is published into State.
            bool currentSnapshots = Nullable.Equals(snapshot.WorldEventState, State.WorldEventState) && Nullable.Equals(snapshot.EventState, State.EventState) && Nullable.Equals(snapshot.DepartingFieldState, State.DepartingFieldState);
            ValidateLiveEventMemoryOwners(snapshot, snapshot.EventMemory, cacheCapturedProjections: currentSnapshots);
            return snapshot;
        }
        finally
        {
            preparedFieldMemory = null;
            preparingSnapshot = false;
        }
    }

    private sealed class SnapshotPreparationBinding(GameSession session, Func<GameState, GameState> prepare) : IDisposable
    {
        public GameState Prepare(GameState state) => prepare(state);

        public void Dispose()
        {
            if (ReferenceEquals(session.snapshotPreparation, this))
            {
                session.snapshotPreparation = null;
            }
        }
    }

    public void StartNewGame()
    {
        NativeBattleRetainedMemory? memory = coldBattleMemory;
        if (memory is null && State.NativeBattleMemory?.EffectMemory is { ExecutionStack: not null } previous)
        {
            memory = NativeBattleRetainedMemory.FromColdProcess();
            memory = memory with { EffectMemory = memory.EffectMemory! with { ExecutionStack = previous.ExecutionStack, HeroCrtStack = previous.HeroCrtStack } };
        }
        StartNewGame(memory);
    }

    public void StartNewGame(NativeBattleRetainedMemory? battleMemory)
    {
        GameState cold = CreateColdProcessState(battleMemory);
        ResetTransientGameplayState();
        Change(cold with { BattleStatistics = NativeBattleStatistics.CreateNewGame(), BattleVariables = NativeBattleVariableState.CreateNewGame(), DiscProcess = NativeDiscProcessState.CreateNewGame(), FieldFade = cold.FieldFade!.ClearSavedForNewGame(), EventRandom = cold.EventRandom!.ClearSavedStateForNewGame(), WorldEntryMemory = NativeWorldEntryMemory.CreateNewGame(), FieldBars = (State.FieldBars ?? cold.FieldBars!).Hide(0).Hide(1), Scene = SceneKind.Field, FieldId = 74, FieldName = "start0", FieldLoadContext = NativeFieldLoadContext.NewGame(), SavedWorld = NativeSavedWorldState.CreateNewGame(), WorldControls = NativeWorldControlState.CreateNewGame(), CardInventory = NativeCardInventory.CreateNewGame(), SeeD = NativeSeeDState.CreateNewGame(), ExamTimer = cold.ExamTimer!.ClearSavedStateForNewGame() }, advancePlaytime: false);
    }

    public void Restore(GameState state)
    {
        ResetTransientGameplayState();
        Change(NormalizeGuardianForceCompatibilityState(state), advancePlaytime: false);
    }

    private void ResetTransientGameplayState()
    {
        battleLoadoutSessionEpoch++;
        capturedEventSceneProjections.Clear();
        liveFieldMemory = null;
        preparedFieldMemory = null;
        liveBattle = null;
        AcceptBattleObservation(null);
        Dialog = null;
        movieReturnScene = SceneKind.Field;
        acceleratingMovie = false;
        originalAchievementStateObserved = false;
        nextOriginalAchievementObservation = DateTime.MinValue;
        originalAchievementActionBranch = Guid.NewGuid().ToString("N");
    }

    public void RequestMovie(int index)
    {
        if (index < 0 || index > 999)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }
        movieReturnScene = State.Scene == SceneKind.Movie ? movieReturnScene : State.Scene;
        Change(StageOriginalMovieAchievement(State with { Scene = SceneKind.Movie, MovieIndex = index, MovieSeconds = 0, MoviePlayback = null }, index));
    }

    public void CompleteMovie()
    {
        CompleteMovie(false);
    }

    public void CompleteMovie(bool skipped)
    {
        skipped |= acceleratingMovie;
        if (State.Scene == SceneKind.Movie)
        {
            MovieCompleting?.Invoke();
            MoviePlaybackState? playback = State.MoviePlayback;
            if (playback is not null)
            {
                // Native5304B0 closes playback without seeking past its actual last decoded frame.
                // Story-safe SkipMovie first executes the remaining decoded callbacks in MovieClock;
                // assigning TerminalFrame here would silently discard intervening script events.
                playback = playback with { IsPlaying = false, Completed = true, Skipped = skipped };
            }
            Change(State with { Scene = movieReturnScene, MovieSeconds = 0, MoviePlayback = playback });
        }
    }

    public void RequestField(int fieldId, int entryPoint)
    {
        GameState candidate = PrepareFieldRequest(fieldId, entryPoint);
        Dialog = null;
        Change(candidate);
    }

    private GameState PrepareFieldRequest(int fieldId, int entryPoint)
    {
        if (fieldId is < 0 or > ushort.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(fieldId));
        }
        if (entryPoint != 0)
        {
            throw new NotSupportedException("Nonzero original field entry points are not implemented. Resume a full recreation checkpoint for an exact state.");
        }
        int? previousFieldId = HasActiveFieldScene ? State.FieldId : null;
        if (previousFieldId is < 0 or > ushort.MaxValue)
        {
            throw new InvalidDataException("The departing field cannot be represented by the native previous-field WORD.");
        }
        string name = fieldId switch { 74 => "start0", 179 => "bghoke_1", 180 => "bghoke_2", 181 => "bghoke_3", 229 => "bgroad_6", 232 => "bgroom_1", _ => $"field_{fieldId}" };
        return State with { Scene = SceneKind.Field, FieldId = fieldId, PreviousFieldId = previousFieldId, FieldLoadContext = NativeFieldLoadContext.FromFieldRequest(fieldId), FieldName = name, EntryPoint = entryPoint, X = 0, Y = 0, EventState = null, DepartingFieldState = null, DialogueDraft = null, FieldArrival = null, WorldArrival = null, World = null, DebugView = null, WorldControls = State.WorldControls?.WithNormalFieldLoad(), VibrationProcess = State.VibrationProcess?.StopForSceneTransition() };
    }

    public void RequestField(FieldTransition transition)
    {
        ArgumentNullException.ThrowIfNull(transition);
        RequestField(transition, transition.DiscJump?.NativeFacingWord ?? checked((ushort)transition.Direction));
    }

    public void RequestField(FieldTransition transition, ushort rawDirection)
    {
        ArgumentNullException.ThrowIfNull(transition);
        if (transition.DiscJump is NativeDiscJumpTransition discJump)
        {
            discJump.Validate(State.DiscProcess?.SavedDisc204 ?? throw new NotSupportedException("DISCJUMP requires its actual disc process owner."));
        }
        NativeFieldRequestPacket packet = (State.FieldRequestPacket ?? new()).WithFieldRequest(transition, rawDirection);
        GameState candidate = PrepareFieldRequest(transition.FieldId, 0) with { X = transition.X, Y = transition.Y, FieldArrival = transition, FieldRequestPacket = packet };
        Dialog = null;
        Change(candidate);
    }

    public void CommitPreparedWorldFieldEntry(GameState expectedDeparture, WorldState finalWorld, FieldTransition transition, FieldResourceIdentity destination, NativeSavedWorldFootReturn receipt, NativeWorldSalaryState salary, Action<GameState> validatePrepared)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        receipt.Validate();
        GameState departure = RequirePreparedWorldFieldDeparture(expectedDeparture, finalWorld, transition, destination, salary, validatePrepared);
        int entity = finalWorld.NativeFootRuntime?.EntityType ?? (finalWorld.NativeChocoboRuntime is not null ? 49 : -1);
        if (entity < 0 || entity != 49 && !NativeWorldEntityTypes.IsSupportedFoot((byte)entity))
        {
            throw new NotSupportedException("Native world-to-field entry requires a known normal foot-world departure and saved/control provenance.");
        }
        if (receipt.LastFieldId != departure.FieldId || receipt.SourceWorldFrame != finalWorld.Frame || receipt.Pose0 != new NativeSavedWorldPose(finalWorld.X, finalWorld.Z, checked((short)finalWorld.NativeHeight), checked((ushort)finalWorld.BodyYaw)) || receipt.CameraYaw96 != finalWorld.CameraYaw || receipt.StoryWord != departure.Variables.GetValueOrDefault(256) || receipt.EntityType105 != entity)
        {
            throw new InvalidOperationException("The prepared foot save no longer matches the current native world departure.");
        }
        CommitPreparedWorldFieldArrival(departure, finalWorld, transition, destination, PrepareGardenParkingForFootReturn(departure.SavedWorld!, finalWorld).WithFootReturn(receipt), salary, validatePrepared);
    }

    public void SetMoviePlayback(MoviePlaybackState playback)
    {
        State = State with { MoviePlayback = playback };
    }

    public void RequestWorld(WorldTransition transition)
    {
        ArgumentNullException.ThrowIfNull(transition);
        Dialog = null;
        Change(State with { Scene = SceneKind.WorldMap, WorldArrival = transition, World = null, FieldArrival = null, DialogueDraft = null, DebugView = null, WorldConfiguration = NativeWorldConfiguration.FromFieldPacket(transition, State.FieldId), FieldRequestPacket = (State.FieldRequestPacket ?? new()).WithWorldRequest(transition).WithConsumedRequest() });
    }

    /// <summary>Commits live world owners. The field action must finish and capture its VM mirror before a standalone save, as with other native owner writes.</summary>
    public void CommitPreparedWorldEntry(WorldTransition transition, WorldState initialState, NativeWorldControlState expectedControls, Action<GameState> validatePrepared, NativeSavedWorldState? preparedSavedWorld = null, NativeEventMemory? preparedEventMemory = null)
    {
        ArgumentNullException.ThrowIfNull(transition);
        ArgumentNullException.ThrowIfNull(initialState);
        ArgumentNullException.ThrowIfNull(expectedControls);
        ArgumentNullException.ThrowIfNull(validatePrepared);
        expectedControls.Validate();
        GameState departure = State;
        if (departure.Scene != SceneKind.Field || departure.WorldControls != expectedControls)
        {
            throw new InvalidOperationException("The prepared world entry no longer matches its normal field departure controls.");
        }
        NativeSavedWorldState? saved = preparedSavedWorld ?? departure.SavedWorld;
        NativeSavedWorldState? expectedSaved = initialState.NativeCarRuntime is null ? departure.SavedWorld : departure.SavedWorld?.WithOrdinaryCarEntry(initialState.NativeCarRuntime.EntityType);
        if (saved != expectedSaved)
        {
            throw new InvalidOperationException("Prepared world saved-vehicle state differs from its native entry writes.");
        }
        NativeEventMemory memory = preparedEventMemory ?? departure.EventMemory;
        NativeWorldAuxiliaryRelocationReceipt? relocation = initialState.NativeGardenRuntime?.AuxiliaryEntry ?? initialState.NativeRagnarokRuntime?.Allocation.AuxiliaryEntry ?? initialState.NativeCarRuntime?.GardenObjects?.AuxiliaryEntry ?? initialState.NativeCarRuntime?.RagnarokObjects?.Allocation.AuxiliaryEntry;
        NativeEventMemory expectedMemory = relocation?.ApplyTo(departure.EventMemory) ?? departure.EventMemory;
        if (!JsonElement.DeepEquals(JsonSerializer.SerializeToElement(memory), JsonSerializer.SerializeToElement(expectedMemory)))
        {
            throw new InvalidOperationException("Prepared world event memory differs from its authenticated native selector consumption.");
        }
        GameState candidate = departure with { Scene = SceneKind.WorldMap, WorldArrival = transition, World = initialState, FieldArrival = null, FieldRequestPacket = (departure.FieldRequestPacket ?? new()).WithWorldRequest(transition).WithConsumedRequest(), DialogueDraft = null, DebugView = null, WorldControls = expectedControls.WithWorldEntryMenuFlag(), SavedWorld = saved, EventMemory = memory, WorldConfiguration = NativeWorldConfiguration.FromFieldPacket(transition, departure.FieldId), VibrationProcess = departure.VibrationProcess is NativeVibrationProcessState queue ? queue.StopForSceneTransition() with { GraphicsSpeed20409F0 = 0 } : null };
        candidate = AdvanceNativePlaytime(candidate);
        Validate(candidate);
        validatePrepared(candidate);
        if (!ReferenceEquals(State, departure))
        {
            throw new InvalidOperationException("The field session changed during prepared world-entry validation.");
        }
        Dialog = null;
        Change(candidate);
    }

    public void SetWorldState(WorldState state)
    {
        State = State with { World = state };
    }

    public void CommitWorldAction(WorldState state, NativeWorldSalaryState salary)
    {
        ArgumentNullException.ThrowIfNull(state);
        GameState departure = State;
        if (departure.Scene != SceneKind.WorldMap || departure.World is null || !ReferenceEquals(departure, salary.Departure))
        {
            throw new InvalidOperationException("A world action requires its current native world session.");
        }
        GameState candidate = salary.ApplyTo(departure with { World = state, SavedWorld = PrepareScriptedWorldSave(departure, state), WorldConfiguration = PrepareScriptedWorldConfiguration(departure, state), ExamTimer = AdvanceWorldTimer(departure, state), WorldProcess = PrepareWorldProcess(departure, state) }, state);
        candidate = RetainLegacyWorldBattleFootReload(departure, candidate);
        candidate = StageOriginalAchievementNativeMutations(candidate, salary.Payments > 0);
        candidate = AdvanceNativePlaytime(candidate);
        Validate(candidate, capturedEventSceneProjections);
        State = candidate;
    }

    private static NativeExamTimerState? AdvanceWorldTimer(GameState departure, WorldState finalWorld)
    {
        int callbacks = checked((int)(finalWorld.Frame - departure.World!.Frame));
        // 53F0F0 calls 4701B0 twice per admitted world callback, even after KILLTIMER hides the display.
        return departure.ExamTimer?.AdvanceCallbacks(NativeTimerCallbackKind.World, callbacks);
    }

    public void SetDepartingWorldState(WorldState? state)
    {
        State = State with { DepartingWorldState = state };
    }

    public void SetWorldControls(NativeWorldControlState controls)
    {
        ArgumentNullException.ThrowIfNull(controls);
        controls.Validate();
        ValidateLiveEventMemoryOwners(State with { WorldControls = controls }, State.EventMemory);
        State = State with { WorldControls = controls };
    }

    public void SetNativeEventOwners(NativeWorldControlState controls, NativeSeeDState? seeD = null, NativeExamTimerState? timer = null, NativeCharacterVitals? characterVitals = null, NativeEconomy? economy = null, NativeGlobalSoundProcess? globalSoundProcess = null, NativeSalaryPresentation? salaryPresentation = null, NativeEventRandomState? eventRandom = null, NativeVibrationProcessState? vibrationProcess = null, NativeFieldFadeState? fieldFade = null, NativeEventMemory? eventMemory = null, NativeInputConfiguration? inputConfiguration = null)
    {
        State = PrepareNativeEventOwners(controls, seeD, timer, characterVitals, economy, globalSoundProcess, salaryPresentation, eventRandom, vibrationProcess, fieldFade, eventMemory, inputConfiguration);
    }

    private GameState PrepareNativeEventOwners(NativeWorldControlState controls, NativeSeeDState? seeD = null, NativeExamTimerState? timer = null, NativeCharacterVitals? characterVitals = null, NativeEconomy? economy = null, NativeGlobalSoundProcess? globalSoundProcess = null, NativeSalaryPresentation? salaryPresentation = null, NativeEventRandomState? eventRandom = null, NativeVibrationProcessState? vibrationProcess = null, NativeFieldFadeState? fieldFade = null, NativeEventMemory? eventMemory = null, NativeInputConfiguration? inputConfiguration = null)
    {
        ArgumentNullException.ThrowIfNull(controls);
        controls.Validate();
        seeD?.Validate();
        timer?.Validate();
        characterVitals?.Validate();
        economy?.Validate();
        globalSoundProcess?.Validate();
        salaryPresentation?.Validate();
        eventRandom?.Validate();
        vibrationProcess?.Validate();
        fieldFade?.Validate();
        inputConfiguration?.Validate();
        NativeEventMemory nextMemory = eventMemory ?? State.EventMemory;
        if (eventRandom is { DrawPoints: null } && State.EventRandom?.DrawPoints is not null)
        {
            throw new InvalidDataException("Atomic native event publication cannot erase the already initialized draw-point bank.");
        }
        if ((eventRandom ?? State.EventRandom)?.DrawPoints is not null)
        {
            ValidateEventRandomAliases(nextMemory);
        }
        if (seeD is not null || State.SeeD is not null)
        {
            ValidateSeeDAliases(nextMemory);
        }
        if (characterVitals is not null || State.CharacterVitals is not null)
        {
            ValidateJunctionPartyBackupAliases(nextMemory);
        }
        NativeCharacterVitals? nextVitals = characterVitals is null ? State.CharacterVitals : characterVitals.DeepCopy();
        NativeEconomy? nextEconomy = economy is null ? State.Economy : economy.DeepCopy();
        if (nextEconomy is not null && nextVitals is not null && nextEconomy.InitOutSha256 != nextVitals.InitOutSha256)
        {
            throw new InvalidDataException("Native economy and character owners have different initialization provenance.");
        }
        GameState candidate = State with { WorldControls = controls, SeeD = seeD ?? State.SeeD, ExamTimer = timer ?? State.ExamTimer, CharacterVitals = nextVitals, SavedBattleFlags = SynchronizeSavedBattleFlags(nextVitals), Economy = nextEconomy, GlobalSoundProcess = globalSoundProcess ?? State.GlobalSoundProcess, SalaryPresentation = salaryPresentation ?? State.SalaryPresentation, EventRandom = eventRandom ?? State.EventRandom, VibrationProcess = vibrationProcess ?? State.VibrationProcess, FieldFade = fieldFade ?? State.FieldFade, EventMemory = nextMemory, InputConfiguration = inputConfiguration ?? State.InputConfiguration };
        candidate = StageOriginalAchievementNativeMutations(candidate);
        candidate = AdvanceNativePlaytime(candidate);
        ValidateLiveEventMemoryOwners(candidate, nextMemory);
        return candidate;
    }

    public void SetExamTimer(NativeExamTimerState timer)
    {
        ArgumentNullException.ThrowIfNull(timer);
        timer.Validate();
        GameState candidate = State.ExamTimer is { } current && current.HasSameSnapshot(timer) ? State : State with { ExamTimer = timer };
        ValidateLiveEventMemoryOwners(candidate, State.EventMemory);
        State = AdvanceNativePlaytime(candidate);
    }

    public void InitializeNewGameCharacterVitals(NativeCharacterVitals vitals)
    {
        if (State.CharacterVitals is not null || State.Scene != SceneKind.Field || State.FieldId != 74 || State.EventState is not null || State.SavedWorld?.Origin.Kind != NativeSavedWorldOriginKind.NativeNewGame)
        {
            throw new NotSupportedException("Character initialization requires the untouched authentic New Game before its first engine transaction.");
        }
        NativeCharacterVitals initialized = MagicModeCoordinator.Preview(vitals, State.GameplayPreferences).Vitals;
        SetCharacterVitals(initialized with { MagicSystem = initialized.MagicSystem with { AttackModes = Enumerable.Repeat(MagicAttackMode.SmartMagic, 8).ToArray() } });
    }

    public void SetCharacterVitals(NativeCharacterVitals vitals)
    {
        SetCharacterVitals(vitals, updateFieldCheckpoints: false);
    }

    public void SetCharacterVitals(NativeCharacterVitals vitals, bool updateFieldCheckpoints)
    {
        vitals = vitals.NormalizeGuardianForceCompatibility().WithoutPartyAbilityJunctions();
        vitals.Validate();
        ValidateLiveEventMemoryOwners(State with { CharacterVitals = vitals }, State.EventMemory);
        if (updateFieldCheckpoints)
        {
            PublishMagicVitals(vitals);
        }
        else
        {
            State = State with { CharacterVitals = vitals.DeepCopy(), SavedBattleFlags = SynchronizeSavedBattleFlags(vitals) };
        }
    }

    public void InitializeNewGameCharacterAppearance(NativeCharacterAppearance appearance)
    {
        if (State.CharacterAppearance is not null || State.Scene != SceneKind.Field || State.FieldId != 74 || State.EventState is not null || State.SavedWorld?.Origin.Kind != NativeSavedWorldOriginKind.NativeNewGame)
        {
            throw new NotSupportedException("Appearance initialization requires the untouched authentic New Game before its first engine transaction.");
        }
        SetCharacterAppearance(appearance);
    }

    public void SetCharacterAppearance(NativeCharacterAppearance appearance)
    {
        ArgumentNullException.ThrowIfNull(appearance);
        appearance.Validate();
        State = State with { CharacterAppearance = appearance with { Records = appearance.Records.ToArray() } };
    }

    public FieldScriptSavedVariable[]? FieldScriptGlobals => State.FieldScriptGlobals;
    public bool CanStoreFieldScriptGlobals => true;

    public void SetFieldScriptGlobals(FieldScriptSavedVariable[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        FieldScriptVariableState.Validate(values);
        State = State with { FieldScriptGlobals = values.ToArray() };
    }

    public void SetEventMemory(NativeEventMemory memory)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ValidateLiveEventMemoryOwners(State, memory);
        State = State with { EventMemory = memory };
    }

    public void SetAudioPresentation(GameplaySaveAudioPresentation? presentation)
    {
        State = State with { AudioPresentation = presentation };
    }

    public void ShowDialog(string text)
    {
        Dialog = text;
    }

    public void DismissDialog()
    {
        Dialog = null;
    }

    public void SetPosition(float x, float y)
    {
        State = State with { X = x, Y = y };
    }

    public void SetMoviePosition(double seconds)
    {
        State = State with { MovieSeconds = Math.Max(0, seconds) };
    }

    public void Save(string path)
    {
        Save(path, compact: false);
    }

    public void Save(string path, bool compact, Action<GameState>? validateContinuation = null, DateTime? savedAtUtc = null)
    {
        SaveCore(path, compact, validateContinuation, savedAtUtc, null, false);
    }

    internal void SaveReportSnapshot(string path, bool compact, DateTimeOffset? savedLocalAt)
    {
        SaveCore(path, compact, null, null, savedLocalAt, true);
    }

    /// <summary>Writes and validates a compact save in an empty, readable, writable and seekable stream owned by the caller.</summary>
    public void SaveCompactSnapshot(Stream stream)
    {
        if (!stream.CanRead || !stream.CanWrite || !stream.CanSeek || stream.Length != 0 || stream.Position != 0)
        {
            throw new ArgumentException("A compact save requires an empty, readable, writable and seekable stream.", nameof(stream));
        }
        SnapshotStorage.Write(stream, CaptureSaveState(), CompactJsonOptions);
        stream.Flush();
        stream.Position = 0;
        _ = LoadCore(stream, null);
        stream.Position = 0;
    }

    /// <summary>Writes the exact current snapshot payload without a compact file header.</summary>
    public void WriteSnapshotPayload(Stream stream) => SnapshotStorage.WritePayload(stream, CaptureSaveState(), CompactJsonOptions);

    private GameState CaptureSaveState()
    {
        return SaveAccountPrivacy.Detach(SnapshotOwnership.Prepare(PrepareSnapshot()));
    }

    private void SaveCore(string path, bool compact, Action<GameState>? validateContinuation, DateTime? savedAtUtc, DateTimeOffset? savedLocalAt, bool preserveSavedLocalAt)
    {
        GameState snapshot = CaptureSaveState();
        string fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        string temporary = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        bool ownsTemporary = false;
        try
        {
            using (FileStream stream = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                ownsTemporary = true;
                if (compact)
                {
                    SnapshotStorage.Write(stream, snapshot, CompactJsonOptions, savedLocalAt, preserveSavedLocalAt);
                }
                else
                {
                    SnapshotStorage.WritePayload(stream, snapshot, SnapshotJsonOptions);
                }
                stream.Flush(true);
            }
            GameState candidate = Load(temporary);
            validateContinuation?.Invoke(candidate);
            if (savedAtUtc is { } timestamp)
            {
                File.SetLastWriteTimeUtc(temporary, timestamp);
            }
            File.Move(temporary, fullPath, true);
        }
        finally
        {
            if (ownsTemporary && File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    public void SetEventState(JsonElement? state)
    {
        GameState candidate = State with { EventState = state?.Clone(), WorldEventState = state is null ? State.WorldEventState : null };
        ValidateLiveEventMemoryOwners(candidate, candidate.EventMemory);
        State = candidate;
    }

    public void SetDepartingFieldState(JsonElement? state)
    {
        GameState candidate = State with { DepartingFieldState = state?.Clone() };
        ValidateLiveEventMemoryOwners(candidate, candidate.EventMemory);
        State = candidate;
    }

    public void SetWorldEventState(JsonElement? state)
    {
        GameState candidate = State with { WorldEventState = state?.Clone() };
        ValidateLiveEventMemoryOwners(candidate, candidate.EventMemory);
        State = candidate;
    }

    public void SetDialogueDraft(DialogueDraft? draft)
    {
        State = State with { DialogueDraft = draft };
    }

    public void SetDebugView(DebugSceneView? view)
    {
        view?.Validate();
        if (view is not null && view.FieldId != State.FieldId)
        {
            throw new InvalidDataException("Debug view belongs to another field.");
        }
        State = State with { DebugView = view };
    }

    /// <summary>Reads declared snapshot metadata with storage integrity checks; restoring gameplay still requires Load.</summary>
    public static T ReadSnapshotProjection<T>(string path) where T : class
    {
        using FileStream stream = File.OpenRead(path);
        return ReadSnapshotProjection<T>(stream);
    }

    public static T ReadSnapshotProjection<T>(Stream stream) where T : class
    {
        return SnapshotStorage.ReadProjection<T>(stream, CompactJsonOptions);
    }

    public static GameState Load(Stream stream)
    {
        return LoadCore(stream, null);
    }

    public static GameState Load(string path)
    {
        return LoadCore(path, null);
    }

    /// <summary>Reads a checkpoint and completes absent historical Limit features from saved owners or the selected initial template when needed.</summary>
    public static GameState Load(string path, Func<NativeLimitProgress> initializeLegacyAngelo)
    {
        ArgumentNullException.ThrowIfNull(initializeLegacyAngelo);
        return LoadCore(path, initializeLegacyAngelo);
    }

    /// <summary>Reads a snapshot stream using the selected initial template for historical Limit features when needed.</summary>
    public static GameState Load(Stream stream, Func<NativeLimitProgress> initializeLegacyAngelo)
    {
        ArgumentNullException.ThrowIfNull(initializeLegacyAngelo);
        return LoadCore(stream, initializeLegacyAngelo);
    }

    private static GameState LoadCore(string path, Func<NativeLimitProgress>? initializeLegacyAngelo)
    {
        using FileStream stream = File.OpenRead(path);
        return LoadCore(stream, initializeLegacyAngelo);
    }

    private static GameState LoadCore(Stream stream, Func<NativeLimitProgress>? initializeLegacyAngelo)
    {
        GameState state = SaveAccountPrivacy.Detach(NormalizeGuardianForceCompatibilityState(SnapshotStorage.Read(stream, CompactJsonOptions, initializeLegacyAngelo)));
        Validate(state);
        JsonElement? currentVm = ReadCurrentFieldCheckpoint(state);
        if (state.WorldControls is not null && currentVm is JsonElement vm && vm.TryGetProperty("WorldControls", out JsonElement savedControls) && savedControls.ValueKind != JsonValueKind.Null)
        {
            NativeWorldControlState controls = savedControls.Deserialize<NativeWorldControlState>(JsonOptions) ?? throw new InvalidDataException("Empty event world-control state.");
            controls.Validate();
            if (controls != state.WorldControls)
            {
                throw new InvalidDataException("Root and event world-control checkpoints disagree.");
            }
        }
        ValidateAllocatedWorldEntityCheckpoint(state, currentVm);
        ValidateCardInventoryCheckpoint(state, currentVm);
        ValidateEconomyCheckpoint(state, currentVm);
        ValidatePresentationProcessCheckpoint(state, currentVm);
        ValidateFieldShakeCheckpoint(state, currentVm);
        ValidateFieldBarsCheckpoint(state, currentVm);
        ValidateEventRandomCheckpoint(state, currentVm);
        ValidateVibrationCheckpoint(state, currentVm);
        ValidateFieldFadeCheckpoint(state, currentVm);
        ValidateShopHistoryCheckpoint(state, currentVm);
        ValidateMenuRandomCheckpoint(state, currentVm);
        ValidateDiscCheckpoint(state, currentVm);
        ValidateMovieSourceCheckpoint(state, currentVm);
        ValidateWeaponRecipesCheckpoint(state, currentVm);
        ValidateWorldEntryMemoryCheckpoint(state, currentVm);
        if (currentVm is JsonElement vitalsVm && vitalsVm.TryGetProperty("CharacterVitals", out JsonElement vitalsJson) && vitalsJson.ValueKind != JsonValueKind.Null)
        {
            NativeCharacterVitals vitals = vitalsJson.Deserialize<NativeCharacterVitals>(JsonOptions) ?? throw new InvalidDataException("Empty event character vitals.");
            vitals.Validate();
            if (state.CharacterVitals is null || !JsonElement.DeepEquals(JsonSerializer.SerializeToElement(state.CharacterVitals), JsonSerializer.SerializeToElement(vitals)))
            {
                throw new InvalidDataException("Root and event character vitals checkpoints disagree.");
            }
        }
        else if (currentVm is not null && state.CharacterVitals is not null)
        {
            throw new InvalidDataException("Root character vitals require matching history in the active event checkpoint.");
        }
        if (currentVm is JsonElement appearanceVm && appearanceVm.TryGetProperty("CharacterAppearance", out JsonElement appearanceJson) && appearanceJson.ValueKind != JsonValueKind.Null)
        {
            NativeCharacterAppearance appearance = appearanceJson.Deserialize<NativeCharacterAppearance>(JsonOptions) ?? throw new InvalidDataException("Empty event character appearance.");
            appearance.Validate();
            if (state.CharacterAppearance is null || !JsonElement.DeepEquals(JsonSerializer.SerializeToElement(state.CharacterAppearance), JsonSerializer.SerializeToElement(appearance)))
            {
                throw new InvalidDataException("Root and event character appearance checkpoints disagree.");
            }
        }
        else if (currentVm is not null && state.CharacterAppearance is not null)
        {
            throw new InvalidDataException("Root character appearance requires matching history in the active event checkpoint.");
        }
        if (currentVm is JsonElement timerVm && timerVm.TryGetProperty("ExamTimer", out JsonElement timerJson) && timerJson.ValueKind != JsonValueKind.Null)
        {
            NativeExamTimerState timer = timerJson.Deserialize<NativeExamTimerState>(JsonOptions) ?? throw new InvalidDataException("Empty event exam timer state.");
            timer.Validate();
            if (state.Scene == SceneKind.WorldMap && state.ExamTimer is NativeExamTimerState sceneTimer && sceneTimer.ClockCalls >= timer.ClockCalls)
            {
                long calls = sceneTimer.ClockCalls - timer.ClockCalls;
                long callbacks = calls / 2;
                if (calls % 2 != 0 || callbacks > (state.World?.Frame ?? 0))
                {
                    throw new InvalidDataException("Frozen field timer has no matching elapsed world callback count.");
                }
                while (callbacks != 0)
                {
                    int batch = (int)Math.Min(callbacks, 30000);
                    timer = timer.AdvanceCallbacks(NativeTimerCallbackKind.World, batch);
                    callbacks -= batch;
                }
            }
            if (state.ExamTimer is null || !JsonElement.DeepEquals(JsonSerializer.SerializeToElement(state.ExamTimer), JsonSerializer.SerializeToElement(timer)))
            {
                throw new InvalidDataException("Root and event exam timer checkpoints disagree.");
            }
        }
        if (currentVm is JsonElement memoryVm)
        {
            if (!memoryVm.TryGetProperty("EventMemory", out JsonElement memoryJson) || memoryJson.ValueKind == JsonValueKind.Null)
            {
                throw new InvalidDataException("Saved VM lacks its required typed event memory; migrate this save explicitly.");
            }
            NativeEventMemory memory = memoryJson.Deserialize<NativeEventMemory>(JsonOptions) ?? throw new InvalidDataException("Empty event memory state.");
            ValidateEventMemoryOwners(state, memory);
            if (!JsonElement.DeepEquals(JsonSerializer.SerializeToElement(state.EventMemory), JsonSerializer.SerializeToElement(memory)))
            {
                throw new InvalidDataException("Root and event native memory checkpoints disagree.");
            }
        }
        ValidateSeeDCheckpoint(state, currentVm);
        ValidateMessageVariableCheckpoint(state, currentVm);
        ValidateInputConfigurationCheckpoint(state, currentVm);
        ValidatePartyMenuOwnersCheckpoint(state, currentVm);
        ValidateFieldRequestPacketCheckpoint(state, state.Scene == SceneKind.WorldMap ? null : state.EventState);
        ValidateBattleFactsCheckpoint(state);
        return ChocoboRewardTransactions.Reconcile(state);
    }

    /// <summary>Reads compact display headers or bounded semantic components; legacy JSON has no header.</summary>
    public static SaveSummary? ReadSummary(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return ReadSummary(stream);
    }

    public static SaveSummary? ReadSummary(Stream stream)
    {
        return GameplaySaveCodec.HasSignature(stream) ? GameplaySaveCodec.ReadSummary(stream) : SnapshotStorage.ReadSummary(stream, CompactJsonOptions);
    }

    private void Change(GameState state, bool advancePlaytime = true)
    {
        if (advancePlaytime)
        {
            state = AdvanceNativePlaytime(state);
        }
        Validate(state);
        PublishValidatedState(state);
    }

    private void PublishValidatedState(GameState state)
    {
        State = state;
        StateChanged?.Invoke(state);
    }

    private static void Validate(GameState state, CapturedEventSceneProjectionCache? savedSceneProjections = null)
    {
        FieldScriptVariableState.Validate(state.FieldScriptGlobals);
        state.OriginalSave?.Validate();
        state.FieldLoadContext?.Validate();
        state.FieldRequestPacket?.Validate();
        if (state.Scene == SceneKind.Field && state.FieldLoadContext is { } loadContext && loadContext.FieldId != state.FieldId)
        {
            throw new InvalidDataException("The saved native field allocation request has a different destination.");
        }
        if (state.GameplayPreferences is null)
        {
            throw new InvalidDataException("Saved gameplay preferences cannot be null.");
        }
        state.GameplayPreferences.Validate();
        state.Ff8Completion?.Validate();
        state.CompletedGame?.Validate();
        state.NewGamePlus?.Validate();
        state.NewGamePlusRewards?.Validate();
        state.ConfiguredGameplayTuning?.Validate();
        if (state.Battle is { } tunedBattle && tunedBattle.Definition.Tuning != state.GameplayPreferences.Tuning)
        {
            throw new InvalidDataException("Saved battle gameplay rules differ from its captured playthrough rules.");
        }
        if (state.Battle is { Definition: { } drawDefinition } && drawDefinition.DrawOncePerSpell != state.GameplayPreferences.DrawOncePerSpell)
        {
            throw new InvalidDataException("Saved battle Draw once per spell option differs from its save preference.");
        }
        if ((state.Battle is not null || state.PendingBattleEncounter is not null) && state.PendingGameplayPreferences is { } pendingDrawPreferences && pendingDrawPreferences.DrawOncePerSpell != state.GameplayPreferences.DrawOncePerSpell)
        {
            throw new InvalidDataException("Saved pending Draw once per spell preference cannot change during a battle.");
        }
        state.PendingGameplayPreferences?.Validate();
        if (state.Battle is { Definition: { } invincibilityDefinition } && invincibilityDefinition.InvincibilityOncePerBattle != state.GameplayPreferences.InvincibilityOncePerBattle)
        {
            throw new InvalidDataException("Battle invincibility rule differs from the saved gameplay preferences.");
        }
        if ((state.Battle is not null || state.PendingBattleEncounter is not null) && state.PendingGameplayPreferences is { } pendingInvincibility && pendingInvincibility.InvincibilityOncePerBattle != state.GameplayPreferences.InvincibilityOncePerBattle)
        {
            throw new InvalidDataException("The invincibility rule cannot change during an active or pending battle.");
        }
        if (state.Battle is { Definition: { } limitDefinition } && limitDefinition.LimitOncePerTurn != state.GameplayPreferences.LimitOncePerTurn)
        {
            throw new InvalidDataException("Battle Limit policy differs from the saved gameplay preference.");
        }
        if ((state.Battle is not null || state.PendingBattleEncounter is not null) && state.PendingGameplayPreferences is { } pendingLimitPreferences && pendingLimitPreferences.LimitOncePerTurn != state.GameplayPreferences.LimitOncePerTurn)
        {
            throw new InvalidDataException("Pending Limit policy cannot change during battle.");
        }
        if (state.Battle is { Definition: { } slotsDefinition } && slotsDefinition.SelphieCardSlots != state.GameplayPreferences.SelphieCardSlots)
        {
            throw new InvalidDataException("Battle Selphie card Slots policy differs from the saved gameplay preference.");
        }
        if ((state.Battle is not null || state.PendingBattleEncounter is not null) && state.PendingGameplayPreferences is { } pendingSlotsPreferences && pendingSlotsPreferences.SelphieCardSlots != state.GameplayPreferences.SelphieCardSlots)
        {
            throw new InvalidDataException("Pending Selphie card Slots policy cannot change during battle.");
        }
        if (state.Battle is { Definition: { } battleDefinition } && battleDefinition.GuardianFormsEnabled != state.GameplayPreferences.GuardianFormsEnabled &&
            !(!battleDefinition.GuardianFormsEnabled && battleDefinition.GuardianFormResources.IsDefaultOrEmpty))
        {
            throw new InvalidDataException("Saved battle GF Transformations option differs from its save preference.");
        }
        if ((state.Battle is not null || state.PendingBattleEncounter is not null) && state.PendingGameplayPreferences is { } pendingPreferences && pendingPreferences.GuardianFormsEnabled != state.GameplayPreferences.GuardianFormsEnabled)
        {
            throw new InvalidDataException("Saved pending GF Transformations preference cannot change during a battle.");
        }
        state.CharacterVitals?.ValidateWithMagicSystemConsistency();
        if (state.CharacterVitals is { } magicVitals && (magicVitals.MagicSystem.SharedMagicStock != state.GameplayPreferences.SharedMagicStock || magicVitals.MagicSystem.InfiniteMagic != state.GameplayPreferences.InfiniteMagic || magicVitals.MagicSystem.UnlimitedMagic != state.GameplayPreferences.Tuning.UnlimitedMagic))
        {
            throw new InvalidDataException("Saved gameplay rules disagree with their magic-system owner.");
        }
        ValidateEntityNames(state);
        ValidateTripleTriadCheckpoint(state);
        ValidateNativePlaytime(state);
        ValidateBattleFactsCheckpoint(state);
        if (state.Battle is not null)
        {
            _ = BattleSession.Restore(state.Battle);
            if (state.Scene is not (SceneKind.Field or SceneKind.WorldMap))
            {
                throw new InvalidDataException("Saved interactive combat requires its field or world-map scene.");
            }
        }
        if (state.PreviousFieldId is < 0 or > ushort.MaxValue)
        {
            throw new InvalidDataException("Invalid native previous-field provenance.");
        }
        state.SavedWorld?.Validate();
        if (state.SavedWorld is not null && (state.Variables.Keys.Any(address => address < 1396 && (long)address + 4 > 1392) || state.NativeVariableValues?.Any(pair => pair.Key < 1396 && (long)pair.Key + pair.Value.Width > 1392) == true))
        {
            throw new InvalidDataException("Saved-world fuel DWORD112 overlaps a separately owned event-memory alias.");
        }
        state.WorldControls?.Validate();
        state.WorldConfiguration?.Validate();
        state.ExamTimer?.Validate();
        state.SeeD?.Validate();
        if (state.SeeD is not null)
        {
            ValidateSeeDAliases(state.EventMemory);
        }
        state.BattleLoadouts?.Validate();
        if (state.CharacterVitals is not null)
        {
            ValidateJunctionPartyBackupAliases(state.EventMemory);
        }
        state.CharacterAppearance?.Validate();
        state.CardInventory?.Validate();
        state.Economy?.Validate();
        state.GlobalSoundProcess?.Validate();
        state.WorldProcess?.Validate();
        ValidateDiscCheckpoint(state, null);
        ValidateMovieSourceCheckpoint(state, null);
        state.SalaryPresentation?.Validate();
        state.FieldShake?.Validate();
        state.FieldBars?.Validate();
        state.EventRandom?.Validate();
        state.VibrationProcess?.Validate();
        state.FieldFade?.Validate();
        state.ShopHistory?.Validate();
        state.MenuRandom?.Validate();
        state.WeaponRecipes?.Validate();
        if (state.EventRandom?.DrawPoints is not null)
        {
            ValidateEventRandomAliases(state.EventMemory);
        }
        state.InputConfiguration?.Validate();
        state.PocketStation?.Validate();
        state.ChocoboWorldJourney?.Validate();
        state.FieldButtonInput?.Validate();
        if (state.Economy is not null)
        {
            ValidateEconomyAliases(state.EventMemory);
            if (state.CharacterVitals is not null && state.Economy.InitOutSha256 != state.CharacterVitals.InitOutSha256)
            {
                throw new InvalidDataException("Native economy and character state have different New Game template identities.");
            }
        }
        if (state.CharacterAppearance is not null && state.CharacterVitals is not null && state.CharacterAppearance.InitOutSha256 != state.CharacterVitals.InitOutSha256)
        {
            throw new InvalidDataException("Native appearance and character vitals have different New Game template identities.");
        }
        ValidateEventMemoryOwners(state, state.EventMemory, NativeEventSceneMemoryOwners.None, savedSceneProjections);
        state.DebugView?.Validate();
        if (state.DebugView is not null && state.DebugView.FieldId != state.FieldId)
        {
            throw new InvalidDataException("Debug view belongs to another field.");
        }
        if (state.EntryPoint != 0)
        {
            throw new NotSupportedException("Nonzero original field entry points are not implemented; use a full recreation checkpoint.");
        }
        if (state.SnapshotSchemaVersion != GameState.CurrentSnapshotSchemaVersion || state.Version != 1 || !Enum.IsDefined(state.Scene) || state.FieldId < 0 || !float.IsFinite(state.X) || !float.IsFinite(state.Y) || !double.IsFinite(state.MovieSeconds) || state.MovieSeconds < 0)
        {
            throw new InvalidDataException("Unsupported or invalid recreation checkpoint.");
        }
        if (state.FieldArrival is FieldTransition arrival && (arrival.FieldId != state.FieldId || !float.IsFinite(arrival.X) || !float.IsFinite(arrival.Y) || arrival.Triangle < 0 || arrival.Direction is < 0 or > 255))
        {
            throw new InvalidDataException("Invalid coordinate field arrival.");
        }
        state.FieldArrival?.DiscJump?.Validate(state.DiscProcess?.SavedDisc204 ?? throw new InvalidDataException("DISCJUMP arrival has no native disc owner."));
        if (state.MoviePlayback is MoviePlaybackState playback && (playback.TerminalFrame < 0 || playback.FrameIndex < 0 || playback.FrameIndex > playback.TerminalFrame || playback.Completed && playback.IsPlaying))
        {
            throw new InvalidDataException("Invalid movie playback clock.");
        }
        if (state.Scene == SceneKind.WorldMap && state.WorldArrival is null)
        {
            throw new InvalidDataException("A world scene requires its original transition packet.");
        }
        if (state.World is WorldState world)
        {
            if (world.NativeChocoboRuntime is { } chocobo && (state.Scene != SceneKind.WorldMap || state.WorldArrival != chocobo.Objects.Allocation.Packet))
            {
                throw new InvalidDataException("Mounted Chocobo state requires its original current world packet.");
            }
            world.EventUi?.Validate();
            ValidateWorldState(world);
            if (world.NativeCarRuntime is { } carGardenBody)
            {
                ValidateCarGardenBody(world, carGardenBody);
            }
            if (world.NativeFootRuntime?.ParkedCar?.Car is { } parkedCarGardenBody)
            {
                ValidateCarGardenBody(world, parkedCarGardenBody);
            }
            if (world.NativeFootRuntime?.Forest is NativeWorldForestState forest && (state.WorldProcess is null || forest.CameraCooldown != state.WorldProcess.CameraCooldown))
            {
                throw new InvalidDataException("Active native foot forest cooldown disagrees with the world process authority.");
            }
            if (world.NativeFootRuntime is { } foot && !HasNativeFootArrivalAuthority(state, world, foot))
            {
                throw new InvalidDataException("Native foot world state disagrees with its original transition entity type.");
            }
            if (world.NativeGardenRuntime is NativeGardenWorldRuntimeState garden)
            {
                if (state.Scene != SceneKind.WorldMap || state.WorldArrival != garden.Allocation.Packet || state.WorldProcess is null)
                {
                    throw new InvalidDataException("Native Garden world state lost its original allocation packet or retained process owner.");
                }
                garden.Validate(state.WorldProcess);
                world.NativeFootRuntime?.GardenDismount?.Validate(garden, state.WorldProcess);
            }
            if (world.NativeRagnarokRuntime is { } ragnarok && (state.Scene != SceneKind.WorldMap || state.WorldArrival != ragnarok.Allocation.Packet || state.WorldProcess is null || (state.WorldProcess.CarCameraFollowSpeed != ragnarok.Motor.CameraFollowSpeed || state.WorldProcess.VehicleManualCameraVelocity != ragnarok.ManualCameraVelocity)))
            {
                throw new InvalidDataException("Ragnarok scene lost its original allocation packet or shared process camera-follow owner.");
            }
            if (world.NativeFootRuntime?.RagnarokDismount is { } ragnarokDismount)
            {
                ragnarokDismount.Validate(world.NativeRagnarokRuntime ?? throw new InvalidDataException("Ragnarok foot lost its actual parked allocation."), state.WorldProcess);
            }
            if (world.NativeCarRuntime is { } car && (state.Scene != SceneKind.WorldMap || !HasNativeCarArrivalAuthority(state, world, car) || state.SavedWorld?.Slot4.ShapeId != car.ShapeId))
            {
                throw new InvalidDataException("Native car world state disagrees with its original transition or active saved vehicle.");
            }
            if (world.NativeCarRuntime is { } carCamera && (state.WorldProcess?.CarCameraFollowSpeed != carCamera.CameraFollowSpeed || state.WorldProcess?.VehicleManualCameraVelocity != carCamera.ManualCameraVelocity))
            {
                throw new InvalidDataException("Native car camera follow speed differs from its retained process WORD204DAE4.");
            }
            if (world.NativeTrainRuntime is NativeTrainWorldRuntimeState train && (state.Scene != SceneKind.WorldMap || state.WorldArrival != train.Packet || state.SavedWorld is null || train.Load != NativeTrainWorldLoadReceipt.Create(state.SavedWorld, state.DepartingWorldState, train.Load.Allocation)))
            {
                throw new InvalidDataException("Native train ride lost its actual packet or saved-world load authority.");
            }
            if (world.NativeScriptedRuntime is NativeScriptedWorldRuntimeState scripted && (state.Scene != SceneKind.WorldMap || state.WorldArrival != scripted.Path.Packet || scripted.Return is null && (state.SavedWorld is null || scripted.Load != NativeScriptedWorldLoadReceipt.Create(state.SavedWorld, state.DepartingWorldState, scripted.Load.FootRecord0)) || scripted.Return is not null && (state.SavedWorld?.ScriptedReturn != scripted.Return || scripted.Return.LastFieldId != state.FieldId || scripted.Return.StoryWord != state.Variables.GetValueOrDefault(256))))
            {
                throw new InvalidDataException("Native scripted world state disagrees with its original packet or retained world/object record.");
            }
        }
        if (state.DepartingWorldState is WorldState departingWorld)
        {
            ValidateWorldState(departingWorld, state.PendingScriptedWorldEndpoint is not null);
        }
    }

    private static bool HasNativeFootArrivalAuthority(GameState state, WorldState world, NativeFootWorldRuntimeState foot)
    {
        if (state.Scene != SceneKind.WorldMap || state.WorldArrival is not { } arrival)
        {
            return false;
        }
        bool battleFootReload = foot.Rule == NativeFootWorldRuntimeState.BattleReloadRule && ValidateWorldBattleFootReload(state, world, foot);
        if (foot.StationTrains is { } station)
        {
            return arrival == station.Packet && state.SavedWorld is not null &&
                station.Load == NativeTrainWorldLoadReceipt.Create(foot.StationTrainEntrySavedWorld ?? throw new NotSupportedException("Station foot requires its retained train-entry saved owner."), state.DepartingWorldState, station.Load.Allocation);
        }
        byte entryEntity = unchecked((byte)arrival.Mode);
        if (battleFootReload || entryEntity == foot.EntityType)
        {
            return true;
        }
        if (foot.ParkedCar is { } parkedCar && (entryEntity == parkedCar.Car.EntityType ||
            parkedCar.Car.Boarding is { } carBoarding && carBoarding.OriginalPacket == arrival && carBoarding.SourceWorldFrame <= world.Frame))
        {
            return true;
        }

        // Mode 2 uses the mode 3 save to allocate foot and parked vehicles while retaining the field's original packet.
        // A later dismount replaces the foot runtime, but the vehicle allocation still owns that reload.
        return foot.Rule switch
        {
            NativeFootWorldRuntimeState.GardenDismountRule when foot.GardenDismount is not null && world.NativeGardenRuntime?.Allocation is { } garden =>
                garden.Packet == arrival && (garden.ControlledEntityType is 48 or 49 || garden.BattleReload?.EntityType105 == foot.EntityType),
            NativeFootWorldRuntimeState.ChocoboDismountRule when world.NativeGardenRuntime?.Allocation is { } chocobo =>
                chocobo.Packet == arrival && chocobo.ControlledEntityType == 49,
            NativeFootWorldRuntimeState.RagnarokDismountRule when foot.RagnarokDismount is not null && world.NativeRagnarokRuntime?.Allocation is { } ragnarok =>
                ragnarok.Packet == arrival && (ragnarok.ControlledEntityType is 49 or 50 || ragnarok.BattleReload?.EntityType105 == foot.EntityType),
            _ => false
        };
    }

    private static void ValidateWorldState(WorldState world, bool pendingScriptedEndpoint = false)
    {
        world.DrawPoint?.Validate(world);
        world.NativeFootRuntime?.Validate();
        world.NativeCarRuntime?.Validate();
        if (world.NativeFootRuntime?.ParkedCar is { } parkedCar && parkedCar.DismountFrame > world.Frame)
        {
            throw new InvalidDataException("Parked car dismount cannot follow the current world frame.");
        }
        world.NativeScriptedRuntime?.Validate();
        world.NativeTrainRuntime?.Validate();
        world.NativeGardenRuntime?.Validate();
        world.NativeRagnarokRuntime?.RequireSceneState();
        world.ChocoboDismount?.Validate(world);
        if (world.NativeFootRuntime?.ChocoboDismountStartFrame is long dismountFrame &&
            (world.NativeGardenRuntime?.Allocation.ControlledEntityType != 49 || world.NativeFootRuntime.EntityType != world.NativeGardenRuntime.Allocation.RiderEntityType || world.Frame - dismountFrame < NativeChocoboDismountState.CallbackCount - 1))
        {
            throw new InvalidDataException("Native foot lost the completed Chocobo transfer or its original allocation.");
        }
        if (world.NativeChocoboRuntime is { } chocobo)
        {
            if (world.NativeFootRuntime is not null || world.NativeCarRuntime is not null || world.NativeGardenRuntime is not null || world.NativeRagnarokRuntime is not null || world.NativeTrainRuntime is not null || world.NativeScriptedRuntime is not null)
            {
                throw new InvalidDataException("Mounted Chocobo requires sole control of the world body.");
            }
            chocobo.Validate(world);
        }
        if (world.NativeRagnarokRuntime is { } ragnarokWorld)
        {
            NativeFootWorldRuntimeState? foot = world.NativeFootRuntime;
            NativeRagnarokWorldAllocation allocation = ragnarokWorld.Allocation;
            if (foot is not null && (foot.MapDisplayMode != ragnarokWorld.MapDisplayMode || foot.EntityType != allocation.FootEntityType))
            {
                throw new InvalidDataException("Parked Ragnarok requires the allocated rider and shared world map display mode.");
            }
            bool ordinaryParkedReload = foot?.Rule is NativeFootWorldRuntimeState.FirstLoadRule or NativeFootWorldRuntimeState.SavedReloadRule && allocation.BattleReload is null && unchecked((byte)allocation.Packet.Mode) == allocation.FootEntityType;
            bool battleParkedReload = foot is { Rule: NativeFootWorldRuntimeState.BattleReloadRule } && allocation.BattleReload is { WorldMode: 3 } battleReload && foot.ReloadSourceWorldFrame == battleReload.SourceWorldFrame && foot.EntityType == battleReload.EntityType105 && (foot.BattleReload is { } resident ? resident == battleReload : foot.AnimationVariant == battleReload.AnimationVariant108);
            bool parkedReload = (ordinaryParkedReload || battleParkedReload) && allocation.ControlledEntityType == allocation.FootEntityType && allocation.ParkedRagnarokPose2 is not null;
            if (world.NativeFootRuntime is not null && world.NativeFootRuntime.RagnarokDismount is null && !parkedReload || world.NativeCarRuntime is not null || world.NativeGardenRuntime is not null || world.NativeTrainRuntime is not null || world.NativeScriptedRuntime is not null || world.GroundType is null)
            {
                throw new InvalidDataException("Ragnarok requires its sole current physical allocation and accepted ground owner.");
            }
            NativeRagnarokWorldObject controlled = ragnarokWorld.Objects[world.NativeFootRuntime is null ? ragnarokWorld.Allocation.RagnarokIndex : 0];
            if (controlled.Position != new NativeWorldPathPosition(world.X, world.NativeHeight, -world.Z) || ((controlled.Yaw % 4096 + 4096) % 4096) != world.BodyYaw || world.NativeFootRuntime is null && ragnarokWorld.Motor.CameraYaw != world.CameraYaw)
            {
                throw new InvalidDataException("Ragnarok world globals disagree with its current native object or motor yaw owners.");
            }
        }
        if ((world.NativeCarRuntime is not null ? 1 : 0) + (world.NativeFootRuntime is not null ? 1 : 0) + (world.NativeScriptedRuntime is not null ? 1 : 0) + (world.NativeTrainRuntime is not null ? 1 : 0) > 1)
        {
            throw new InvalidDataException("A world scene cannot simultaneously own foot, car and scripted runtime authority.");
        }
        if (world.NativeGardenRuntime is NativeGardenWorldRuntimeState garden)
        {
            if (world.NativeCarRuntime is not null || world.NativeScriptedRuntime is not null || world.NativeTrainRuntime is not null || world.GroundType is null || garden.ProjectionCamera is null)
            {
                throw new InvalidDataException("Native Garden state requires its sole allocation, selected ground and actual projection camera.");
            }
            NativeWorldPathPosition body = new(world.X, world.NativeHeight, -world.Z);
            NativeGardenWorldObject controlled = garden.Objects[world.NativeFootRuntime is null ? garden.Allocation.Garden64Index : garden.Allocation.FootObjectIndex];
            if (controlled.Position != body || ((controlled.RotationY % 4096 + 4096) % 4096) != world.BodyYaw)
            {
                throw new InvalidDataException("World globals disagree with their actual controlled Garden-allocation body.");
            }
            if (world.NativeFootRuntime is NativeFootWorldRuntimeState gardenFoot)
            {
                gardenFoot.RequireNativeGroundState();
                gardenFoot.GardenDismount?.Validate(garden);
                if (gardenFoot.StationTrains is not null || gardenFoot.NormalObjects is not null || gardenFoot.GardenDismount?.Transfer.LastLoweringFrame > world.Frame || gardenFoot.GroundYaw != garden.GroundYaw || gardenFoot.AnimationVariant != garden.AnimationVariant || gardenFoot.MapDisplayMode != garden.MapDisplayMode || gardenFoot.CameraOffsetY != garden.ProjectionCamera.OffsetY || gardenFoot.CameraOffsetZ != garden.ProjectionCamera.OffsetZ || !NativeWorldGroundCacheState.ContentEquals(gardenFoot.GroundCache, garden.GroundCache) || !NativeWorldForestState.ContentEquals(gardenFoot.Forest, garden.Forest))
                {
                    throw new InvalidDataException("Parked Garden and controlled foot state disagree on their shared physical ground, forest or camera owners.");
                }
            }
            else if (garden.Transfer is null)
            {
                NativeGardenWorldObject footObject = garden.Objects[garden.Allocation.FootObjectIndex];
                NativeGardenWorldObject pairedObject = garden.Objects[garden.Allocation.Garden65Index];
                if (footObject.Position != body || pairedObject.Position != body || ((footObject.RotationY % 4096 + 4096) % 4096) != world.BodyYaw || ((pairedObject.RotationY % 4096 + 4096) % 4096) != world.BodyYaw)
                {
                    throw new InvalidDataException("Ordinary controlled Garden lost548300's shared foot/shape64/shape65 pose publication.");
                }
            }
            else if (garden.Transfer.Counter == 31)
            {
                throw new InvalidDataException("Completed Garden lowering must publish its destination foot runtime in the same callback.");
            }
        }
        else if (world.NativeFootRuntime?.GardenDismount is not null)
        {
            throw new InvalidDataException("Native Garden dismount foot state lost its actual parked Garden allocation.");
        }
        if (world.NativeTrainRuntime is NativeTrainWorldRuntimeState train && world != train.ToWorldState(world))
        {
            throw new InvalidDataException("Native train globals disagree with their sole physical body and rail callback authority.");
        }
        if (world.NativeScriptedRuntime is NativeScriptedWorldRuntimeState scripted && (world.Frame != scripted.Path.Callback || world.X != scripted.Path.EntityPosition.X || world.Z != unchecked(-scripted.Path.EntityPosition.Z) || world.NativeHeight != scripted.Path.EntityPosition.Y || world.BodyYaw != scripted.Load.RetainedBodyYaw || world.CameraYaw != NativeSavedWorldScriptedReturn.CameraYaw(scripted.Path.Camera)))
        {
            throw new InvalidDataException("World scripted projection globals disagree with their executed native callback.");
        }
        // The dormant scripted camera retains the original full WORD pending resource hydration.
        int cameraYawRange = pendingScriptedEndpoint || world.NativeScriptedRuntime is not null ? ushort.MaxValue + 1 : 4096;
        if (world.Frame < 0 || world.X is < -131072 or >= 131072 || world.Z is < -98304 or >= 98304 || world.NativeHeight is < short.MinValue or > short.MaxValue || world.BodyYaw is < 0 or >= 4096 || world.NativeTrainRuntime is null && (uint)world.CameraYaw >= cameraYawRange || world.AnimationId < 0 || world.AnimationCounter < 0)
        {
            throw new InvalidDataException("Invalid world checkpoint.");
        }
    }
}
