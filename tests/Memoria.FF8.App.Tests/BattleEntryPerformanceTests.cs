using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class BattleEntryPerformanceTests
{
    [Fact]
    public void World_entry_keeps_the_dormant_field_until_an_explicit_capture_or_return()
    {
        string? source = Environment.GetEnvironmentVariable("MEMORIA_FF8_WORLD_BATTLE_PUBLICATION_SOURCE");
        string? profile = Environment.GetEnvironmentVariable("MEMORIA_FF8_WORLD_BATTLE_PUBLICATION_PROFILE");
        Assert.SkipUnless(source is not null && File.Exists(source) && profile is not null && Directory.Exists(profile), "An optional standalone pending world battle and its matching resource catalog are required.");
        string directory = TestResources.GameDirectory;
        using GameResourceHost resources = new(directory, TestResources.ArtifactDirectory, watch: false, modLocations: new(profile!, [profile!], profile!, profile!));
        using GameAssets assets = new(directory, resources: resources.Resources);
        GameSession session = new(PlayerStateLoader.Load(source!, directory, sharedAssets: assets));
        Assert.Equal(session.CharacterVitals!.KernelSha256.ToUpperInvariant(), assets.ReadNativeBattleExperienceDefinition().KernelSha256);
        using GameWorld world = new(session, directory, resources: resources.Resources, sharedAssets: assets, modelOverrides: resources);
        world.EnsureField();
        Assert.NotNull(world.WorldScene);
        Assert.NotNull(world.Field);
        Assert.True(world.Events.HasFieldProgram);
        NativeFieldEyeProcess eye = Assert.IsType<NativeFieldEyeProcess>(world.Events.Scene.NativeEyeProcess);
        BattleEncounterOccurrence pending = Assert.IsType<BattleEncounterOccurrence>(session.State.PendingBattleEncounter);
        Assert.Equal(SceneKind.WorldMap, pending.SourceScene);
        long fieldFrame = world.Events.Frame;
        var (entry, music) = PrepareWorldEntry(world, session);
        GameState suspended = session.State;
        JsonElement dormant = Assert.IsType<JsonElement>(suspended.EventState);
        int captures = 0;
        world.Events.PreparingCheckpoint += () => captures++;

        long before = GC.GetAllocatedBytesForCurrentThread();
        world.PublishPreparedBattleEntry(entry);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated < 8 * 1024 * 1024, $"Dormant field publication allocated {allocated} bytes.");
        Assert.Equal(0, captures);
        Assert.Equal(dormant, session.State.EventState!.Value);
        Assert.Same(suspended.World, session.State.World);
        Assert.Equal(suspended.CrtRandom, session.State.CrtRandom);
        Assert.Equal(suspended.GlobalRandom, session.State.GlobalRandom);
        Assert.Equal(suspended.EventRandom, session.State.EventRandom);
        Assert.Same(entry.Battle, world.Battle);
        Assert.Same(music.Receipt, world.Events.Scene.NativeBattleMusicEntry);
        Assert.Equal(0, entry.Battle.NativeHostCallbacks);

        world.ApplyBattleInput(new(BattleInputKind.Tick));
        Assert.Equal(1, entry.Battle.NativeHostCallbacks);
        Assert.Equal(suspended.ExamTimer!.AdvanceCallbacks(NativeTimerCallbackKind.Battle, 1).ClockCalls, session.State.ExamTimer!.ClockCalls);
        Assert.Equal(fieldFrame, world.Events.Frame);
        Assert.Same(eye, world.Events.Scene.NativeEyeProcess);
        Assert.Equal(0, captures);
        GameState snapshot = session.PrepareSnapshot();
        Assert.Equal(1, captures);
        Assert.Equal(session.State.ExamTimer!.ClockCalls, snapshot.ExamTimer!.ClockCalls);
        Assert.Equal(dormant, session.State.EventState!.Value);
        JsonElement savedScene = snapshot.EventState!.Value.GetProperty("Scene");
        JsonSerializerOptions eventJson = new() { IncludeFields = true, Converters = { new JsonStringEnumConverter() } };
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(music.Receipt, eventJson), savedScene.GetProperty("NativeBattleMusicEntry")));
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(world.Events.Scene.MusicProcess, eventJson), savedScene.GetProperty("MusicProcess")));
        JsonElement savedEye = savedScene.GetProperty("NativeEyeProcess");
        Assert.Equal(eye.Version, savedEye.GetProperty("Version").GetInt32());
        Assert.Equal(eye.CrtRandom, savedEye.GetProperty("CrtRandom").Deserialize<NativeCrtRandomState>());
        Assert.Equal(fieldFrame, snapshot.EventState.Value.GetProperty("Frame").GetInt64());

        Assert.Equal(1, snapshot.Battle!.NativeHostCallbacks);
        Assert.Equal(session.State.CrtRandom, snapshot.CrtRandom);
        BattleSession continuation = entry.Battle.ForkForContinuation();
        continuation.Tick();
        world.ApplyBattleInput(new(BattleInputKind.Tick));
        Assert.Equal(2, continuation.NativeHostCallbacks);
        Assert.Equal(continuation.NativeHostCallbacks, entry.Battle.NativeHostCallbacks);
        Assert.Equal(continuation.NativeExamTimer!.ClockCalls, entry.Battle.NativeExamTimer!.ClockCalls);
        Assert.Equal(continuation.PreparedPresentation!.Primitives.LastCommands.SelectMany(command => command.Command.WordSpan.ToArray()), entry.Battle.PreparedPresentation!.Primitives.LastCommands.SelectMany(command => command.Command.WordSpan.ToArray()));

        FinishWorldBattle(world);
        Assert.Null(world.Battle);
        Assert.Null(session.State.PendingBattleEncounter);
        Assert.Single(session.State.AppliedBattleResultIds, id => id == pending.OccurrenceId);
        Assert.Equal(pending, world.Events.Scene.NativeWorldBattleOutcome?.Encounter);
        Assert.Equal(pending.OccurrenceId, session.State.EventState!.Value.GetProperty("Scene").GetProperty("NativeWorldBattleOutcome").GetProperty("Encounter").GetProperty("OccurrenceId").GetString());

        using MemoryStream saved = new();
        session.SaveCompactSnapshot(saved);
        GameSession restoredSession = new(GameSession.Load(saved));
        using GameWorld restored = new(restoredSession, directory, resources: resources.Resources, sharedAssets: assets, modelOverrides: resources);
        restored.EnsureField();
        Assert.Null(restored.Battle);
        Assert.Equal(pending, restored.Events.Scene.NativeWorldBattleOutcome?.Encounter);
        Assert.Single(restoredSession.State.AppliedBattleResultIds, id => id == pending.OccurrenceId);
        Assert.Equal(world.Events.Frame, restored.Events.Frame);
        Assert.Equal(world.Events.Scene.NativeEyeProcess!.CrtRandom, restored.Events.Scene.NativeEyeProcess!.CrtRandom);
        Assert.Equal(session.State.CrtRandom, restoredSession.State.CrtRandom);
    }

    [Fact]
    public void Field_entry_publishes_the_current_field_checkpoint()
    {
        const ushort formation = 87;
        string directory = TestResources.GameDirectory;
        using GameAssets assets = new(directory);
        GameSession session = new(ExpandedBattleEffectMatrixTests.PrepareField(directory, assets.ReadColdProcessNativeBattleMemory()));
        session.SetExamTimer(session.ExamTimer!.SetRemaining(600));
        using GameWorld world = new(session, directory, sharedAssets: assets);
        ExpandedBattleInstalledEntry.Prepare(world, session, current => current.SetCharacterVitals(current.CharacterVitals!.RebuildParty().Rest()), formation, allies: 3, additionalEnemies: 0);
        GameWorld.AutoPlayBattleAdmission admission = world.CaptureAutoPlayBattleAdmission();
        Assert.Equal(SceneKind.Field, admission.Occurrence.SourceScene);
        GameWorld.PreparedBattleEntry entry = world.PrepareBattleEntry(formation, admission.Flags, 17, session.State.GameplayPreferences.AtbMode);
        int captures = 0;
        world.Events.PreparingCheckpoint += () => captures++;

        world.PublishPreparedBattleEntry(entry);

        Assert.Equal(1, captures);
        Assert.Equal(formation, session.State.EventState!.Value.GetProperty("Scene").GetProperty("NativeBattleMusicEntry").GetProperty("Encounter").GetUInt16());
        Assert.Same(entry.Battle, world.Battle);
    }

    private static (GameWorld.PreparedBattleEntry Entry, NativeBattleMusicEntryPreparation Music) PrepareWorldEntry(GameWorld world, GameSession session)
    {
        int encounter = session.State.PendingBattleEncounter!.Formation;
        ushort flags = world.CaptureBattleEntryFlags();
        world.CreateBattleEntryTransition();
        NativeBattleMusicEntryPreparation music = world.BeginBattleEntryMusic(encounter, flags);
        return (world.PrepareCommittedBattleEntry(encounter, flags, 17, session.State.GameplayPreferences.AtbMode, music), music);
    }

    private static void FinishWorldBattle(GameWorld world)
    {
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        for (int callback = 0; callback < 2400 && !battle.CanReturnToField; callback++)
        {
            if (battle.Outcome == BattleOutcome.Active && battle.NativeEntryReady && battle.Combatants.FirstOrDefault(actor => actor.IsPlayer && battle.CanChoosePlayerCommand(actor.Id)) is { } actor && battle.Combatants.FirstOrDefault(target => !target.IsPlayer && target.IsActive && target.IsAlive) is { } target)
            {
                world.ApplyBattleInput(new(BattleInputKind.Attack, ActorId: actor.Id, TargetId: target.Id) { ForcePhysical = true });
            }
            world.ApplyBattleInput(new(BattleInputKind.Tick));
        }
        Assert.Equal(BattleOutcome.Victory, battle.Outcome);
        Assert.True(battle.CanReturnToField);
        world.ApplyBattleInput(new(BattleInputKind.Return));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RemasteredWorldEntryWarmsSelectedGuardianFromItsNativeMemoryOwner(bool fullMagicStock)
    {
        string? source = Environment.GetEnvironmentVariable("MEMORIA_FF8_WORLD_BATTLE_WARMUP_SOURCE");
        Assert.SkipUnless(source is not null && File.Exists(source), "An optional standalone Remastered world save with Diablos junctioned is required.");
        string directory = TestResources.GameDirectory;
        using GameAssets assets = new(directory);
        Assert.Equal(GameDataEdition.Remastered, assets.Resources.Source.Edition);
        GameSession session = new(PlayerStateLoader.Load(source!, directory, sharedAssets: assets));
        using GameWorld world = new(session, directory, sharedAssets: assets);
        world.EnsureField();
        ushort[] stockedEffects = [];
        if (fullMagicStock)
        {
            world.ConfigureGameplayPreferences(session.State.GameplayPreferences with { SharedMagicStock = false });
            stockedEffects = GivePartyFullMagicStock(session, world.BattleResources);
        }
        WorldMapScene activeWorld = Assert.IsType<WorldMapScene>(world.WorldScene);
        while (activeWorld.State.Frame < 93)
        {
            Assert.True(world.Apply(new(PlayerActionKind.Wait)).Accepted);
        }
        for (int step = 0; step < 180 && !world.HasPendingBattle; step++)
        {
            Assert.True(world.Apply(new(PlayerActionKind.Move, Horizontal: 1)).Accepted);
        }

        BattleEncounterOccurrence pending = Assert.IsType<BattleEncounterOccurrence>(session.State.PendingBattleEncounter);
        Assert.Equal(593, pending.Formation);
        ushort flags = world.CaptureBattleEntryFlags();
        NativeBattleMusicEntryPreparation music = world.BeginBattleEntryMusic(pending.Formation, flags);
        var (entry, enqueued) = await Task.Run(() =>
        {
            GameWorld.PreparedBattleEntry prepared = world.PrepareCommittedBattleEntry(pending.Formation, flags, 4, session.State.GameplayPreferences.AtbMode, music);
            BattleDefinition definition = prepared.Battle.ReadDefinition();
            long enqueued = Stopwatch.GetTimestamp();
            InstalledBattlePresentation.PrepareActionResources(prepared.Battle, definition, assets);
            if (fullMagicStock)
            {
                BattleScenePresentation scene = new(world.BattleResources, definition);
                _ = scene.PrepareEntryTextures(definition.StageId!.Value, filtering: false, useGpu: false, out _);
            }
            return (prepared, enqueued);
        });
        Assert.Null(world.Battle);
        Assert.Equal(0, entry.Battle.NativeHostCallbacks);
        if (!fullMagicStock)
        {
            Assert.Contains(entry.Battle.Combatants, actor => actor.IsPlayer && actor.EquipmentIds.Contains(5));
        }
        world.PublishPreparedBattleEntry(entry);
        entry.Battle.AdvanceNativeGraphicsPresentation(BattlePresentationTiming.ElapsedForCallbacks(1));
        world.SynchronizeBattlePresentation();
        Assert.Equal(1, entry.Battle.NativeHostCallbacks);
        ExpandedBattleInstalledEntry.WaitForEntry(world, entry.Battle);
        var before = assets.ObserveBattleEffectBindings();
        TestContext.Current.TestOutputHelper?.WriteLine($"Party ready {Stopwatch.GetElapsedTime(enqueued).TotalMilliseconds:F3} ms after enqueue, with {before.ResidentCount} prepared bindings.");
        if (fullMagicStock)
        {
            Assert.Equal(3, entry.Battle.Combatants.Count(actor => actor.IsPlayer && actor.IsActive && actor.MagicStocks.Count == 32));
            Assert.True(stockedEffects.Length > 16);
            foreach (ushort effect in stockedEffects)
            {
                Assert.Equal(effect, assets.ReadBattleEffectBinding(effect).Effect);
            }
            var stocked = assets.ObserveBattleEffectBindings();
            Assert.Equal(before.Misses, stocked.Misses);
            Assert.Equal(before.Hits + stockedEffects.Length, stocked.Hits);
            return;
        }
        NativeBattleEffectBinding binding = assets.ReadBattleEffectBinding(325);
        var after = assets.ObserveBattleEffectBindings();
        Assert.Equal(before.Misses, after.Misses);
        Assert.Equal(before.Hits + 1, after.Hits);
        Assert.NotNull(binding.Diablos325Resources);
        Assert.Equal(assets.NativeExecutableHash, binding.Diablos325Resources.Vibration.SourceHash);
        Assert.Same(binding, assets.ReadBattleEffectBinding(325));
    }

    private static ushort[] GivePartyFullMagicStock(GameSession session, BattleAssets assets)
    {
        BattleActionDefinition[] spells = assets.ActionDefinitions.Where(action => action is { Ability: BattleAbility.Magic, Available: true, Id: >= 1 and <= 56, NativeAction.MagicId: > 0 }).DistinctBy(action => action.Id).ToArray();
        NativeCharacterVitals vitals = Assert.IsType<NativeCharacterVitals>(session.State.CharacterVitals);
        byte magic = checked((byte)(20 + vitals.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)2)));
        byte guardian = checked((byte)(20 + vitals.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)3)));
        byte draw = checked((byte)(20 + vitals.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)6)));
        NativeCharacterVital[] records = vitals.Records.ToArray();
        for (int row = 0; row < 3; row++)
        {
            NativeMagicStock[] stock = Enumerable.Range(0, 32).Select(slot => new NativeMagicStock(checked((byte)spells[(row * 18 + slot) % spells.Length].Id), 100)).ToArray();
            ushort hp = (ushort)Math.Max(100, (int)records[row].HitPoints.Minimum);
            records[row] = records[row] with
            {
                MemberFlags = (ushort)(records[row].MemberFlags | 1),
                HitPoints = new(hp, hp),
                MagicInventory = stock,
                Junction = records[row].Junction with { Commands = (uint)(magic | guardian << 8 | draw << 16) }
            };
        }
        session.SetCharacterVitals(vitals with { Records = records, CombatParty = [0, 1, 2], MagicSystem = vitals.MagicSystem with { RecordZeroExtension = [] } });
        return spells.Select(action => action.NativeAction!.MagicId).Distinct().ToArray();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Standalone_field_enters_battle_and_preserves_its_first_callback(bool prepareOnWorker)
    {
        string? source = Environment.GetEnvironmentVariable("MEMORIA_FF8_BATTLE_ENTRY_SNAPSHOT");
        Assert.SkipUnless(source is not null && File.Exists(source), "An optional standalone before battle entry is required.");
        long started = Stopwatch.GetTimestamp();
        GameSession session = new(GameSession.Load(source!));
        using GameWorld world = new(session, TestResources.GameDirectory);
        world.EnsureField();
        double loadMilliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        for (int tick = 0; tick < 1500 && !world.HasPendingBattle; tick++)
        {
            DialogueState? dialogue = world.Events.CurrentDialogue;
            PlayerAction input = dialogue?.FirstChoice is int choice ? new(PlayerActionKind.Choose, choice) : dialogue is { CanConfirm: true } ? new(PlayerActionKind.Confirm) : world.Events.NextTrigger.Kind == PlayerTriggerKind.Playable ? new(PlayerActionKind.Move, Vertical: -1) : new(PlayerActionKind.Wait);
            world.Apply(input);
        }
        Assert.True(world.HasPendingBattle);
        Assert.Null(world.Battle);
        long fieldFrame = world.Events.Frame;
        string? evidence = Environment.GetEnvironmentVariable("MEMORIA_FF8_NATIVE_PRODUCTION_EFFECT_EVIDENCE");
        string mode = prepareOnWorker ? "worker" : "synchronous";
        string id = "entry-" + mode + "-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff");
        session.SetEventState(world.Events.Capture());
        NativeBattleProductionEffectAdmissionTests.Publish(evidence, id + "-before-battle", session.State);
        started = Stopwatch.GetTimestamp();
        long allocated = GC.GetTotalAllocatedBytes();
        if (prepareOnWorker)
        {
            ushort flags = world.CaptureBattleEntryFlags();
            NativeBattleEntryTransition transition = world.CreateBattleEntryTransition();
            int entryMusicReceipts = 0;
            world.Events.AudioCommandExecuted += command =>
            {
                if (command is NativeBattleMusicEntryReceipt)
                {
                    entryMusicReceipts++;
                }
            };
            NativeBattleMusicEntryPreparation music = world.BeginBattleEntryMusic(session.State.PendingBattleEncounter!.Formation, flags);
            Assert.Equal(1, entryMusicReceipts);
            GameState suspended = session.State;
            JsonElement vm = world.Events.Capture();
            Assert.Throws<InvalidOperationException>(() => world.PrepareCommittedBattleEntry(suspended.PendingBattleEncounter!.Formation, flags, 0, suspended.GameplayPreferences.AtbMode, music with { Receipt = music.Receipt with { } }));
            GameWorld.PreparedBattleEntry entry = await Task.Run(() => world.PrepareCommittedBattleEntry(suspended.PendingBattleEncounter!.Formation, flags, 0, suspended.GameplayPreferences.AtbMode, music));
            Assert.Null(world.Battle);
            Assert.Same(suspended, session.State);
            Assert.True(JsonElement.DeepEquals(vm, world.Events.Capture()));
            Assert.Equal(0, entry.Battle.NativeHostCallbacks);
            Assert.Equal(82, transition.CompletionCounter);
            world.PublishPreparedBattleEntry(entry);
            Assert.Equal(1, entryMusicReceipts);
            Assert.Same(music.Receipt, world.Events.Scene.NativeBattleMusicEntry);
        }
        else
        {
            world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: session.State.GameplayPreferences.AtbMode, NativeSeed: 0));
        }
        double startMilliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        long startBytes = GC.GetTotalAllocatedBytes() - allocated;
        BattleSession active = world.Battle!;
        started = Stopwatch.GetTimestamp();
        BattleScenePresentation scene = new(world.BattleResources, active.Capture().Definition);
        double sceneMilliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        started = Stopwatch.GetTimestamp();
        active.AdvanceNativeGraphicsPresentation(TimeSpan.FromTicks((TimeSpan.TicksPerSecond + 29) / 30), TimeSpan.Zero);
        world.SynchronizeBattlePresentation();
        double callbackMilliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        Assert.Equal(fieldFrame, world.Events.Frame);
        Assert.Equal(1, active.NativeHostCallbacks);
        world.CaptureBattleState();
        session.SetEventState(world.Events.Capture());
        NativeBattleProductionEffectAdmissionTests.Publish(evidence, id + "-measurement", new { LoadMilliseconds = loadMilliseconds, StartMilliseconds = startMilliseconds, StartBytes = startBytes, SceneMilliseconds = sceneMilliseconds, CallbackMilliseconds = callbackMilliseconds });
        NativeBattleProductionEffectAdmissionTests.Publish(evidence, id + "-first-callback", session.State);
        using GameWorld restored = new(new GameSession(JsonSerializer.Deserialize<GameState>(JsonSerializer.Serialize(session.State))!), TestResources.GameDirectory);
        restored.EnsureField();
        active.AdvanceNativeGraphicsPresentation(TimeSpan.FromTicks((TimeSpan.TicksPerSecond + 29) / 30), TimeSpan.Zero);
        restored.Battle!.AdvanceNativeGraphicsPresentation(TimeSpan.FromTicks((TimeSpan.TicksPerSecond + 29) / 30), TimeSpan.Zero);
        world.SynchronizeBattlePresentation();
        restored.SynchronizeBattlePresentation();
        Assert.Equal(JsonSerializer.Serialize(active.Capture()), JsonSerializer.Serialize(restored.Battle.Capture()));
    }
}
