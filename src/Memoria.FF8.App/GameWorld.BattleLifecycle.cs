using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class GameWorld
{
    private bool observingBattle;

    private void ObservePendingBattle()
    {
        if (observingBattle)
        {
            return;
        }
        observingBattle = true;
        try
        {
            ObserveBattleOccurrence();
            if (Events.PendingHostedBattle is { Backend: NativeBattleBackend.AutomaticVictory } && session.State.PendingBattleEncounter is { } occurrence)
            {
                BattleResult result = CaptureAutomaticBattleOutcome(occurrence);
                Events.ReturnFromHostedBattle(0, () => ApplyBattleResult(occurrence, result));
            }
        }
        finally
        {
            observingBattle = false;
        }
    }

    private void ObserveBattleOccurrence()
    {
        if (session.State.PendingBattleEncounter is not null || battle?.Outcome == BattleOutcome.Defeat)
        {
            return;
        }
        NativeBattleCompletion? scripted = Events.PendingHostedBattle;
        RandomEncounterRequest? random = session.State.RandomEncounters?.Pending;
        if (scripted is null && random is null)
        {
            return;
        }
        CancelGatewayPreparation();
        int formation = scripted?.Encounter ?? random!.Formation;
        SceneKind scene = scripted is null ? random!.Scene : SceneKind.Field;
        int field = scripted?.FieldId ?? random!.FieldId;
        long frame = scripted?.Frame ?? random!.Frame;
        string source = scripted?.ProgramHash ?? random!.SourceHash;
        ScriptedBattleOwner? owner = scripted is null ? null : new(scripted.FieldId, scripted.ObjectId, scripted.ScriptId, scripted.Operation, scripted.Flags, scripted.ProgramHash);
        BattleEncounterOccurrence occurrence = new(Guid.NewGuid().ToString("N"), formation, BattleResources.FormationSourceHash(formation), scene, field, frame, source, owner);
        if (scene == SceneKind.WorldMap)
        {
            RecordNativeWorldBattleDeparture(random!);
        }
        session.SetPendingBattleEncounter(occurrence);
    }

    private void CompleteBattle(BattleSession active, IReadOnlyDictionary<int, int>? guardianForceLearning = null)
    {
        using DiagnosticHostPhaseTiming.Scope timing = HostPhaseTiming?.Measure(DiagnosticHostPhase.BattleReturn) ?? default;
        BattleEncounterOccurrence occurrence = session.State.PendingBattleEncounter ?? throw new InvalidOperationException("A live battle has no owned encounter occurrence.");
        RequireNativeBattleReturnBranch(occurrence.SourceScene, occurrence.ScriptedOwner is not null);
        PublishBattleSnapshot(active);
        BattleSnapshot completed = session.CompleteLiveBattle();
        BattleResult result = CaptureBattleOutcome(active, occurrence, completed);
        PublishBestiaryObservation(active);
        if (occurrence.SourceScene == SceneKind.Field && (active.NativeResult is 2 or 4 || active.NativeResult == 1 && Events.ReadNativeDefeatReturnBranch4706B0().ResumePreviousScene) && Events.NativeRuntimeProfile?.ExecutableHash != assets.NativeRuntimeProfile?.ExecutableHash)
        {
            CompleteBattleProfileHandoff(active, occurrence, result, guardianForceLearning);
            return;
        }
        if (active.NativeResult == 1 && !Events.ReadNativeDefeatReturnBranch4706B0().ResumePreviousScene)
        {
            int callbacks = checked((int)(ReadExecutedBattleCallbacks(active)));
            NativeBattleAbandonment abandoned = occurrence.SourceScene == SceneKind.Field
                ? Events.CaptureNativeBattleAbandonment(occurrence, callbacks)
                : new(occurrence, Events.ReadNativeDefeatReturnBranch4706B0(), active.EntryClockCalls ?? throw new NotSupportedException("World defeat requires its actual entry clock."), session.ExamTimer!.ClockCalls, callbacks);
            abandoned.Validate();
            Events.RequireNativeBattleAbandonment(abandoned);
            ApplyBattleResult(occurrence, result, guardianForceLearning);
            Events.CommitNativeBattleAbandonment(abandoned);
            session.EnterNativeDefeatField75(abandoned);
            battle = null;
            worldScene?.Dispose();
            worldScene = null;
            if (session.State.NativeBattleMemory?.ModelCpuResources?.Cpu.EffectiveLayout.ExecutableHash != assets.NativeExecutableHash)
            {
                ReconstructCompletedBattleRuntime(occurrence);
            }
            BeforeFieldAllocation?.Invoke(this);
            LoadField(75, null, null);
            return;
        }
        if (occurrence.SourceScene == SceneKind.WorldMap)
        {
            bool menuBattle = Events.PendingMenuBattle is not null;
            NativeWorldBattleOutcome physical = new(occurrence, active.NativeResult!.Value, active.EntryClockCalls ?? throw new NotSupportedException("World outcome requires its actual entry clock."), session.ExamTimer!.ClockCalls) { DefeatBranch = active.NativeResult == 1 ? Events.ReadNativeDefeatReturnBranch4706B0() : null };
            Events.RequireNativeWorldBattleOutcome(physical);
            (PreparedWorldEntry preparedWorld, Action publishWorld) = PrepareNativeWorldBattleReturn(active, occurrence, ProjectBattleResult(result).CharacterVitals);
            using (preparedWorld)
            {
                ApplyBattleResult(occurrence, result, guardianForceLearning);
                publishWorld();
            }
            Events.PublishNativeWorldBattleOutcome(physical);
            PublishEventProcess();
            if (Events.HasFieldProgram && session.State.DepartingFieldState is not null)
            {
                session.SetDepartingFieldState(Events.Capture());
            }
            if (menuBattle)
            {
                Events.ReturnFromNativeMenuBattle(checked((int)(ReadExecutedBattleCallbacks(active))), active.NativeResult!.Value, () => { });
                PublishEventProcess();
                if (Events.HasFieldProgram && session.State.DepartingFieldState is not null)
                {
                    session.SetDepartingFieldState(Events.Capture());
                }
            }
            else
            {
                RandomEncounterSessionState encounters = session.State.RandomEncounters ?? throw new InvalidOperationException("World outcome lost its playthrough owner.");
                session.SetRandomEncounters(encounters with { Pending = null });
            }
            CompleteWorldBattleProfileHandoff(occurrence);
            return;
        }
        NativeBattleRetainedMemory? reloadedMemory = null;
        NativeBattleFieldResourceReloadResult? registration = null;
        FieldAssets? reloadedField = null;
        if (occurrence.SourceScene == SceneKind.Field)
        {
            using DiagnosticHostPhaseTiming.Scope registrationTiming = HostPhaseTiming?.Measure(DiagnosticHostPhase.BattleFieldRegistration) ?? default;
            FieldAssets currentField = Field ?? throw new NotSupportedException("Native kind3 requires its current original field resources.");
            NativeBattleRetainedMemory retained = session.State.NativeBattleMemory ?? throw new NotSupportedException("Native kind3 requires its actual retained battle process memory.");
            registration = Events.ExecuteNativeBattleFieldResourceReload(currentField.NativeRegistration ?? throw new NotSupportedException("Native kind3 requires the current original field ONE/MCH registration inputs."), active.NativeResult ?? throw new InvalidOperationException("Active battle has no native return result."), retained, result.NativeCrtRandomAfter);
            reloadedMemory = registration.Memory;
            Events.ValidateNativeBattleFieldRegistrationMemory(reloadedMemory);
            reloadedField = assets.BindNativeRegisteredTextures(currentField, Events.Scene.NativeFieldRegistration ?? throw new InvalidDataException("Native kind3 did not publish its actual registered field resource addresses."), reloadedMemory.EffectMemory?.Textures ?? throw new NotSupportedException("Native kind3 requires its retained texture memory."), reloadedMemory.FieldTextureAnimations);
            _ = Events.RequireNativeBattleFieldReload(active.NativeResult ?? throw new InvalidOperationException("Active battle has no native return result."));
        }
        if (Events.PendingMenuBattle is not null)
        {
            Events.ReturnFromNativeMenuBattle(checked((int)(ReadExecutedBattleCallbacks(active))), active.NativeResult!.Value, () =>
            {
                ApplyBattleResult(occurrence, result, guardianForceLearning);
                EventEngine.PreparedNativeBattleFieldReturn prepared = Events.PrepareNativeBattleFieldReturn(active.NativeMusicProcess ?? throw new NotSupportedException("Native menu battle return requires its live physical music owner."), active.EntryFlags, active.NativeResult!.Value, BattleMusicEntryResources, reloadedMemory, registration?.CrtRandomBefore, registration?.CrtRandomAfter);
                Events.CommitNativeBattleFieldReturn(prepared);
            });
            PublishReloadedBattleField(reloadedField!);
            //471F70 follows the kind3 resume tail with a complete4767B0 field callback.
            Events.Step();
        }
        else if (occurrence.ScriptedOwner is not null)
        {
            Events.ReturnFromInteractiveBattle(checked((int)(ReadExecutedBattleCallbacks(active))), () =>
            {
                ApplyBattleResult(occurrence, result, guardianForceLearning);
                EventEngine.PreparedNativeBattleFieldReturn prepared = Events.PrepareNativeBattleFieldReturn(active.NativeMusicProcess ?? throw new NotSupportedException("Native battle return requires its live physical music owner."), active.EntryFlags, active.NativeResult!.Value, BattleMusicEntryResources, reloadedMemory, registration?.CrtRandomBefore, registration?.CrtRandomAfter);
                Events.CommitNativeBattleFieldReturn(prepared);
            }, active.NativeResult!.Value);
            PublishReloadedBattleField(reloadedField!);
        }
        else
        {
            Events.ReturnFromNativeRandomFieldBattle(checked((int)(ReadExecutedBattleCallbacks(active))), active.NativeResult!.Value, () =>
            {
                ApplyBattleResult(occurrence, result, guardianForceLearning);
                EventEngine.PreparedNativeBattleFieldReturn prepared = Events.PrepareNativeBattleFieldReturn(active.NativeMusicProcess ?? throw new NotSupportedException("Native battle return requires its live physical music owner."), active.EntryFlags, active.NativeResult.Value, BattleMusicEntryResources, reloadedMemory, registration?.CrtRandomBefore, registration?.CrtRandomAfter);
                Events.CommitNativeBattleFieldReturn(prepared);
            });
            PublishReloadedBattleField(reloadedField!);
            RandomEncounterSessionState encounters = session.State.RandomEncounters ?? throw new InvalidOperationException("Random outcome lost its playthrough owner.");
            session.SetRandomEncounters(encounters with { Pending = null });
            //Release the encounter owner before the resumed callback checks for a pending battle.
            Events.Step();
        }
    }

    /// <summary>Receives what each finished battle revealed for the Bestiary; it must not affect the battle return.</summary>
    internal Action<BestiaryBattleObservation>? BestiaryObserved { get; set; }

    private void PublishBestiaryObservation(BattleSession active)
    {
        if (BestiaryObserved is not { } observed)
        {
            return;
        }
        try
        {
            BestiaryBattleObservation observation = active.ObserveBestiary();
            if (!observation.IsEmpty)
            {
                observed(observation);
            }
        }
        catch (Exception exception) when (exception is InvalidDataException or NotSupportedException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"bestiary observation skipped: {exception.Message}");
        }
    }

    internal static void RequireNativeBattleReturnBranch(SceneKind source, bool scripted)
    {
        if (source is not (SceneKind.Field or SceneKind.WorldMap) || source == SceneKind.WorldMap && scripted)
        {
            throw new NotSupportedException("Native world battle return requires its actual world reload/music producer before outcomes can be published.");
        }
    }

    private void CompleteNativeBattleIfReady()
    {
        if (diagnosticBattle is not null || IsEffectComponentPreview)
        {
            return;
        }
        if (battle is { } active &&
            (active.ReturnsAfterVictoryWithoutResults || active.Outcome == BattleOutcome.Defeat || active.Outcome == BattleOutcome.ScriptedExit && !active.CanReturnToField))
        {
            CompleteBattle(active);
            battle = null;
            PublishBattleSnapshot(null);
        }
    }

    private void PublishReloadedBattleField(FieldAssets field)
    {
        Field = field;
        fieldPaletteSlots = new();
        renderer = CreateFieldRenderer(field, renderWidth, renderHeight);
        ResetFieldPresentation();
    }

    private void CompleteBattleProfileHandoff(BattleSession active, BattleEncounterOccurrence occurrence, BattleResult result, IReadOnlyDictionary<int, int>? guardianForceLearning)
    {
        GameSession sourceSession = new(session.PrepareSnapshot() with { Battle = null });
        using GameWorld source = new(sourceSession, assets.GameDirectory, resources: resources, sharedAssets: assets, readSceneMods: readSceneMods, modelOverrides: modelOverrides, readGameplayPolicy: readGameplayPolicy, applyEncounterMods: applyEncounterMods, legacyGameplayProjection: true);
        Action? publishVisitors = null;
        if (visitingWorlds is { } worlds)
        {
            source.visitingWorlds = worlds with { Commit = next => publishVisitors = () => worlds.Commit(next) };
        }
        source.EnsureField();
        source.ApplyBattleResult(occurrence, result, guardianForceLearning, admittedDefinition: active.ReadDefinition());
        if (occurrence.ScriptedOwner is null && source.Events.PendingMenuBattle is null)
        {
            RandomEncounterSessionState encounters = sourceSession.State.RandomEncounters ?? throw new InvalidOperationException("Random outcome lost its playthrough owner.");
            sourceSession.SetRandomEncounters(encounters with { Pending = null });
        }
        NativeBattleMusicReturnReceipt music = source.Events.CommitGameplayBattleFieldReturnTransport(active.NativeMusicProcess ?? throw new NotSupportedException("Gameplay battle return requires its live music transport."), active.EntryFlags, active.NativeResult!.Value, source.BattleMusicEntryResources);
        sourceSession.ActivateNativeFieldMemory();
        int callbacks = checked((int)(ReadExecutedBattleCallbacks(active)));
        PreparedBattleProfileHandoff prepared = PrepareBattleProfileHandoff(source, callbacks, active.NativeResult.Value);
        BattleRewardSummary? rewards = source.LastBattleRewards;
        PublishBattleProfileHandoff(prepared);
        publishVisitors?.Invoke();
        LastBattleRewards = rewards;
        Events.PublishGameplayBattleFieldReturnAudio(music);
        Events.Step();
    }
}
