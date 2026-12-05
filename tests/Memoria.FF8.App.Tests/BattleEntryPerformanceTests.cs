using System.Diagnostics;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class BattleEntryPerformanceTests
{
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
                _ = scene.PrepareEntryTextures(definition.StageId!.Value, filtering: false, useGpu: false);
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
