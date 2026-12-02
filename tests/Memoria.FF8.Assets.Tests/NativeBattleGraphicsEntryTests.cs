using static Memoria.FF8.Tests.NativeBattleTypedFixture;
using System.Collections.Immutable;
using System.Text.Json;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleGraphicsEntryTests
{
    [Theory]
    [InlineData(94)]
    [InlineData(512)]
    public void Installed_stage_camera_and_model_entry_resume_together_before_the_real_barrier(int encounterId)
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleEncounter encounter = assets.LoadEncounter(encounterId);
        BattleSession battle = Create(game, assets, encounter.Enemies.First().ModelId, formation: encounter);
        battle.Tick();
        BattleSession restored = battle.ForkForContinuation();
        for (int callback = 0; callback < 1200 && !battle.NativeEntryReady; callback++)
        {
            battle.Tick();
            restored.Tick();
            Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
            Assert.Equal(battle.Presentation!.Graphics.EntryLifecycle, restored.Presentation!.Graphics.EntryLifecycle);
            Assert.Equal(battle.Presentation.Graphics.Callback, restored.Presentation.Graphics.Callback);
        }
        Assert.True(battle.NativeEntryReady);
        AssertOwnedEnemyResources(battle);
        AssertOwnedEnemyResources(restored);
        Assert.Equal(0, battle.Presentation!.NativeCameraTaskMask);
        Assert.Equal(0, battle.Frame);
    }

    [Fact]
    public void OriginalBalambAndIfritEntryProgramsResumeTheirModelsWhileTurnBasedGameplayWaits()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        foreach (int model in assets.LoadEncounter(512).Enemies.Select(enemy => enemy.ModelId).Append(61).Distinct())
        {
            BattleSession battle = Create(game, assets, model, formation: assets.LoadEncounter(model == 61 ? 94 : 512));
            Assert.Throws<InvalidOperationException>(() => battle.QueueAttack("party-0", "enemy"));
            Assert.Equal(0ul, battle.Capture().NativeGlobalRandomCalls);
            battle.Tick();
            Assert.False(battle.Presentation!.Graphics.EntryReady);
            Assert.Equal(0, battle.Frame);
            string saved = JsonSerializer.Serialize(battle.Capture());
            BattleSession restored = battle.ForkForContinuation();
            Assert.Equal(saved, JsonSerializer.Serialize(restored.Capture()));
            for (int callback = 0; callback < 200 && !battle.Presentation!.Graphics.EntryReady; callback++)
            {
                battle.Tick();
                restored.Tick();
                Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
            }
            Assert.True(battle.Presentation!.Graphics.EntryReady);
            Assert.True(battle.Capture().NativeGlobalRandomCalls >= 13);
            Assert.Equal((byte)255, battle.Presentation!.Graphics.EntryBarrierCompletion);
            Assert.All(ReadOriginalModelCells(battle.Presentation!.Graphics).Where(row => (row.Flags0 & 2) != 0), row => Assert.Equal((byte)0, row.Kind5));
            Assert.Equal(0, battle.Frame);
        }
    }

    [Fact]
    public void HeadlessEntryDoesNotAdvanceGameplayOrAtbBeforeItsActualBarrierCompletes()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleSession battle = Create(game, assets, 61, ready: false);
        for (int callback = 0; callback < 200 && !battle.NativeEntryReady; callback++)
        {
            battle.Tick();
            if (!battle.NativeEntryReady)
            {
                Assert.Equal(0, battle.Frame);
                Assert.All(battle.Combatants, actor => Assert.Equal(0, actor.Atb));
            }
        }
        Assert.True(battle.NativeEntryReady);
        Assert.Equal(0, battle.Frame);
        if (Environment.GetEnvironmentVariable("MEMORIA_FF8_NATIVE_GRAPHICS_ENTRY_OUTPUT") is string output)
        {
            string path = Path.GetFullPath(output);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using FileStream stream = new(path, FileMode.CreateNew, FileAccess.Write);
            JsonSerializer.Serialize(stream, battle.Capture());
        }
    }

    [Fact]
    public void OriginalHostPumpAdvancesRawAtbFourTimesAndKeepsGraphicsAliveAtReadyDecision()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleSession battle = Create(game, assets, 61, ready: false, mode: BattleAtbMode.Normal, configure: definition => definition with
        {
            NativeClockRules = new(10),
            NativeBattleSpeed = 2,
            Combatants = definition.Combatants.Select(actor => actor with { Speed = 1 }).ToArray()
        });
        for (int callback = 0; callback < 200 && !battle.NativeEntryReady; callback++)
        {
            battle.Tick();
        }
        Assert.True(battle.NativeEntryReady);
        Assert.Equal(0, battle.Frame);
        //Case3 admits the first post-graphics service; the previous three pre-services still see C2=0.
        Assert.All(battle.Combatants, actor => Assert.Equal(31, actor.NativeAtb!.Current));
        battle.Tick();
        Assert.All(battle.Combatants, actor => Assert.Equal(155, actor.NativeAtb!.Current));
        BattleSnapshot snapshot = battle.CaptureForContinuation();
        BattleCombatantSnapshot[] actors = snapshot.Combatants.ToArray();
        actors[0] = actors[0] with { NativeAtb = new(12000, 11990), Atb = 9991 };
        battle = RestoreBattle(snapshot with { Combatants = actors });
        battle.SetMode(BattleAtbMode.TurnBased);
        long beforeFrame = battle.Frame;
        long beforeGraphics = battle.Presentation!.Graphics.Callback;
        battle.Tick();
        Assert.Equal(12000, battle.Combatants[0].NativeAtb!.Current);
        Assert.All(battle.Combatants.Skip(1), actor => Assert.Equal(186, actor.NativeAtb!.Current));
        // The automatic logical ATB step owns one Frame increment before the waiting decision.
        long readyFrame = beforeFrame + 1;
        Assert.Equal(readyFrame, battle.Frame);
        BattleSession restored = battle.ForkForContinuation();
        for (int frame = 0; frame < 4; frame++)
        {
            battle.Tick();
            restored.Tick();
        }
        Assert.Equal(readyFrame, battle.Frame);
        Assert.Equal(beforeGraphics + 5, battle.Presentation!.Graphics.Callback);
        Assert.All(battle.Combatants.Skip(1), actor => Assert.Equal(186, actor.NativeAtb!.Current));
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    [Theory]
    [InlineData(BattleAtbMode.Normal)]
    [InlineData(BattleAtbMode.TurnBased)]
    public void Initially_full_native_gauges_admit_party_commands_and_wait_menu_stops_atb(BattleAtbMode mode)
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleSession battle = Create(game, assets, 61, mode: mode, configure: definition => definition with
        {
            NativeClockRules = new(10),
            NativeBattleSpeed = 2,
            NativeSavedOptions = 1,
            Combatants = definition.Combatants.Select(actor => actor with { Speed = 1 }).ToArray()
        });
        for (int callback = 0; callback < 200 && !battle.NativeEntryReady; callback++)
        {
            battle.Tick();
        }
        Assert.True(battle.NativeEntryReady);
        Assert.Equal(new[] { "party-0", "party-3", "party-4" }, battle.ReadyPlayerCommandOrder.Select(actor => actor.Id));
        battle.Tick();
        Assert.Equal(new[] { "party-0", "party-3", "party-4" }, battle.ReadyPlayerCommandOrder.Select(actor => actor.Id));
        Assert.Equal(0u, battle.Presentation!.Graphics.UiServices!.ReadyMask);
        Assert.Empty(battle.Presentation.Graphics.UiServices.Commands.Queue);
        battle.OpenNativeActionMenu();
        Assert.Equal((sbyte)2, battle.Presentation.Graphics.UiServices.Menu957);
        Assert.NotEqual(0, battle.Presentation.Graphics.UiServices.Flags942 & 0x10);
        int gauge = battle.Combatants[3].NativeAtb!.Current;
        BattleSession restored = battle.ForkForContinuation();
        battle.Tick();
        restored.Tick();
        Assert.Equal(gauge, battle.Combatants[3].NativeAtb!.Current);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
        battle.CloseNativeActionMenu();
        Assert.Equal((sbyte)4, battle.Presentation.Graphics.UiServices.Menu957);
        Assert.Equal(0, battle.Presentation.Graphics.UiServices.Flags942 & 0x10);
        battle.Tick();
        if (mode == BattleAtbMode.Normal)
        {
            Assert.True(battle.Combatants[3].NativeAtb!.Current > gauge);
        }
        else
        {
            Assert.Equal(gauge, battle.Combatants[3].NativeAtb!.Current);
            Assert.Equal((byte)0, battle.Capture().NativeClock!.AtbAdmitted);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TurnBased_raw_host_automatically_reaches_readiness_and_explicit_advance_preserves_waiting_actor(bool presentationDriven)
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleSession battle = Create(game, assets, 61, ready: false, configure: definition => definition with
        {
            NativeClockRules = new(10),
            NativeBattleSpeed = 2,
            Combatants = definition.Combatants.Select((actor, index) => actor with { Speed = index == 0 ? 100 : actor.IsPlayer ? 10 : 1 }).ToArray()
        });
        TimeSpan frame = BattlePresentationTiming.ElapsedForCallbacks(1);
        for (int callback = 0; callback < 200 && !battle.NativeEntryReady; callback++)
        {
            battle.Tick();
        }
        Assert.True(battle.NativeEntryReady);
        long before = battle.Presentation!.Graphics.Callback;

        if (presentationDriven)
        {
            battle.AdvanceNativeGraphicsPresentation(frame);
        }
        else
        {
            battle.Tick();
        }

        Assert.True(battle.Combatants[0].IsReady);
        Assert.False(battle.Combatants[1].IsReady);
        Assert.Equal(before + 1, battle.Presentation!.Graphics.Callback);
        long waitingFrame = battle.Frame;
        int waitingGauge = battle.Combatants[1].NativeAtb!.Current;
        if (presentationDriven)
        {
            battle.AdvanceNativeGraphicsPresentation(frame);
        }
        else
        {
            battle.Tick();
        }
        Assert.Equal(waitingFrame, battle.Frame);
        Assert.Equal(waitingGauge, battle.Combatants[1].NativeAtb!.Current);
        BattleSession restored = battle.ForkForContinuation();

        int advanced = battle.AdvanceTurn();
        Assert.Equal(advanced, restored.AdvanceTurn());
        Assert.True(advanced > 1);
        Assert.True(battle.Combatants[0].IsReady);
        Assert.True(battle.Combatants[1].IsReady);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    [Fact]
    public void NativePartyHudCacheKeepsItsContactBoundaryWhenLogicalHpAlreadyChanged()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleSession battle = Create(game, assets, 61, ready: false);
        BattleSnapshot snapshot = battle.CaptureForContinuation();
        int cached = battle.ReadPresentedVital("party-0").HitPoints;
        Assert.True(cached > 1);
        BattleCombatantSnapshot[] actors = snapshot.Combatants.ToArray();
        actors[0] = actors[0] with { CurrentHp = 1 };
        BattleSession changed = RestoreBattle(snapshot with { Combatants = actors });
        Assert.Equal(1, changed.Combatants[0].CurrentHp);
        Assert.Equal(cached, changed.ReadPresentedVital("party-0").HitPoints);
        BattleSession restored = changed.ForkForContinuation();
        Assert.Equal(changed.ReadPresentedVital("party-0"), restored.ReadPresentedVital("party-0"));
        BattleSession.BattleLogicalContinuation continuation = snapshot.LogicalContinuation!;
        BattleSnapshot missingVital = snapshot with { LogicalContinuation = continuation with { PartyVitals = continuation.PartyVitals!.Remove("party-0") } };
        Assert.Throws<InvalidDataException>(() => RestoreBattle(missingVital).ReadPresentedVital("party-0"));
    }

    [Fact]
    public void PresentationClockSurvivesForkAndExplicitCallbacksRemainAvailable()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleSession battle = Create(game, assets, 61);
        battle.AdvanceNativeGraphicsPresentation(TimeSpan.FromTicks(500_000));
        Assert.Equal(0, battle.Presentation!.Graphics.Callback);
        Assert.Equal(7_750_000, battle.Presentation!.Graphics.PresentationSubticks);
        BattleSession headless = battle.ForkForContinuation();
        headless.Tick();
        Assert.Equal(1, headless.Presentation!.Graphics.Callback);
        BattleSession hosted = battle.ForkForContinuation();
        hosted.AdvanceNativeGraphicsPresentation(TimeSpan.FromTicks(500_000));
        Assert.Equal(1, hosted.Presentation!.Graphics.Callback);
        hosted.Tick();
        Assert.Equal(2, hosted.Presentation!.Graphics.Callback);
        Assert.Equal(0, battle.Presentation!.Graphics.Callback);
        Assert.Equal(0, hosted.Frame);
    }

    [Fact]
    public void OriginalIfritMessageSequenceOwnsTextAndAaReceiptAcrossGameplayWaitAndRestore()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        NativeBattleAiDefinition original = assets.ReadEnemyAi(61, 1);
        NativeBattleAiDefinition ai = original with { Scripts = [[4, 200, 5, 14, 7, 89, 6, 0], [0], [0], [0], [0]] };
        BattleSession battle = Create(game, assets, 61, ai: ai);
        for (int callback = 0; callback < 300 && battle.ActiveAction?.ExpandedAiCallback is not { Stage: 0 }; callback++)
        {
            battle.Tick();
        }
        Assert.NotNull(battle.ActiveAction?.ExpandedAiCallback);
        BattleSnapshot beforeContact = battle.CaptureForContinuation();
        BattleSession.ExpandedHostedInvocation invocation = Assert.Single(beforeContact.LogicalContinuation!.Operations.Operations.OfType<BattleSession.ExpandedHostedInvocation>());
        Assert.Equal((byte)14, invocation.Command.NativeSequence);
        Assert.Equal(original.Texts[3], Assert.Single(beforeContact.Events, item => item.Kind == "NativeText").Message);
        Assert.DoesNotContain(beforeContact.Events, item => item.Kind is "EffectContact" or "ActionComplete");
        battle = RestoreBattle(beforeContact with { NativeScriptState = beforeContact.NativeScriptState with { Tasks = beforeContact.NativeScriptState.Tasks.AppendWait(40) } });
        battle.Tick();
        if (Environment.GetEnvironmentVariable("MEMORIA_FF8_NATIVE_GRAPHICS_COMPONENT_OUTPUT") is string output)
        {
            string path = Path.GetFullPath(output);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(battle.Capture()));
        }
        BattleSession restored = battle.ForkForContinuation();
        for (int callback = 0; callback < 30; callback++)
        {
            battle.Tick();
            restored.Tick();
        }
        Assert.True(battle.Presentation!.Graphics.ActionCallbackReady);
        Assert.Equal((ushort)9, Assert.Single(battle.Capture().NativeScriptState.WaitCounters));
        // AA admits contact while the stage-0 callback still owns its final descriptor10.
        Assert.Equal(beforeContact.ActiveAction!.ExpandedAiCallback, battle.ActiveAction?.ExpandedAiCallback);
        Assert.Equal(invocation.HeaderReference, battle.Presentation.NativeActionPackets.ActiveHeader);
        Assert.DoesNotContain(battle.Events, item => item.Kind == "ActionComplete");
        Assert.Single(battle.Events, item => item.Kind == "NativeText");
        Assert.Equal((byte)14, Assert.Single(battle.Events, item => item.Kind == "EffectContact").NativeSequence);
        Assert.Equal(beforeContact.Events.Count(item => item.Kind == "Damage"), battle.Events.Count(item => item.Kind == "Damage"));
        Assert.Equal(beforeContact.Combatants.Select(actor => actor.CurrentHp), battle.Capture().Combatants.Select(actor => actor.CurrentHp));
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
        for (int callback = 0; callback < 100 && (battle.ActiveAction is not null || battle.Presentation!.Graphics.Descriptors.Queue.Any(slot => battle.Presentation!.Graphics.Descriptors.Packets[slot].Command == 104)); callback++)
        {
            battle.Tick();
            restored.Tick();
            Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
        }
        Assert.DoesNotContain(battle.Presentation!.Graphics.Descriptors.Queue, slot => battle.Presentation!.Graphics.Descriptors.Packets[slot].Command == 104);
        Assert.Null(battle.ActiveAction);
        Assert.Single(battle.Events, item => item.Kind == "ActionComplete");
        Assert.Equal(beforeContact.Events.Count(item => item.Kind == "Damage"), battle.Events.Count(item => item.Kind == "Damage"));
        Assert.Equal(beforeContact.Combatants.Select(actor => actor.CurrentHp), battle.Capture().Combatants.Select(actor => actor.CurrentHp));
    }

    [Fact]
    public void ResumeExplicitStandaloneGraphicsComponentWithoutRecreatingTheEncounter()
    {
        if (Environment.GetEnvironmentVariable("MEMORIA_FF8_NATIVE_GRAPHICS_COMPONENT_SNAPSHOT") is not string path)
        {
            return;
        }
        BattleSnapshot saved = JsonSerializer.Deserialize<BattleSnapshot>(File.ReadAllText(path)) ?? throw new InvalidDataException("Standalone graphics component is empty.");
        BattleSession battle = BattleSession.Restore(saved);
        Assert.Equal(JsonSerializer.Serialize(saved), JsonSerializer.Serialize(battle.Capture()));
        long callback = battle.Presentation!.Graphics.Callback;
        int texts = battle.Events.Count(item => item.Kind == "NativeText");
        battle.Tick();
        Assert.Equal(callback + 1, battle.Presentation!.Graphics.Callback);
        Assert.Equal(texts, battle.Events.Count(item => item.Kind == "NativeText"));
    }

    internal static void AssertOwnedEnemyResources(BattleSession session)
    {
        NativeBattleModelCpuResources cpu = session.Presentation!.ModelCpuResources;
        Assert.NotNull(cpu);
        Assert.NotNull(cpu.EnemyResources);
        Assert.NotEmpty(cpu.EnemyResources);
        NativeBattleGraphicsState graphics = session.Presentation!.Graphics;
        foreach (NativeBattleGraphicsBinding binding in session.CaptureForContinuation().ReadFixtureGraphicsDefinition()!.Bindings.Where(binding => binding.ModelId >= 16))
        {
            BattleModelOwner modelOwner = session.ReadPresentationModelOwner(binding.ActorId);
            int rowIndex = graphics.ActorModels.Get(modelOwner).ActiveResourceRow100!.Value;
            NativeBattleModelCpuResourceRow row = cpu.Rows[rowIndex];
            foreach (int field in new[] { 12, 16 })
            {
                NativeBattleModelCpuReference reference = row.Require(field);
                int owner = Assert.IsType<int>(reference.EnemyResourceId);
                Assert.Same(cpu.EnemyResources[owner], cpu.GetResourceBank(reference));
                Assert.Null(reference.TryPhysicalAddress());
                Assert.Throws<NotSupportedException>(() => reference.SharedAddress);
            }
            NativeBattleGraphicsResource resolved = NativeBattleEnemyResourceView.Resolve(cpu, session.Presentation!.NativeFileStaging!, rowIndex, binding.Resource);
            Assert.NotNull(resolved.PoseSource);
            Assert.True(resolved.PoseSource.BoneCount > 0);
            Assert.NotEmpty(resolved.Geometry!.Value);
        }
        Assert.Equal(0, session.Frame);
    }

    internal static BattleSession Create(GameAssets game, BattleAssets assets, int model, bool ready = true, NativeBattleAiDefinition? ai = null, BattleEncounter? formation = null, BattleAtbMode mode = BattleAtbMode.TurnBased, Func<BattleDefinition, BattleDefinition>? configure = null)
    {
        formation ??= assets.LoadEncounter(94);
        List<BattleCombatantDefinition> actors = [];
        foreach (int character in new[] { 0, 3, 4 })
        {
            actors.Add(new() { Id = $"party-{character}", Name = $"Character{character}", IsPlayer = true, ModelId = character, WeaponId = assets.WeaponDefinitions.First(weapon => weapon.CharacterId == character).Id, InitialAtb = ready ? BattleSession.AtbMaximum : 0, NativeDeathCount = 0 });
        }
        actors.Add(new() { Id = "enemy", Name = "Enemy", Information246 = assets.ReadEnemyNativeInformation246(model), ModelId = model, Speed = 1, NativeAi = ai, NativeCombatantFlags = ai is null ? 0u : 0x10u, SceneSlot = formation.Enemies.First(enemy => enemy.ModelId == model).Slot });
        NativeBattleMusicEntryPreparation musicEntry = NativeBattleMusicFixture.Prepare(game, formation.Id);
        var input = game.ReadNewGameInputConfiguration();
        BattleStage stage = assets.LoadStage(formation.StageId);
        BattleDefinition definition = new()
        {
            NativeClockRules = assets.ReadNativeClockRules(),
            NativeBattleSpeed = input.NativeBattleSpeedByte,
            Name = "Installed raw entry component",
            EncounterId = formation.Id,
            StageId = formation.StageId,
            NativeRetainedMemory = game.ReadColdProcessNativeBattleMemory(),
            NativeMusicProcess = musicEntry.MusicProcess,
            NativeEntryWaveFile = assets.ReadNativeBattleFile(0xA5),
            NativeGlobalSoundProcess = musicEntry.SoundProcess,
            NativeFlags = 0x80,
            NativeEntry = new(0, 0),
            NativeGlobalRandom = new(0),
            NativeActions = assets.NativeActions.Where(action => action.Command == 8 && action.ActionId == 89).ToArray(),
            NativeCommandSequences = game.ReadNativeBattleCommandSequences(),
            NativeSavedOptions = input.Options,
            NativeInputButtonMap = input.ButtonMap,
            NativeStageSource = stage.NativeSource,
            NativeStageCameraBank = stage.NativeCameraBank,
            NativeStageCameraSelectors = [formation.PrimaryCamera, formation.AlternativeCamera],
            NativeStageCameraControl = stage.NativeCameraControl,
            NativeActionCameraRules = ai is null ? null : game.ReadNativeActionCameraRules(),
            Combatants = actors.ToArray()
        };
        definition = configure?.Invoke(definition) ?? definition;
        NativeBattleGraphicsDefinition graphics = assets.ReadNativeGraphicsDefinition(definition.Combatants, game.ReadNativeBattleGraphicsRules(), formation);
        return NativeBattleTypedFixture.CreateBattle(definition, mode, graphics);
    }
}
