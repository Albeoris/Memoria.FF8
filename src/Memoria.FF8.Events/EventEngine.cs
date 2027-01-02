using System.Numerics;
using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Events;

/// <summary>A cooperative field VM; it never executes Albeoris's placeholder actor runtime.</summary>
public sealed partial class EventEngine
{
    private readonly IEventServices services;
    private readonly List<ActorState> actors = [];
    private readonly List<Fiber> fibers = [];
    private readonly Dictionary<Fiber, HashSet<int>> inputPollingFibers = [];
    private bool inputPollingObserved;
    // Native529FF0 visits its eight fixed channels in ascending order. Keep
    // host presentation, receipts and checkpoints independent of removed slots.
    private readonly SortedDictionary<int, DialogueState> dialogues = [];
    private readonly Dictionary<int, int> backgroundStates = [];
    private readonly Dictionary<int, BackgroundAnimation> backgroundAnimations = [];
    private IReadOnlyList<string> messages = [];
    private JsmProgram? program;
    private double accumulatedSeconds;
    private int preparedMovie = -1;
    private int generation;
    private long sequence;
    private bool defaultsStarted;
    private bool transitionRequested;
    private int backgroundFps = 8;
    private int nameEntity;

    public EventEngine(IEventServices services, NativeEventMemory? initialMemory = null)
    {
        this.services = services ?? throw new ArgumentNullException(nameof(services));
        AudioCommandExecuted += TrackGameplayLoopSounds;
        if (initialMemory is not null)
        {
            SetEventMemory(initialMemory);
        }
        if (services is GameSession session)
        {
            session.BindEventMemorySceneOwners(() => SceneMemoryOwners(Scene));
            session.MovieCompleting += CompleteNativeMovieActors;
        }
    }

    public const int SimulationFps = 30;
    public int FieldId { get; private set; }
    public bool HasFieldProgram => program is not null;
    public long Frame { get; private set; }
    public EventFaultContext? LatestFaultContext { get; private set; }
    public bool FieldCallbackInterrupted { get; private set; }
    private bool userControlEnabled = true;
    private bool userControlSequenceDisabled;
    public bool IsUserControlEnabled
    {
        get => Scene.NativeTutorial is null && Scene.NativeMenuTutorial is null && partyMenu is null && userControlEnabled && (NativeRuntimeProfile is not { IsVerified: true } || defaultsStarted);
        private set => userControlEnabled = value;
    }
    public bool NativeDebugRequested => services.NativeFieldDebugRequested;
    public bool IsDialogueOpen => dialogues.Count != 0;
    public bool IsDialogueBlocking => Scene.NativeDialogueFocus is not null ? CurrentDialogue?.CanConfirm == true : dialogues.Values.Any(dialogue => dialogue.CanConfirm);
    // Native4767B0 forwards held directional input to4789A0 independently of
    // plain-text window masks. Choices/naming retain their host input ownership.
    public bool IsMovementBlockedByDialogue => dialogues.Values.Any(dialogue => dialogue.FirstChoice is not null || dialogue.IsNamePrompt);
    private long dialogueOccurrenceSequence;
    private readonly Dictionary<int, long> dialogueOccurrences = [];
    public long DialogueOccurrenceId(int channel) => dialogueOccurrences.GetValueOrDefault(channel);

    public IReadOnlyCollection<DialogueState> Dialogues => dialogues.Values.Select(ExpandMessageVariables).ToArray();
    public bool HasConfirmableAutomaticDialogue => dialogues.Values.Any(dialogue => dialogue.CanConfirm && dialogue.FirstChoice is null && !dialogue.IsNamePrompt);
    public bool CanConfirmDialogue => Scene.NativeDialogueFocus is not null ? CurrentDialogue is { CanConfirm: true, FirstChoice: null, IsNamePrompt: false } : dialogues.Values.Any(dialogue => dialogue.CanConfirm && dialogue.FirstChoice is null && !dialogue.IsNamePrompt);
    public int? PendingNameSubject => CurrentDialogue?.IsNamePrompt == true ? nameEntity : null;
    public string? PendingNameDefault => CurrentDialogue?.IsNamePrompt == true ? NativeCharacterName(nameEntity) : null;
    private DialogueState? currentDialogue;
    public DialogueState? CurrentDialogue
    {
        get => currentDialogue is null ? null : ExpandMessageVariables(currentDialogue);
        private set => currentDialogue = value;
    }
    public IReadOnlyList<ActorState> Actors => actors;
    // Host pacing follows executed input owners, including their pending repeat delays.
    // Before the first callback, conservatively keep candidate interfaces at real time.
    public bool IsScriptedInterface => !IsUserControlEnabled && program is not null &&
        (inputPollingObserved
            ? inputPollingFibers.Keys.Any(CanContinueInputPolling)
            : !actors.Any(actor => actor.Active && actor.Visible && actor.RenderModelId >= 0)
                ? program.Operations.Any(operation => JsmProgram.IsInputQuery(operation.Opcode))
                : fibers.Any(CanContinueInputPolling));

    private bool CanContinueInputPolling(Fiber fiber)
    {
        // A one-time trigger can hand off to a cutscene and wait there with control disabled.
        // A polling loop still owns its repeat delays when it can return to a query.
        return !fiber.Complete && fiber.WaitReason != WaitReason.NativeHalt &&
            (program!.CanReachInputQuery(fiber.Position) || fiber.NativeGlobalJumps.Any(frame => program.CanReachInputQuery(frame.ReturnOperation)));
    }

    public IReadOnlyDictionary<int, int> BackgroundStates => backgroundStates;
    public SceneEventState Scene { get; private set; } = new();
    public Func<int, int, int>? AnimationFrameCount { get; set; }
    public NativeFieldRuntimeProfile? NativeRuntimeProfile { get; private set; }
    public event Action<ScriptCommand>? CommandExecuted;

    private void LoadFieldCore(int fieldId, byte[] jsm, IReadOnlyList<string> fieldMessages, FieldTransition? arrival = null, int? previousFieldId = null, NativeFieldRuntimeProfile? nativeRuntimeProfile = null, System.Text.Json.JsonElement? worldEntityAllocationContext = null, ushort? inheritedPlaceId = null, bool restoringCheckpoint = false, byte? fieldLoadReason = null, PreparedFieldRestore? preparedRestore = null, FieldScriptBindingTable? scriptBindings = null, IReadOnlyList<Memoria.FF8.Platform.FieldScriptActorBinding>? scriptActors = null)
    {
        if (program is not null && !restoringCheckpoint)
        {
            StopNativeSpuAtFieldDeparture();
        }
        if (nativeRuntimeProfile is not null && !nativeRuntimeProfile.IsVerified)
        {
            throw new NotSupportedException("Native field loading requires a verified runtime profile.");
        }
        if (arrival is not null && (arrival.FieldId != fieldId || !float.IsFinite(arrival.X) || !float.IsFinite(arrival.Y) || arrival.Triangle < 0 || arrival.Direction is < 0 or > 255))
        {
            throw new ArgumentException("Coordinate arrival must match the loaded field and contain a valid native spawn.", nameof(arrival));
        }
        if (restoringCheckpoint && fieldLoadReason is not null)
        {
            throw new InvalidOperationException("A frozen allocation cannot publish a new native field-entry reason.");
        }
        ValidateFieldLoadReasonLoad(fieldLoadReason);
        ValidatePreviousFieldLoad(previousFieldId);
        ValidatePreviousWorldEntityLoad(fieldId, jsm, worldEntityAllocationContext, preparedRestore);
        ValidateNativeMusicFieldLoad(nativeRuntimeProfile);
        NativeEventMemory? battleCounterMirrors = PrepareNativeBattleCounterMirrors(nativeRuntimeProfile, restoringCheckpoint);
        JsmProgram next = JsmProgram.Read(jsm, scriptActors?.Count ?? 0);
        string nextHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(jsm));
        string? nextBindingHash = ValidateFieldScriptBindings(next, nextHash, scriptBindings, scriptActors);
        if (!restoringCheckpoint && program is not null)
        {
            StopDepartingFieldSounds();
            if (services.VibrationProcess is { } vibration)
            {
                services.SetVibrationProcess(vibration.StopForSceneTransition());
            }
        }
        if (!restoringCheckpoint)
        {
            if (nativeRuntimeProfile is { IsVerified: true } && services.FieldFade is NativeFieldFadeState fieldFade)
            {
                services.SetFieldFade(fieldFade.ResetPhysicalForLoader().InitializeFreshActors());
            }
            ResetNativeShakeForLoad(nativeRuntimeProfile);
            InitializeNewGameMusic(nativeRuntimeProfile, fieldId);
        }
        if (!restoringCheckpoint && program is null && fieldId == 74 && services is not GameSession { State.FieldLoadContext.Origin: NativeFieldLoadOrigin.OriginalSave or NativeFieldLoadOrigin.GameplaySave or NativeFieldLoadOrigin.GameplayContinuation })
        {
            // Native New Game entry 0x470560 seeds field party bytes 00 FF FF before start0 init SETPC.
            Scene.Party.Clear();
            Scene.Party.AddRange([0, 255, 255]);
        }
        bool coldNativeCamera = program is null && fieldId == 74 && nativeRuntimeProfile is { IsVerified: true } && services is GameSession cameraSession && cameraSession.State.Scene == SceneKind.Field && cameraSession.State.FieldId == 74 && cameraSession.State.EventState is null && cameraSession.State.SavedWorld?.Origin.Kind == NativeSavedWorldOriginKind.NativeNewGame;
        generation++;
        FieldId = fieldId;
        Frame = 0;
        accumulatedSeconds = 0;
        program = next;
        pendingArrival = arrival;
        LastFault = null;
        LatestFaultContext = null;
        FieldCallbackInterrupted = false;
        axisStart = InitInputAxisDirection;
        axisTarget = InitInputAxisDirection;
        axisDuration = 0;
        axisElapsed = 0;
        InputAxisDirection = InitInputAxisDirection;
        inputAxisCameraIndex = 0;
        partyMenu = null;
        programHash = nextHash;
        fieldScriptBindings = scriptBindings;
        fieldScriptBindingsSha256 = nextBindingHash;
        fieldScriptLocals = null;
        NativeRuntimeProfile = nativeRuntimeProfile;
        messages = fieldMessages ?? throw new ArgumentNullException(nameof(fieldMessages));
        actors.Clear();
        partyJoin = null;
        partySplit = null;
        preparedGlobalSounds.Clear();
        preparedWorldTransitions.Clear();
        preparedDiscMounts.Clear();
        fibers.Clear();
        inputPollingFibers.Clear();
        inputPollingObserved = false;
        InfGateways = [];
        InfAreaTriggers = [];
        dialogues.Clear();
        backgroundStates.Clear();
        backgroundAnimations.Clear();
        CurrentDialogue = null;
        if (!restoringCheckpoint)
        {
            services.DismissDialog();
        }
        defaultsStarted = false;
        transitionRequested = false;
        IsUserControlEnabled = true;
        userControlSequenceDisabled = false;
        preparedMovie = -1;
        movieProgressExpected = false;
        CurrentMoviePlayback = null;
        // Native field initialization clears the 256 temporary bytes at variable offset 0x400.
        if (!restoringCheckpoint)
        {
            NativeEventMemory loadedMemory = (battleCounterMirrors ?? EventMemory).Clear(1024, 1280);
            if (NativeRuntimeProfile is { IsVerified: true })
            {
                loadedMemory = loadedMemory.Write(211, 1, NativeScalarValue.Exact(0));
            }
            if (coldNativeCamera)
            {
                // New Game 52CA90 clears the 248-byte bank before any field initialization script can consume B88.
                loadedMemory = loadedMemory.Write(88, 1, NativeScalarValue.Exact(0));
            }
            SetEventMemory(loadedMemory);
        }
        SceneEventState previousScene = Scene;
        Scene = new SceneEventState { AudioLoadEpoch = checked(previousScene.AudioLoadEpoch + 1), LoadedMusic = previousScene.LoadedMusic, MusicPlaying = previousScene.MusicPlaying, MusicVolume = previousScene.MusicVolume, PartyPower = previousScene.PartyPower, PlaceId = inheritedPlaceId ?? previousScene.PlaceId };
        Scene.NativeFieldInitialization = nativeRuntimeProfile is { IsVerified: true } ? new NativeFieldInitializationProof(1, nativeRuntimeProfile.ExecutableHash, fieldId, programHash, nativeRuntimeProfile.FieldClock, NativeFieldInitializationStage.Allocated, services.ExamTimer?.ClockCalls) : null;
        //52B4F0 resets modes/settings, but retains current WORD8/10. Only
        //the executable's zero-filled process tail supplies the cold pair.
        Scene.NativeLayerZeroScrollCurrent = coldNativeCamera ? new NativeLayerZeroScrollCurrent(1, 0, 0) : previousScene.NativeLayerZeroScrollCurrent;
        Scene.NativeBackgroundScrollCurrents = coldNativeCamera ? Enumerable.Range(1, 7).ToDictionary(layer => layer, _ => new NativeBackgroundScrollCurrent(1, 0, 0)) : CaptureNativeBackgroundScrollCurrents(previousScene, false);
        InitializeNativeBackgroundScrollSettings();
        Scene.FieldCallbackClock = new NativeFieldCallbackClock(1, 0, 0, 0, 0, InitializationTransactions: 0);
        Scene.NativeSalaryMovementUnits = nativeRuntimeProfile is { IsVerified: true } ? (byte)0 : null;
        Scene.NativeLadderSpeed490E = nativeRuntimeProfile is { IsVerified: true } ? nativeRuntimeProfile.AllocatedLadderSpeed : null;
        //471F70 normal load kinds0..2 reset BYTE1CE4907; menu resumes retain this scene in place.
        Scene.NativeMovieMask = nativeRuntimeProfile is { IsVerified: true } ? new NativeMovieMaskState(1, 1, null) : null;
        pendingNativePlayerInput = null;
        Scene.SoundVolumeTransition = previousScene.SoundVolumeTransition;
        Scene.GameplayLoopSounds = previousScene.GameplayLoopSounds;
        Scene.SoundVolume = previousScene.SoundVolume;
        Scene.SoundPosition = previousScene.SoundPosition;
        Scene.AllSoundPosition = previousScene.AllSoundPosition;
        Scene.NativeFieldSoundStopMask = 0xFFFFFF;
        Scene.NativeDialogueFocus = nativeRuntimeProfile is { IsVerified: true } ? byte.MaxValue : previousScene.NativeDialogueFocus;
        Scene.NativeAskPreviousFocus = previousScene.NativeAskPreviousFocus;
        Scene.NativeAaskPreviousFocus = previousScene.NativeAaskPreviousFocus;
        Scene.VibrationRequest = previousScene.VibrationRequest;
        Scene.AllSoundVolumeTransition = previousScene.AllSoundVolumeTransition;
        Scene.AllSoundVolume = previousScene.AllSoundVolume;
        CopyNativeMediaHistory(previousScene);
        if (!restoringCheckpoint)
        {
            BindNativeFieldSoundWord();
        }
        InitializeNativeFieldParticles(previousScene, coldNativeCamera);
        CopyNativeMusicLoad(previousScene, nativeRuntimeProfile, restoringCheckpoint);
        InitializePreviousField(previousFieldId);
        InitializeFieldLoadReason(fieldLoadReason);
        InitializePreviousWorldEntity();
        // Native52BC00 clears B240/241 before normal init; B242 persists globally.
        Scene.DrawPointFieldStateVersion = fieldId >= 72 ? 1 : 0;
        Scene.DrawPointIndex = previousScene.DrawPointIndex;
        //52BC00 clears dispatch bytes, not physical WORD1CDBFEA.
        Scene.NativeDrawPointDisplayMask = previousScene.NativeDrawPointDisplayMask;
        InitializeNativeDrawPointParticles(previousScene, coldNativeCamera);
        Scene.SoundInitialization = previousScene.SoundInitialization;
        Scene.SoundStop = previousScene.SoundStop;
        Scene.SoundMusicVolume197 = previousScene.SoundMusicVolume197;
        Scene.SoundMusicVolume198 = previousScene.SoundMusicVolume198;
        Scene.MusicChannel108 = previousScene.MusicChannel108;
        Scene.MusicVolumeRequest = previousScene.MusicVolumeRequest;
        Scene.MusicChannel112 = previousScene.MusicChannel112;
        Scene.MusicStop = previousScene.MusicStop;
        Scene.Party.Clear();
        Scene.Party.AddRange(previousScene.Party);
        // Fresh native 52BC00 clears B194..196 before initialization scripts.
        // These bytes are indices into the new field's compact actor table.
        Scene.PartyBindingMemory = !restoringCheckpoint && NativeRuntimeProfile is { IsVerified: true } && previousScene.PartyBindingMemory is not null
            ? new NativePartyBindingMemory(1, byte.MaxValue, byte.MaxValue, byte.MaxValue)
            : previousScene.PartyBindingMemory;
        Scene.UnlockedTutorials.UnionWith(previousScene.UnlockedTutorials);
        Scene.MinimalMenuCompletions.AddRange(previousScene.MinimalMenuCompletions);
        Scene.NativeBattleCompletions = previousScene.NativeBattleCompletions is null ? null : [.. previousScene.NativeBattleCompletions];
        Scene.NativeBattleWaits = Scene.NativeBattleCompletions is null ? null : [];
        Scene.NativeBattleResult = previousScene.NativeBattleResult;
        Scene.GameplayBattleResultOrigin = previousScene.GameplayBattleResultOrigin;
        Scene.NativeAbandonedBattleOutcome = previousScene.NativeAbandonedBattleOutcome;
        Scene.NativeWorldBattleOutcome = previousScene.NativeWorldBattleOutcome;
        Scene.NativeRandomFieldBattle = previousScene.NativeRandomFieldBattle;
        Scene.NativeMenuBattle = previousScene.NativeMenuBattle;
        CopyNativeBattleMode(previousScene);
        if (coldNativeCamera && !restoringCheckpoint)
        {
            //470560 calls52CA90(1): clear248 event bytes, then copy WORD182 to active battle flags.
            AppendBattleFlagWrite(NativeBattleFlagWriter.NewGame, null, null, 0, 0);
            if (services.ExamTimer is NativeExamTimerState timer)
            {
                services.SetExamTimer(ProjectBattleModeTimer(timer));
            }
        }
        Scene.GlobalSoundRequests.AddRange(previousScene.GlobalSoundRequests);

        Scene.FieldLoadFirstRecordZero = previousScene.NativePartyTraceVersion == 1 ? previousScene.PartyTrace?.FirstTrail[0] : HasNativeUnboundFieldLoad(previousScene) ? previousScene.FieldLoadFirstRecordZero : null;
        Scene.FieldLoadSecondRecordZero = previousScene.NativePartyTraceVersion == 1 ? previousScene.PartyTrace?.SecondTrail[0] : HasNativeUnboundFieldLoad(previousScene) ? previousScene.FieldLoadSecondRecordZero : null;
        foreach ((int id, string name) in previousScene.Names)
        {
            Scene.Names.Add(id, name);
        }
        foreach (EventObject obj in next.Objects)
        {
            // Original471010 selects clock20 before52BC00 initializes every
            // allocated actor. Executed field scripts may override this default.
            actors.Add(new ActorState(obj.Index, obj.Label) { MovementSpeed = nativeRuntimeProfile?.AllocatedActorSpeed ?? 1000, NativeMovementBaseSpeed = nativeRuntimeProfile is not null ? checked((short)nativeRuntimeProfile.AllocatedActorSpeed) : null, LineEnabled = nativeRuntimeProfile is null || !obj.IsDoor, NativeMotionAuthority = new NativeMotionAuthority(1, 0, 0), NativeTurnAccumulator474 = nativeRuntimeProfile is not null && next.NativeActorObjects.Contains(obj.Index) ? (short?)0 : null, NativeMovementCompletion542 = nativeRuntimeProfile is not null && next.NativeActorObjects.Contains(obj.Index) ? (ushort?)0 : null, NativeLandingTriangle508 = nativeRuntimeProfile is not null && next.NativeActorObjects.Contains(obj.Index) ? (ushort?)0 : null, NativeDisplayOffset = nativeRuntimeProfile is not null && next.NativeActorObjects.Contains(obj.Index) ? NativeDisplayOffsetState.AllocatedZero : null });
            if (nativeRuntimeProfile is { IsVerified: true } && next.NativeActorObjects.Contains(obj.Index))
            {
                actors[^1].NativePartyFlags = new NativeActorPartyFlags(false, false);
                actors[^1].NativeOperandMemory = NativeActorOperandMemory.Allocated();
                actors[^1].NativeTurnMode580 = 0;
                actors[^1].NativeRendererMode599 = 17;
                actors[^1].NativeEyeBlinkParameter611 = 128;
                actors[^1].NativeSavedCollisionDisabled16 = false;
                actors[^1].NativeActorWord398 = 0;
                // 52BC00 clears base bytes591..593; its42 stores target the unrelated bytes568..570.
                actors[^1].BaseAnimationId = 0;
                actors[^1].WalkAnimationId = 0;
                actors[^1].RunAnimationId = 0;
                actors[^1].NativeBaseAnimationVersion = 1;
                actors[^1].NativeAnimationHeader = new NativeActorAnimationHeader(1, 255, 0, 16, 0, 0, 0, null);
                // 52BC00 initializes DWORD352 to 0x10080002, including automatic eyes.
                actors[^1].NativeEyes = new NativeActorEyes(1, 0x80000, null, null, null);
                actors[^1].NativeAnimationBackup = new NativeActorAnimationBackup(1, 0, 0, 0, 0, 0, 0);
                actors[^1].NativeShadowAllocation = new NativeActorShadowAllocation(1, fieldId, obj.Index, programHash, nativeRuntimeProfile.ExecutableHash, NativeActorShadowAllocation.DefaultLevel609);
                //Fresh52BC00 writes actual actor BYTE394/395/396=128; generic objects have no such producer.
                actors[^1].PolygonColor = NativeFieldActorInitialPolygonColor;
                actors[^1].NativeLadderAnimation = new NativeLadderAnimationState(0, 0, 0);
                actors[^1].NativeMovementGroundContact600 = 0;
                actors[^1].NativeFootstepPair = new NativeFootstepPairState(1, 255, 255, new NativeFootstepPairSource(1, "Allocation", fieldId, programHash, nativeRuntimeProfile.ExecutableHash, obj.Index, -1, -1, 0));
                actors[^1].NativeFootstepSpecial = false;
            }
            if (obj.BackgroundModuleIndex is int moduleIndex)
            {
                // Native module setup at 0x52C1E6 selects frame 0xFFFF until BGDRAW/BGANIME.
                backgroundStates[moduleIndex] = -1;
                backgroundAnimations[moduleIndex] = new BackgroundAnimation();
            }
            Queue(obj.Index, obj.Scripts[0].Id, 0, true);
        }
    }

    private void UpdateCore(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero || elapsed.TotalSeconds > 10)
        {
            throw new ArgumentOutOfRangeException(nameof(elapsed), "Field updates must be between zero and ten seconds.");
        }
        if (NativeGameOver is not null || Scene.NativeTutorial is not null || Scene.NativeMenuTutorial is not null)
        {
            return;
        }
        accumulatedSeconds += elapsed.TotalSeconds;
        double secondsPerFrame = 1d / SimulationFps;
        while (accumulatedSeconds + 1e-9 >= secondsPerFrame)
        {
            accumulatedSeconds -= secondsPerFrame;
            Step();
            if (Scene.NativeTutorial is not null || Scene.NativeMenuTutorial is not null)
            {
                accumulatedSeconds = 0;
                break;
            }
            if (transitionRequested || NativeGameOver is not null)
            {
                break;
            }
        }
    }

    private void StepCore()
    {
        long beforeFrame = Frame;
        long before = Scene.FieldCallbackClock is { } previous ? previous.OrdinaryCallbacks + previous.MovieCallbacks : 0;
        try
        {
            StepFieldCallback();
            long after = Scene.FieldCallbackClock is { } current ? current.OrdinaryCallbacks + current.MovieCallbacks : 0;
            if (after > before)
            {
                //46FEE0 increments1D9CDCC after the field callback, including a departure callback.
                AdvanceNativeSpuCallback();
            }
        }
        catch
        {
            FieldCallbackInterrupted |= Frame != beforeFrame || Scene.FieldCallbackClock is { } clock && clock.OrdinaryCallbacks + clock.MovieCallbacks != before;
            throw;
        }
    }

    private void StepFieldCallback()
    {
        foreach (ActorState actor in actors)
        {
            actor.PresentationAnimationStep = null;
        }
        if (LastFault is EventFault fault)
        {
            throw new EventScriptException(fault.Message) { FaultContext = new EventFaultContext(fault.FieldId, fault.ObjectId, fault.ScriptId, fault.Operation, fault.Opcode, Frame, null, [], []) };
        }
        if (program is null || transitionRequested || NativeGameOver is not null)
        {
            return;
        }
        pendingNativeGameOver = null;
        if (HasPendingBattle || PendingTripleTriad is not null || Scene.NativeTutorial is not null || Scene.NativeMenuTutorial is not null)
        {
            return;
        }
        if (partyMenu is not null)
        {
            StepPartyMenu();
            return;
        }
        RefreshPassivePointReveal();
        ValidateNativeDrawPointCallback();
        ValidateNativeFieldParticleCallback();
        if (!defaultsStarted)
        {
            RunSynchronousFieldInitialization();
            return;
        }
        ValidateNativeShakeCallback();
        NativeEventRandomState? randomSample = PrepareNativeEventRandomBeforeVm();
        NativeSalaryResult? salarySample = PrepareNativeFieldSalarySample();
        NativeMovementProgressResult? movementSample = PrepareNativeFieldMovementProgress();
        NativeEconomy? economySample = PrepareNativeGilBeforeVm(salarySample?.Economy ?? services.Economy);
        NativeSalaryEffects? salaryEffects = salarySample is null ? null : PrepareSalaryEffects(salarySample, services.SalaryPresentation, services.GlobalSoundProcess);
        if (movementSample?.LearnedAngelo == true)
        {
            NativeGlobalSoundProcess process = salaryEffects?.SoundProcess ?? services.GlobalSoundProcess ?? throw new NotSupportedException("Native Angelo learning requires its global sound allocator.");
            PreparedGlobalSoundEmission learned = PrepareGlobalSound(131, 0, 128, 127, process);
            salaryEffects = new NativeSalaryEffects(salaryEffects?.Presentation ?? services.SalaryPresentation, learned.Process, [.. (salaryEffects?.Requests ?? []), learned.Request]);
        }
        Action? nativePlayerInput = pendingNativePlayerInput;
        ValidatePendingNativePushContacts();
        ValidatePendingNativeLineCrossings();
        bool salaryPaid = salarySample?.Payment is not null;
        if (salaryPaid || randomSample is not null || movementSample is not null && (movementSample.Memory != EventMemory || movementSample.Vitals != services.CharacterVitals || movementSample.Limits != services.LimitProgress) || salarySample is not null && (salarySample.SeeD != services.SeeD || economySample != services.Economy || salaryEffects!.Presentation != services.SalaryPresentation || salaryEffects.SoundProcess != services.GlobalSoundProcess))
        {
            if (movementSample is not null)
            {
                services.CommitNativeFieldCallbackOwners(movementSample, services.WorldControls!, salaryPaid, seeD: salarySample?.SeeD, economy: economySample, salaryPresentation: salaryEffects?.Presentation, globalSoundProcess: salaryEffects?.SoundProcess, eventRandom: randomSample);
            }
            else
            {
                services.SetNativeEventOwners(services.WorldControls!, seeD: salarySample?.SeeD, economy: economySample, salaryPresentation: salaryEffects?.Presentation, globalSoundProcess: salaryEffects?.SoundProcess, eventRandom: randomSample);
            }
        }
        else if (economySample is not null && economySample != services.Economy)
        {
            services.SetEconomy(economySample);
        }
        if (salaryEffects is not null)
        {
            if (movementSample is null && salaryPaid)
            {
                services.RecordOriginalSalaryPayment();
            }
            PublishSalaryEffects(salaryEffects);
        }
        pendingNativePlayerInput = null;
        AdvanceNativeFieldCallbackClock();
        Frame++;
        SampleNativeDrawPointParticlePalette();
        if (!inputPollingObserved)
        {
            // A restored interface may be partway through a repeat delay or instruction budget.
            foreach (Fiber fiber in fibers.Where(CanContinueInputPolling))
            {
                inputPollingFibers[fiber] = [];
            }
            inputPollingObserved = true;
        }
        foreach (Fiber fiber in inputPollingFibers.Keys.Where(fiber => fiber.Complete || fiber.WaitReason == WaitReason.NativeHalt).ToArray())
        {
            inputPollingFibers.Remove(fiber);
        }
        SampleFieldButtons();
        CompleteNativeBattleReturnBeforeVm();
        SampleMoviePlayback();
        StepInputAxis();
        foreach (ActorState actor in actors)
        {
            actor.StepRotation();
        }
        StepNativeAutomaticDialogueClosuresBeforeVm();
        int currentGeneration = generation;
        foreach (ActorState actor in NativeCallbackActors())
        {
            // Native529FF0 advances animation on this actor's actual turn before its VM.
            StepNativeAnimation(actor);
            DispatchNativePushContact(actor);
            DispatchInfAreaEntry(actor);
            DispatchNativeLineCrossing(actor);
            if (partyJoin?.Targets.Any(target => target.ObjectId == actor.ObjectId) == true || partySplit?.Targets.Any(target => target.ObjectId == actor.ObjectId && actor.ObjectId != partySplit.CallerObjectId) == true)
            {
                continue;
            }
            if (!RunNativeDoorScheduler(actor.ObjectId) && !RunNativeActorContactScheduler(actor.ObjectId))
            {
                Fiber? fiber = SelectScheduledFiber(actor.ObjectId);
                if (fiber is not null)
                {
                    Run(fiber);
                }
            }
            CompleteNativeAsyncMovement(actor);
            if (generation != currentGeneration || transitionRequested)
            {
                return;
            }
            if (program.Objects[actor.ObjectId].BackgroundModuleIndex is int moduleIndex)
            {
                StepBackgroundShadeControl(moduleIndex);
                StepBackgroundAnimation(moduleIndex);
            }
        }
        StepNativeDisplayOffsets();
        foreach (ActorState actor in actors)
        {
            StepCosineRotation(actor);
        }
        foreach (int objectId in Scene.NativeActorObjectIds)
        {
            actors[objectId].NativeMovementGroundContact600 = 1;
        }
        StepNativePlayerInput(nativePlayerInput);
        StepNativeScriptMovement();
        StepNativeJump();
        StepNativeLadder();
        StepNativeLadderMode3();
        SampleNativeDoorActionEdges();
        StepNativeShake();
        StepNativeActorBackgroundScroll();
        StepNativeBackgroundScroll();
        StepBackgroundShadeLoops();
        fibers.RemoveAll(item => item.Complete && !item.Initialization && !fibers.Any(waiter => waiter.Request == item) && !actors.Any(actor => actor.NativeDoorScheduler?.CurrentSequence == item.Sequence));
        StepNativeNormalBackgroundScrollCenter();
        PublishNativeLayerZeroScrollCurrent();
        Scene.NativeBackgroundScrollCurrents = CaptureNativeBackgroundScrollCurrents(Scene, true);
        PublishNativeBattleRequestPacketAfterVm();
        // Native4767B0 calls472B30 after VM, physical bodies and background scroll.
        if (NativeModelDrawEnabled(Scene, services.MovieSource, Frame, false))
        {
            foreach (ActorState actor in actors)
            {
                StepFaceDirection(actor);
            }
            StepNativeModelParts();
            StepNativeDrawPointParticles();
            AdvanceNativeEyeProcess();
        }
        StepNativeFieldParticles();
        StepNativeMovieMask();
        bool movieUi = services.NativeMovieClockFlag ?? (services.IsMoviePlaying ? throw new NotSupportedException("Native UI requires its actual movie callback flag.") : false);
        StepNativeDialogueWindows(movieUi ? 4 : 2);
        StepNativeBars(movieUi);
        NativeSalaryPresentation? salaryUi = services.SalaryPresentation?.Advance(movieUi ? 4 : 2);
        NativeVibrationProcessState? vibrationUi = services.VibrationProcess?.Advance(movieUi ? movieVibrationClockUnits : 2);
        if (PendingTripleTriad is not null)
        {
            vibrationUi = vibrationUi?.StopForSceneTransition();
        }
        //4767B0 calls47B980 once after physical/model drawing; movie callbacks skip it.
        NativeFieldFadeState? fadeUi = movieUi ? services.FieldFade : services.FieldFade?.AdvanceCallback();
        if (vibrationUi is not null || fadeUi is not null)
        {
            if (!services.CanStoreNativeEventOwners || services.WorldControls is not NativeWorldControlState uiControls)
            {
                throw new NotSupportedException("Native UI callback requires atomic current salary/vibration owners.");
            }
            services.SetNativeEventOwners(uiControls, salaryPresentation: salaryUi, vibrationProcess: vibrationUi, fieldFade: fadeUi);
        }
        else if (salaryUi is not null && salaryUi != services.SalaryPresentation)
        {
            services.SetSalaryPresentation(salaryUi);
        }
        ValidateNativeTimerExpiryAfterVm();
        AcceptNativeGameOverAfterCallback();
        PublishFf8CompletionAfterCallback();
    }

    private void ConfirmDialogueCore(int? choice = null, string? name = null)
    {
        if (CurrentDialogue is not DialogueState dialogue)
        {
            return;
        }
        if (!dialogue.CanConfirm || !CanReceiveDialogueInput(dialogue))
        {
            return;
        }
        if (dialogue.FirstChoice is null && !dialogue.IsNamePrompt)
        {
            ConfirmAutomaticDialogues();
            return;
        }
        if (dialogue.FirstChoice is int first)
        {
            int selected = choice ?? dialogue.InitialChoice ?? first;
            if (selected < first || selected > dialogue.LastChoice)
            {
                throw new ArgumentOutOfRangeException(nameof(choice));
            }
            foreach (Fiber fiber in fibers.Where(item => item.DialogueChannel == dialogue.Channel))
            {
                if (fiber.NativeDialogueConsumer is null)
                {
                    fiber.Results[0] = selected - first;
                }
            }
        }
        string? selectedName = null;
        if (dialogue.IsNamePrompt)
        {
            selectedName = GameNames.Normalize(string.IsNullOrWhiteSpace(name) ? NativeCharacterName(nameEntity) : name);
            if (ResolveNamePresentation?.Invoke(nameEntity) is { } presentation)
            {
                presentation.Accept(selectedName);
            }
            else
            {
                SetNativeEntityName(nameEntity, selectedName);
            }
        }
        RecordDialogueOutcome(dialogue, dialogue.FirstChoice is null ? null : choice ?? dialogue.InitialChoice ?? dialogue.FirstChoice, selectedName);
        int? relativeSelection = dialogue.FirstChoice is int firstChoice ? (choice ?? dialogue.InitialChoice ?? firstChoice) - firstChoice : null;
        if (!TryConfirmNativeBlockingDialogue(dialogue, relativeSelection))
        {
            CloseDialogue(dialogue.Channel);
        }
        if (dialogue.IsNamePrompt)
        {
            ConsumeNativeFieldRequestPacket();
        }
    }

    public bool TalkTo(int objectId, bool cardChallenge = false)
    {
        if (program is null || transitionRequested || PendingTripleTriad is not null || Scene.NativeTutorial is not null || services.IsMoviePlaying || !IsUserControlEnabled || IsDialogueBlocking || objectId < 0 || objectId >= actors.Count || !actors[objectId].Active || !actors[objectId].TalkEnabled)
        {
            return false;
        }
        EventObject obj = program.Objects[objectId];
        if (obj.Scripts.Count < 3)
        {
            return false;
        }
        if (IsInspectionScriptEnabled?.Invoke(objectId, obj.Scripts[2].Id) == false)
        {
            return false;
        }
        if (IsNativeActorRequest(objectId) && Scene.NativeActorObjectIds.Contains(objectId))
        {
            if (RequestPriorityOccupied(objectId, 7))
            {
                return false;
            }
            ActorState actor = actors[objectId];
            // Native529FF0 selects talk slot7 while mode2 keeps its physical driver;
            // only mode572=1 receives the target/speed backup and mode0 suspension.
            if (actor.MovementActorId is not null || actor.MovementTarget is not null && actor.NativeScriptMovement is not { Active: true })
            {
                throw new NotSupportedException("Native talk action requires proved body-mode suspension; original request preserved.");
            }
            string? suspension = UnsupportedNativeMovementRequest(actor, 7, obj.Scripts[2].Id, talk: true);
            if (suspension is not null)
            {
                throw new NotSupportedException(suspension);
            }
            Fiber action = Queue(objectId, obj.Scripts[2].Id, 7, false);
            actor.NativeCardChallenge = cardChallenge;
            action.NativeActorSlot = 7;
            SelectNativeActorRequest(action);
            SuspendNativeMovementForRequest(actor, action, talk: true);
        }
        else
        {
            throw new NotSupportedException("Talk requests require the shared native actor slot7 scheduler.");
        }
        return true;
    }

    private IReadOnlyList<NativeLineContactChange> MovePlayerCore(float x, float y, float z, int walkmeshTriangle, FieldFixedPosition? nativePosition = null, int? nativeDirection = null, bool nativeMovement = false, FieldFixedPosition? nativeTriggerPosition = null, PartyTraceState? diagnosticTrace = null)
    {
        if (program is null || transitionRequested || !IsUserControlEnabled || IsMovementBlockedByDialogue)
        {
            return [];
        }
        ActorState? player = PlayerActor;
        if (player is not { Visible: true })
        {
            return [];
        }
        if (NativePlayerHasScriptedMode(player))
        {
            // 4789A0 skips ordinary input when this body's movement mode572
            // is nonzero; the post-VM scripted driver retains ownership.
            return [];
        }
        if (!nativeMovement && program.Objects.Any(obj => obj.IsDoor))
        {
            throw new NotSupportedException("Original native doors require certified fixed-point movement before querying contact; original movement preserved.");
        }
        if (Scene.NativePartyTraceVersion == 1 && nativePosition is null)
        {
            throw new NotSupportedException("Initialized native party movement requires an ordinary player action with its preserved fixed proposal.");
        }
        float deltaX = x - player.X;
        float deltaY = y - player.Y;
        Vector3 previous = new(player.X, player.Y, player.Z);
        int direction = nativeDirection ?? (int)player.Direction;
        if (nativeDirection is null && (deltaX != 0 || deltaY != 0))
        {
            direction = NativeDirection(player.X, player.Y, x, y);
        }
        bool nativeLines = nativeMovement || Scene.NativePlayerMovementVersion == 1;
        IReadOnlyList<NativeLineContactChange> lineChanges = nativeLines ? PrepareNativeLineMovement(player, nativeTriggerPosition ?? nativePosition ?? throw new NotSupportedException("Native line queries require the raw player proposal."), direction) : [];
        Vector3 triggerProposal = nativeTriggerPosition is FieldFixedPosition trigger ? new Vector3(trigger.X / 4096f, trigger.Y / 4096f, previous.Z) : new Vector3(x, y, previous.Z);
        DispatchInfMovement(player, previous, triggerProposal, direction);
        NativeMotionAuthority? motion = player.NativeMotionAuthority;
        player.InvalidateNativeMotionAuthority();
        bool certifiedNativeMotion = nativeMovement || nativePosition is not null && Scene.NativePlayerMovementVersion == 1;
        if (certifiedNativeMotion && motion is { Version: 1 })
        {
            // 4789A0 writes input direction575 before479C60, preserves576,
            // and copies575 to577 only when the facing hold is clear.
            player.NativeMotionAuthority = nativeMovement ? motion with { MovementDirection = unchecked((byte)direction) } : motion;
        }
        if (!certifiedNativeMotion || motion is not { Version: 1, FacingHold: not 0 })
        {
            player.Direction = direction;
        }
        player.X = x;
        player.Y = y;
        player.Z = z;
        player.WalkmeshTriangle = walkmeshTriangle;
        if (nativePosition is not null)
        {
            ApplyPartyTraceMovement(player, nativePosition, direction, deltaX != 0 || deltaY != 0, diagnosticTrace);
        }
        if (!nativeLines)
        {
            DispatchLineCrossings(previous, new Vector3(x, y, z));
        }
        return lineChanges;
    }

    private Fiber Queue(int objectId, int scriptId, int priority, bool initialization)
    {
        if (program is null || objectId < 0 || objectId >= program.Objects.Count)
        {
            throw new InvalidDataException($"Field {FieldId} request refers to unknown object {objectId}.");
        }
        EventScript script = program.Objects[objectId].Scripts.SingleOrDefault(item => item.Id == scriptId) ?? throw new InvalidDataException($"Field {FieldId} object {objectId} has no script label {scriptId}.");
        return Queue(objectId, script, priority, initialization);
    }

    private Fiber Queue(int objectId, EventScript script, int priority, bool initialization)
    {
        if (fibers.Any(item => item.ObjectId == objectId && item.NativeDefaultReturnAliasDepth is not null))
        {
            throw new NotSupportedException("Native request after sticky default RET requires its live aliased result bank.");
        }
        Fiber fiber = new(objectId, script, priority, ++sequence, initialization) { BackgroundId = program!.Objects[objectId].BackgroundModuleIndex ?? 0 };
        fibers.Add(fiber);
        return fiber;
    }

    private void Run(Fiber fiber)
    {
        Run(fiber, 16);
    }

    private int Run(Fiber fiber, int instructionBudget)
    {
        if (IsInspectionScriptEnabled?.Invoke(fiber.ObjectId, fiber.Script.Id) == false)
        {
            return 0;
        }
        BindNativeOperandMemory(fiber);
        if (instructionBudget == 0)
        {
            return 0;
        }
        if (fiber.WaitReason != WaitReason.None)
        {
            if (!WaitReady(fiber))
            {
                return 0;
            }
            bool nativeDialogueCompleted = fiber.WaitReason == WaitReason.Dialogue && fiber.Script.ContainsOperation(fiber.Position - 1) && program!.Operations[fiber.Position - 1].Opcode is Jsm.Opcode.AMESW or Jsm.Opcode.AASK or Jsm.Opcode.MESW or Jsm.Opcode.ASK;
            bool nativeRequestCompleted = NativeRuntimeProfile is { IsVerified: true } && !fiber.Initialization && fiber.WaitReason is WaitReason.RequestStart or WaitReason.RequestEnd && fiber.Script.ContainsOperation(fiber.Position - 1) && program!.Operations[fiber.Position - 1].Opcode is Jsm.Opcode.REQSW or Jsm.Opcode.REQEW or Jsm.Opcode.PREQSW or Jsm.Opcode.PREQEW;
            bool nativeAnimationCompleted = fiber.WaitReason == WaitReason.NativeAnimationBlocking;
            if (fiber.WaitReason == WaitReason.MinimalMenu)
            {
                Scene.MinimalMenuWaits.Remove(fiber.Sequence);
            }
            if (fiber.WaitReason == WaitReason.MinimalBattle)
            {
                Scene.NativeBattleWaits!.Remove(fiber.Sequence);
            }
            // NativeJump is also the issued receipt for its held opcode.
            if (fiber.WaitReason != WaitReason.NativeJump)
            {
                fiber.WaitReason = WaitReason.None;
            }
            if (fiber.NativeDoorRequestWait is null)
            {
                fiber.Request = null;
            }
            if (nativeDialogueCompleted)
            {
                // Native closing return3 consumes the held operation and yields.
                fiber.DialogueChannel = -1;
            }
            if (nativeRequestCompleted || nativeDialogueCompleted || nativeAnimationCompleted)
            {
                return 1;
            }
        }
        fiber.Started = true;
        // The original field VM limits each entity to 16 instructions per frame.
        // Exhausting that budget preserves its PC and resumes on the next frame.
        for (int count = 0; count < instructionBudget; count++)
        {
            if (program is null || !fiber.Script.ContainsOperation(fiber.Position))
            {
                throw Fault(fiber, "Instruction pointer left its script range.");
            }
            int operationIndex = fiber.Position;
            JsmOperation operation = program.Operations[operationIndex];
            string? unsupportedContext = UnsupportedFieldInitializationInstruction(fiber, operation) ?? UnsupportedNativeAnimation(fiber, operation) ?? UnsupportedNativeEyes(fiber, operation) ?? UnsupportedNativeRequestHeaderWrite(fiber, operation) ?? UnsupportedNativeActorReturn(fiber, operation) ?? UnsupportedDirectedLinearTurn(fiber, operation) ?? UnsupportedNativeActorVisibility(fiber, operation) ?? UnsupportedRequestContext(fiber, operation) ?? UnsupportedNativeRequestTiming(fiber, operation);
            if (!Supports(operation.Opcode) || unsupportedContext is not null)
            {
                string reason = unsupportedContext ?? $"Unsupported required opcode {operation.Opcode} (parameter {operation.Parameter})";
                string message = $"Field {FieldId}, object {fiber.ObjectId}, script {fiber.Script.Id}, operation {operationIndex}: {reason}; instruction pointer and operands preserved.";
                LastFault = new EventFault(FieldId, fiber.ObjectId, fiber.Script.Id, operationIndex, operation.Opcode.ToString(), message);
                LatestFaultContext = DescribeFault(fiber, operationIndex);
                throw new EventScriptException(message) { FaultContext = LatestFaultContext };
            }
            ObserveNativePartyActionRequest(fiber, operation);
            fiber.Position++;
            try
            {
                NativeScalarValue[]? enteringResults = operation.Opcode == Jsm.Opcode.LBL && fiber.NativeGlobalJumps.Count == 0 && HasNativeOperandRecord(fiber.ObjectId) && !fiber.NativeResultFrameEntered ? ReadNativeDoorLiveResults(fiber) : null;
                Execute(fiber, operation);
                if (JsmProgram.IsInputQuery(operation.Opcode))
                {
                    if (inputPollingFibers.TryGetValue(fiber, out HashSet<int>? polled))
                    {
                        polled.Clear();
                    }
                    else
                    {
                        inputPollingFibers.Add(fiber, []);
                    }
                }
                else if (fiber.Position != operationIndex && inputPollingFibers.TryGetValue(fiber, out HashSet<int>? visited) && !visited.Add(operationIndex))
                {
                    // A completed cycle without a query has left the input branch.
                    // Blocked commands and instruction-budget yields retain ownership.
                    inputPollingFibers.Remove(fiber);
                }
                if (enteringResults is not null && fiber.NativeResultFrameEntered)
                {
                    foreach (NativeScalarValue result in enteringResults)
                    {
                        PushNativePhysicalOperand(fiber.ObjectId, result);
                    }
                }
            }
            catch (EventScriptException exception)
            {
                exception.FaultContext ??= DescribeFault(fiber, operationIndex);
                LatestFaultContext = exception.FaultContext;
                throw;
            }
            catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or InvalidDataException or ArithmeticException or NotSupportedException)
            {
                throw Fault(fiber, $"{operation.Opcode}: {exception.Message}", exception);
            }
            catch
            {
                LatestFaultContext = DescribeFault(fiber, operationIndex);
                throw;
            }
            if (!transitionRequested && (IsNativeSelfRequest(fiber, operation) || fiber.Complete && operation.Opcode == Jsm.Opcode.RET && (IsNativeActorRequest(fiber.ObjectId) || IsNativeDoorRequest(fiber.ObjectId))))
            {
                Fiber? selected = SelectScheduledFiber(fiber.ObjectId);
                if (selected is not null && selected != fiber)
                {
                    //REQ/RET return4 transfers the physical PC without yielding
                    //or replenishing529FF0's single sixteen-op entity budget.
                    return count + 1 + Run(selected, instructionBudget - count - 1);
                }
            }
            if (fiber.Complete || fiber.WaitReason != WaitReason.None || transitionRequested || operation.Opcode == Jsm.Opcode.GAMEOVER || NativeRequestEndsTurn(fiber, operation))
            {
                return count + 1;
            }
        }
        return instructionBudget;
    }

    private EventScriptException Fault(Fiber fiber, string reason, Exception? inner = null)
    {
        LatestFaultContext = DescribeFault(fiber, fiber.Position - 1);
        return new EventScriptException($"Field {FieldId}, object {fiber.ObjectId}, script {fiber.Script.Id}, operation {fiber.Position - 1}: {reason}", inner) { FaultContext = LatestFaultContext };
    }

    private EventFaultContext DescribeFault(Fiber fiber, int operation)
    {
        string? opcode = program is not null && (uint)operation < program.Operations.Count ? program.Operations[operation].Opcode.ToString() : null;
        return new EventFaultContext(FieldId, fiber.ObjectId, fiber.Script.Id, operation, opcode, Frame, fiber.WaitReason.ToString(), fiber.Stack.Capture().Take(32).ToArray(), fiber.StackExpressions.Take(32).ToArray());
    }

    private int[] Pop(Fiber fiber, int count)
    {
        if (fiber.Stack.Count < count)
        {
            throw Fault(fiber, $"Operand stack underflow: need {count}, have {fiber.Stack.Count}.");
        }
        int[] values = new int[count];
        string[] expressions = new string[count];
        for (int index = count - 1; index >= 0; index--)
        {
            values[index] = fiber.Stack.Pop();
            expressions[index] = fiber.StackExpressions.Pop();
        }
        fiber.LastExpressions = expressions;
        return values;
    }

    private void WaitFrames(Fiber fiber, int count)
    {
        fiber.WaitUntil = Frame + Math.Max(0, count);
        fiber.WaitReason = WaitReason.Frames;
    }

    private bool WaitForNativeDialogueChannel(Fiber fiber, int operandCount, bool choice)
    {
        if (fiber.Stack.Count < operandCount)
        {
            return false;
        }
        int channel = fiber.Stack.ElementAt(operandCount - 1);
        bool occupied = NativeRuntimeProfile is { IsVerified: true } && !choice ? NativeDialogueChannelOccupied(channel) : dialogues.TryGetValue(channel, out DialogueState? opened) && (!choice || opened.FirstChoice is not null);
        if (!occupied)
        {
            return false;
        }
        // Native occupied return5 retains PC/issued bit; these handlers have
        // not reduced388. Keep every original operand while yielding one turn.
        fiber.Position--;
        WaitFrames(fiber, 1);
        return true;
    }

    private void ShowDialogue(Fiber fiber, DialogueState dialogue, bool wait)
    {
        dialogue = dialogue with { ObjectId = fiber.ObjectId, ScriptId = fiber.Script.Id, Operation = fiber.Position - 1 };
        if (NativeRuntimeProfile is { IsVerified: true })
        {
            dialogue = dialogue with { NativeWindow = new NativeDialogueWindowState(1, 0, 512) };
            InitializeNativeDialogueText(dialogue);
        }
        if (dialogue.MessageId >= messages.Count)
        {
            throw Fault(fiber, $"Message {dialogue.MessageId} is outside the field MSD table ({messages.Count} messages).");
        }
        if (NativeRuntimeProfile is { IsVerified: true } && !dialogue.IsNamePrompt)
        {
            SetNativeDialogueChannelOccupied(dialogue.Channel, true);
        }
        if (NativeRuntimeProfile is { IsVerified: true } || Scene.NativeDialogueFocus is not null)
        {
            if (dialogue.FirstChoice is not null && program!.Operations[dialogue.Operation].Opcode is Jsm.Opcode.ASK or Jsm.Opcode.AASK)
            {
                //529520/5296C0 capture separate global prior markers at issue;
                //the first incomplete VM poll, rather than opening, selects focus.
                if (program!.Operations[dialogue.Operation].Opcode == Jsm.Opcode.ASK)
                {
                    Scene.NativeAskPreviousFocus = Scene.NativeDialogueFocus;
                }
                else
                {
                    Scene.NativeAaskPreviousFocus = Scene.NativeDialogueFocus;
                }
            }
            else
            {
                Scene.NativeDialogueFocus = unchecked((byte)dialogue.Channel);
            }
        }
        dialogues[dialogue.Channel] = dialogue;
        dialogueOccurrences[dialogue.Channel] = ++dialogueOccurrenceSequence;
        RefreshCurrentDialogue();
        if (wait)
        {
            fiber.DialogueChannel = dialogue.Channel;
            fiber.WaitReason = WaitReason.Dialogue;
        }
    }

    private void CloseDialogue(int channel)
    {
        if (NativeRuntimeProfile is { IsVerified: true } && (!dialogues.TryGetValue(channel, out DialogueState? closed) || !closed.IsNamePrompt))
        {
            SetNativeDialogueChannelOccupied(channel, false);
        }
        dialogues.Remove(channel);
        dialogueOccurrences.Remove(channel);
        RefreshCurrentDialogue();
    }

    private void RefreshCurrentDialogue()
    {
        IEnumerable<DialogueState> visible = dialogues.Values.Where(dialogue => dialogue.NativeWindow is not { Progress: 0, Delta: < 0 });
        CurrentDialogue = Scene.NativeDialogueFocus is byte focus ? visible.FirstOrDefault(dialogue => dialogue.Channel == focus) : visible.LastOrDefault(dialogue => dialogue.CanConfirm) ?? visible.LastOrDefault();
        if (CurrentDialogue is not null)
        {
            services.ShowDialog(CurrentDialogue.Text);
        }
        else
        {
            services.DismissDialog();
        }
    }

    private sealed class Fiber(int objectId, EventScript script, int priority, long sequenceNumber, bool initialization)
    {
        public int ObjectId { get; } = objectId;
        public EventScript Script { get; } = script;
        public int Priority { get; } = priority;
        public long Sequence { get; } = sequenceNumber;
        public bool Initialization { get; } = initialization;
        public int Position = script.Start;
        public bool Complete;
        public bool Started;
        public bool NativeResultFrameEntered;
        public List<NativeGlobalJumpFrame> NativeGlobalJumps = [];
        public NativeOperandStack Stack { get; } = new();
        public Stack<string> StackExpressions { get; } = new();
        public string[] LastExpressions = [];
        public Dictionary<int, NativeScalarValue> Results { get; } = [];
        public WaitReason WaitReason;
        public long WaitUntil;
        public Fiber? Request;
        public NativeDoorRequestWaitState? NativeDoorRequestWait;
        public bool NativeDoorDefaultFrame;
        public sbyte? NativeDefaultReturnAliasDepth;
        public NativeScalarValue[]? NativeDoorSavedResults;
        public int DialogueChannel = -1;
        public NativeDialogueConsumer? NativeDialogueConsumer;
        public int BackgroundId;
        public int SoundResourceId;
        public byte? NativeDoorSlot;
        public byte? NativeActorSlot;
        public NativePartyRequestPointer? NativePartyRequestPointer;
        public int? NativeMoveOperation;
        public int? NativeMoveTarget;
        public int? NativeShadeOperation;
    }

    private bool WaitReady(Fiber fiber)
    {
        ActorState actor = actors[fiber.ObjectId];
        return fiber.WaitReason switch
        {
            WaitReason.SoundResource => SoundResourceReady(fiber),
            WaitReason.FaceDirection => actor.FaceProgress == actor.FaceDuration,
            WaitReason.NativeFaceSync => actor.FaceProgress == actor.FaceDuration,
            WaitReason.PartyJoin => true,
            WaitReason.PartySplit => true,
            WaitReason.NativeScriptMovement => true,
            WaitReason.NativeBackgroundShade => true,
            WaitReason.NativeJump => true,
            WaitReason.NativeLadder => true,
            WaitReason.NativeLadderMode3 => true,
            WaitReason.NativeHalt => false,
            WaitReason.NativeMovementFlush => false,
            WaitReason.WorldJump => false,
            WaitReason.TripleTriad => false,
            WaitReason.NativeTutorial => false,
            WaitReason.NativePartyMenu => false,
            WaitReason.MinimalMenu => Frame >= fiber.WaitUntil,
            WaitReason.MinimalBattle => Frame >= fiber.WaitUntil && Scene.NativeBattleCompletions![Scene.NativeBattleWaits![fiber.Sequence]].ReturnFrame is not null,
            WaitReason.None => true,
            WaitReason.Frames => Frame >= fiber.WaitUntil,
            WaitReason.Animation => !actor.AnimationPlaying || actor.AnimationLoop,
            WaitReason.NativeAnimationBlocking or WaitReason.NativeAnimationSync => ((RequireNativeAnimationHeader(actor).Flags ?? throw new NotSupportedException("Native animation wait requires its actual completion bit.")) & AnimationComplete) != 0,
            WaitReason.Movement => actor.NativeMovementCompletion542 == 2,
            WaitReason.MoveActor => actor.MovementActorId is null,
            WaitReason.Rotation => actor.RotationTarget is null,
            WaitReason.NativeTurnCompletion => actor.NativeTurnMode580 == 3,
            WaitReason.Dialogue => NativeDialogueWaitReady(fiber),
            WaitReason.Movie => !services.IsMoviePlaying,
            WaitReason.Color => true,
            WaitReason.Fade => true,
            WaitReason.BackgroundAnimation => !backgroundAnimations.TryGetValue(fiber.BackgroundId, out BackgroundAnimation? animation) || animation.Complete,
            WaitReason.BackgroundScroll => BackgroundScrollWaitReady(fiber),
            WaitReason.NativeDoorRequest => NativeDoorRequestWaitReady(fiber),
            WaitReason.RequestStart => NativeRequestWaitReady(fiber, false),
            WaitReason.RequestEnd => NativeRequestWaitReady(fiber, true),
            _ => throw Fault(fiber, "Invalid saved wait reason.")
        };
    }


}

public sealed record EventFaultContext(int FieldId, int ObjectId, int ScriptId, int Operation, string? Opcode, long Frame, string? WaitReason, NativeScalarValue[] Operands, string[] Expressions);

public sealed class EventScriptException(string message, Exception? inner = null) : Exception(message, inner)
{
    public EventFaultContext? FaultContext { get; internal set; }
}
