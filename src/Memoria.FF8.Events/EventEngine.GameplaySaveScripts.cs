using Memoria.FF8.Runtime;

namespace Memoria.FF8.Events;

public sealed partial class EventEngine
{
    /// <summary>Captures logical execution without native resources, receipt histories or replaying completed initialization.</summary>
    public GameplaySaveFieldScripts CaptureGameplaySaveScripts()
    {
        if (program is null || !defaultsStarted || transitionRequested || LastFault is not null || services.IsMoviePlaying || CurrentMoviePlayback?.IsPlaying == true || movieProgressExpected || pendingArrival is not null)
        {
            throw new NotSupportedException("Gameplay script capture requires completed stable field initialization with no transition or modal operation.");
        }
        NativeFieldCallbackClock clock = Scene.FieldCallbackClock ?? throw new NotSupportedException("Gameplay script capture requires its actual callback timebase.");
        clock.Validate(Frame);
        foreach (Fiber fiber in fibers)
        {
            ValidateGameplayAmbientWait(fiber);
        }
        _ = CaptureGameplayScriptMenu();
        _ = CaptureGameplayPartyMovement();
        ValidateGameplayMovement(fibers);
        ValidateNativeJumps(actors, Scene, fibers);
        ValidateGameplayLaddersMode3(fibers);
        ValidateGameplayLadders(fibers, userControlEnabled);
        ValidateNativeDoorRequestWaits(actors, Scene, fibers);
        GameplaySaveScriptFiber[] saved = fibers.Select(CaptureGameplaySaveFiber).ToArray();
        GameplaySaveScriptOperands[] operands = actors.Where(actor => actor.NativeOperandMemory is not null).Select(actor => new GameplaySaveScriptOperands(actor.ObjectId, actor.NativeOperandMemory!.Words.Select(word => word is null ? (int?)null : GameplayScriptInteger(word)).ToArray(), actor.NativeOperandMemory.SavedDepths.ToArray(), actor.NativeOperandMemory.LiveDepth, actor.NativeActorWord398)).ToArray();
        GameplaySaveDoorSchedule[] doors = actors.Where(actor => actor.NativeDoorScheduler is not null).Select(actor => new GameplaySaveDoorSchedule(actor.ObjectId, actor.NativeDoorScheduler!.CurrentSlot, actor.NativeDoorScheduler.CurrentSequence, actor.NativeDoorScheduler.DefaultSequence, actor.NativeDoorScheduler.InitializationSequence, actor.NativeDoorScheduler.RetiredOperation)).ToArray();
        GameplaySaveEventCell[] locals = EventMemory.Cells.Where(pair => pair.Key >= 1024 && (long)pair.Key + pair.Value.Width <= 2304).OrderBy(pair => pair.Key).Select(pair => new GameplaySaveEventCell(pair.Key, pair.Value.Width, GameplayScriptInteger(pair.Value.Value))).ToArray();
        if (EventMemory.Cells.Any(cell => cell.Key < 1024 && (long)cell.Key + cell.Value.Width > 1024 || cell.Key < 2304 && (long)cell.Key + cell.Value.Width > 2304))
        {
            throw new NotSupportedException("Gameplay script capture cannot split a cross-owner local event cell.");
        }
        GameplaySaveFieldScripts result = new(1, FieldId, programHash, Frame, accumulatedSeconds, sequence, userControlEnabled, userControlSequenceDisabled, backgroundFps, nameEntity, new(clock.OrdinaryCallbacks, clock.MovieCallbacks, clock.MenuCallbacks, clock.FieldLoaderCallbacks, clock.BattleCallbacks, clock.InitializationTransactions ?? throw new NotSupportedException("Gameplay scripts require known completed initialization."), clock.RandomBattleCallbacks, clock.MenuBattleCallbacks), saved, operands, doors, locals) { PreparedMovie = preparedMovie >= 0 ? preparedMovie : null, InputAxis = new(axisStart, axisTarget, axisDuration, axisElapsed, InputAxisDirection) { CameraIndex = inputAxisCameraIndex }, Dialogues = CaptureGameplayDialogues(), FieldScriptBindingsSha256 = fieldScriptBindingsSha256, FieldScriptLocals = fieldScriptLocals?.ToArray() };
        result.Validate();
        return result;
    }

    private static int GameplayScriptInteger(NativeScalarValue value)
    {
        if (!value.IsExact || value.ActorInfoOrigin is not null || value.Origin is not null)
        {
            throw new NotSupportedException("Gameplay script continuation requires exact logical scalar operands without resource or physical-read provenance.");
        }
        return value.RequireExact();
    }

    private GameplaySaveScriptFiber CaptureGameplaySaveFiber(Fiber fiber)
    {
        ValidateNativeWait(fiber);
        ValidateGameplayPresentationWait(fiber);
        ValidateGameplayMovementSyncWait(fiber);
        ValidateGameplayAnimationWait(fiber);
        ValidateGameplayFaceWait(fiber);
        ValidateGameplayBackgroundAnimationWait(fiber);
        ValidateGameplayTurnWait(fiber);
        GameplaySaveScriptWait wait = fiber.WaitReason switch
        {
            WaitReason.None or WaitReason.Color or WaitReason.Fade => GameplaySaveScriptWait.None,
            WaitReason.MinimalBattle when completedGameplayBattleFiber == fiber.Sequence => GameplaySaveScriptWait.Frames,
            WaitReason.Dialogue => GameplaySaveScriptWait.Dialogue,
            WaitReason.SoundResource => GameplaySaveScriptWait.SoundResource,
            WaitReason.Movement => GameplaySaveScriptWait.Movement,
            WaitReason.Frames => GameplaySaveScriptWait.Frames,
            WaitReason.RequestStart => GameplaySaveScriptWait.RequestStart,
            WaitReason.RequestEnd => GameplaySaveScriptWait.RequestEnd,
            WaitReason.NativeHalt => GameplaySaveScriptWait.Halt,
            WaitReason.Animation => GameplaySaveScriptWait.Animation,
            WaitReason.NativeAnimationBlocking => GameplaySaveScriptWait.NativeAnimationBlocking,
            WaitReason.NativeAnimationSync => GameplaySaveScriptWait.NativeAnimationSync,
            WaitReason.NativeBackgroundShade => GameplaySaveScriptWait.BackgroundShade,
            WaitReason.BackgroundScroll => GameplaySaveScriptWait.BackgroundScroll,
            WaitReason.NativePartyMenu => GameplaySaveScriptWait.ScriptMenu,
            WaitReason.FaceDirection => GameplaySaveScriptWait.FaceDirection,
            WaitReason.NativeFaceSync => GameplaySaveScriptWait.NativeFaceSync,
            WaitReason.BackgroundAnimation => GameplaySaveScriptWait.BackgroundAnimation,
            WaitReason.Rotation => GameplaySaveScriptWait.Rotation,
            WaitReason.NativeTurnCompletion => GameplaySaveScriptWait.NativeTurnCompletion,
            WaitReason.NativeScriptMovement => GameplaySaveScriptWait.NativeScriptMovement,
            WaitReason.NativeDoorRequest => GameplaySaveScriptWait.NativeDoorRequest,
            WaitReason.NativeLadder => GameplaySaveScriptWait.NativeLadder,
            WaitReason.NativeLadderMode3 => GameplaySaveScriptWait.NativeLadderMode3,
            WaitReason.NativeJump => GameplaySaveScriptWait.NativeJump,
            WaitReason.PartyJoin => GameplaySaveScriptWait.PartyJoin,
            WaitReason.PartySplit => GameplaySaveScriptWait.PartySplit,
            WaitReason.NativeMovementFlush => GameplaySaveScriptWait.NativeMovementFlush,
            _ => throw new NotSupportedException($"Gameplay script continuation does not yet represent {fiber.WaitReason} waits.")
        };
        return new(fiber.ObjectId, fiber.Script.Id, fiber.Priority, fiber.Sequence, fiber.Initialization, GameplayPresentationResumePosition(fiber), fiber.Complete, fiber.Started, fiber.NativeResultFrameEntered, fiber.Stack.Capture().Select(GameplayScriptInteger).ToArray(), fiber.Results.ToDictionary(pair => pair.Key, pair => GameplayScriptInteger(pair.Value)), wait, fiber.WaitUntil, fiber.Request?.Sequence, fiber.NativeDoorSlot, fiber.NativeActorSlot, fiber.NativeDoorDefaultFrame, fiber.NativeDoorSavedResults?.Select(GameplayScriptInteger).ToArray()) { NativeDefaultReturnAliasDepth = fiber.NativeDefaultReturnAliasDepth, ShadeOperation = fiber.NativeShadeOperation, MovementIssue = CaptureGameplayMovementIssue(fiber), GlobalCalls = CaptureGameplayGlobalCalls(fiber), PartyRequestSelector = CaptureGameplayPartyRequestSelector(fiber), DialogueWait = CaptureGameplayDialogueWait(fiber), SoundResourceId = fiber.WaitReason == WaitReason.SoundResource ? checked((byte)fiber.SoundResourceId) : null };
    }

    /// <summary>Installs only script execution owners. The caller must separately reconstruct current scene/actor/resource owners before input.</summary>
    public void RestoreGameplaySaveScripts(GameplaySaveFieldScripts saved)
    {
        RestoreGameplaySaveScripts(saved, false);
    }

    private void RestoreGameplaySaveScripts(GameplaySaveFieldScripts saved, bool hasScriptMenu)
    {
        ArgumentNullException.ThrowIfNull(saved);
        saved.Validate();
        if (!hasScriptMenu && saved.Fibers.Any(fiber => fiber.Wait == GameplaySaveScriptWait.ScriptMenu))
        {
            throw new InvalidDataException("Script-menu waits require their complete logical menu continuation.");
        }
        if (program is null || saved.FieldId != FieldId || saved.ProgramSha256 != programHash || transitionRequested || dialogues.Count != 0 || partyMenu is not null)
        {
            throw new InvalidOperationException("Gameplay script continuation requires the same installed program and a nonmodal destination.");
        }
        ValidateSavedFieldScriptVariables(saved.FieldScriptBindingsSha256, saved.FieldScriptLocals);
        List<Fiber> restored = [];
        foreach (GameplaySaveScriptFiber source in saved.Fibers)
        {
            if ((uint)source.ObjectId >= program.Objects.Count)
            {
                throw new InvalidDataException("Gameplay script object is absent from the installed program.");
            }
            EventScript script = ReadGameplayRequestScript(source, out NativePartyRequestPointer? partyPointer);
            if (!script.ContainsPosition(source.Position, source.Complete))
            {
                throw new InvalidDataException("Gameplay script continuation has an invalid instruction pointer.");
            }
            Fiber fiber = new(source.ObjectId, script, source.Priority, source.Sequence, source.Initialization)
            {
                Position = source.Position,
                BackgroundId = program.Objects[source.ObjectId].BackgroundModuleIndex ?? 0,
                NativeShadeOperation = source.ShadeOperation,
                Complete = source.Complete,
                Started = source.Started,
                NativeResultFrameEntered = source.ResultFrameEntered,
                WaitReason = source.Wait switch { GameplaySaveScriptWait.None => WaitReason.None, GameplaySaveScriptWait.Dialogue => WaitReason.Dialogue, GameplaySaveScriptWait.SoundResource => WaitReason.SoundResource, GameplaySaveScriptWait.Movement => WaitReason.Movement, GameplaySaveScriptWait.Frames => WaitReason.Frames, GameplaySaveScriptWait.RequestStart => WaitReason.RequestStart, GameplaySaveScriptWait.RequestEnd => WaitReason.RequestEnd, GameplaySaveScriptWait.Halt => WaitReason.NativeHalt, GameplaySaveScriptWait.Animation => WaitReason.Animation, GameplaySaveScriptWait.NativeAnimationBlocking => WaitReason.NativeAnimationBlocking, GameplaySaveScriptWait.NativeAnimationSync => WaitReason.NativeAnimationSync, GameplaySaveScriptWait.BackgroundShade => WaitReason.NativeBackgroundShade, GameplaySaveScriptWait.BackgroundScroll => WaitReason.BackgroundScroll, GameplaySaveScriptWait.ScriptMenu => WaitReason.NativePartyMenu, GameplaySaveScriptWait.FaceDirection => WaitReason.FaceDirection, GameplaySaveScriptWait.NativeFaceSync => WaitReason.NativeFaceSync, GameplaySaveScriptWait.BackgroundAnimation => WaitReason.BackgroundAnimation, GameplaySaveScriptWait.Rotation => WaitReason.Rotation, GameplaySaveScriptWait.NativeTurnCompletion => WaitReason.NativeTurnCompletion, GameplaySaveScriptWait.NativeScriptMovement => WaitReason.NativeScriptMovement, GameplaySaveScriptWait.NativeMovementFlush => WaitReason.NativeMovementFlush, GameplaySaveScriptWait.NativeJump => WaitReason.NativeJump, GameplaySaveScriptWait.PartyJoin => WaitReason.PartyJoin, GameplaySaveScriptWait.PartySplit => WaitReason.PartySplit, GameplaySaveScriptWait.NativeLadderMode3 => WaitReason.NativeLadderMode3, GameplaySaveScriptWait.NativeLadder => WaitReason.NativeLadder, GameplaySaveScriptWait.NativeDoorRequest => WaitReason.NativeDoorRequest, _ => throw new InvalidDataException("Unknown gameplay script wait.") },
                WaitUntil = source.WaitUntil,
                SoundResourceId = source.SoundResourceId ?? 0,
                NativeDoorSlot = source.DoorSlot,
                NativeActorSlot = source.ActorSlot,
                NativeDoorDefaultFrame = source.DefaultResultFrame,
                NativeDefaultReturnAliasDepth = source.NativeDefaultReturnAliasDepth,
                NativePartyRequestPointer = partyPointer,
                NativeDoorSavedResults = source.SavedResults?.Select(NativeScalarValue.Exact).ToArray()
            };
            RestoreGameplayDialogueWait(fiber, source.DialogueWait);
            ValidateGameplayPresentationWait(fiber);
            ValidateGameplayMovementSyncWait(fiber);
            RestoreGameplayMovementIssue(fiber, source.MovementIssue);
            foreach (int value in source.Stack.Reverse())
            {
                fiber.Stack.Push(value);
                fiber.StackExpressions.Push("saved operand");
            }
            RestoreGameplayGlobalCalls(fiber, source.GlobalCalls);
            foreach ((int key, int value) in source.Results)
            {
                fiber.Results.Add(key, NativeScalarValue.Exact(value));
            }
            ValidateGameplayAnimationWait(fiber);
            ValidateNativeWait(fiber);
            ValidateGameplayFaceWait(fiber);
            ValidateGameplayBackgroundAnimationWait(fiber);
            ValidateGameplayTurnWait(fiber);
            restored.Add(fiber);
        }
        Dictionary<long, Fiber> bySequence = restored.ToDictionary(fiber => fiber.Sequence);
        for (int index = 0; index < restored.Count; index++)
        {
            restored[index].Request = saved.Fibers[index].RequestSequence is long request ? bySequence[request] : null;
        }
        foreach (Fiber fiber in restored)
        {
            ValidateGameplayAmbientWait(fiber);
        }
        Dictionary<int, NativeActorOperandMemory> operands = saved.Operands.ToDictionary(item => item.ObjectId, item => new NativeActorOperandMemory(1, item.Words.Select(word => word is int value ? NativeScalarValue.Exact(value) : null).ToArray(), item.SavedDepths.ToArray(), item.LiveDepth));
        Dictionary<int, NativeDoorSchedulerState> doors = saved.Doors.ToDictionary(item => item.ObjectId, item => new NativeDoorSchedulerState(1, item.CurrentSlot, item.CurrentSequence, item.DefaultSequence, item.InitializationSequence, item.RetiredOperation));
        if (operands.Keys.Concat(doors.Keys).Any(id => (uint)id >= actors.Count))
        {
            throw new InvalidDataException("Gameplay script physical frame references an absent actor.");
        }
        ValidateGameplayDialogues(saved, restored);
        Dictionary<int, NativeMemoryValue> cells = EventMemory.Cells.Where(pair => pair.Key >= 2304 || (long)pair.Key + pair.Value.Width <= 1024).ToDictionary();
        foreach (GameplaySaveEventCell local in saved.Locals)
        {
            cells.Add(local.Address, new(local.Width, NativeScalarValue.Exact(local.Value)));
        }
        NativeEventMemory memory = new(NativeEventMemory.CurrentVersion, cells);
        memory.Validate();
        NativeFieldCallbackClock clock = new(1, saved.Clock.Ordinary, saved.Clock.Movie, saved.Clock.Menu, saved.Clock.Loader, saved.Clock.Battle, saved.Clock.Initialization, saved.Clock.RandomBattle, saved.Clock.MenuBattle);
        clock.Validate(saved.Frame);
        foreach (Fiber fiber in restored)
        {
            ValidateStickyDefaultReturn(fiber, actors[fiber.ObjectId], restored, operands.GetValueOrDefault(fiber.ObjectId));
        }
        PublishEventMemory(memory);
        fieldScriptLocals = saved.FieldScriptLocals?.ToArray();
        foreach ((int id, NativeActorOperandMemory values) in operands)
        {
            actors[id].NativeOperandMemory = values;
            actors[id].NativeActorWord398 = saved.Operands.Single(item => item.ObjectId == id).ActorWord398;
        }
        foreach ((int id, NativeDoorSchedulerState values) in doors)
        {
            actors[id].NativeDoorScheduler = values;
        }
        foreach (Fiber fiber in restored)
        {
            BindNativeOperandMemory(fiber);
        }
        ValidateNativePartyMovement(actors, Scene, restored, partyJoin, partySplit);
        RestoreGameplayDoorRequestWaits(restored);
        ValidateGameplayMovement(restored);
        ValidateNativeJumps(actors, Scene, restored);
        ValidateGameplayLaddersMode3(restored);
        ValidateGameplayLadders(restored, saved.UserControl);
        fibers.Clear();
        fibers.AddRange(restored);
        inputPollingFibers.Clear();
        inputPollingObserved = false;
        Frame = saved.Frame;
        accumulatedSeconds = saved.FractionalSeconds;
        sequence = saved.Sequence;
        userControlEnabled = saved.UserControl;
        userControlSequenceDisabled = saved.SequenceControlDisabled;
        backgroundFps = saved.BackgroundFps;
        nameEntity = saved.NameEntity;
        axisStart = saved.InputAxis?.Start ?? InitInputAxisDirection;
        axisTarget = saved.InputAxis?.Target ?? 0;
        axisDuration = saved.InputAxis?.Duration ?? 0;
        axisElapsed = saved.InputAxis?.Elapsed ?? 0;
        InputAxisDirection = saved.InputAxis?.Direction ?? InitInputAxisDirection;
        inputAxisCameraIndex = saved.InputAxis?.CameraIndex ?? 0;
        preparedMovie = saved.PreparedMovie ?? -1;
        CurrentMoviePlayback = null;
        movieProgressExpected = false;
        Scene.FieldCallbackClock = clock;
        Scene.GameplayBattleCallbackBase = clock.BattleCallbacks ?? 0;
        defaultsStarted = true;
        RestoreGameplayDialogues(saved.Dialogues);
    }
}
