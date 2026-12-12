using System.Buffers.Binary;
using System.Text.Json;
using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Assets;
using Memoria.FF8.Audio;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class BattleFieldLoopDepartureTests
{
    [Theory]
    [Trait("Category", "GameplayRegression")]
    [InlineData(-2, true)]
    [InlineData(-3, false)]
    public void Explicit_departure_mask_keeps_its_physical_voice_selection_for_restored_loops(int keepMask, bool stopsLoop)
    {
        GameSession session = GameSession.CreateColdProcess();
        EventEngine engine = new(session)
        {
            ResolveGlobalSoundResource = sample => new(sample, GlobalSoundBackendStatus.Muted, new GlobalSoundLoopPolicy(1, 0, 0, 22050, 16, 1, null))
        };
        engine.LoadField(100, Program((Jsm.Opcode.LBL, 0), (Jsm.Opcode.PSHN_L, keepMask), (Jsm.Opcode.Unknown14, 0), (Jsm.Opcode.PSHN_L, 68), (Jsm.Opcode.PSHN_L, 1), (Jsm.Opcode.PSHN_L, 128), (Jsm.Opcode.PSHN_L, 127), (Jsm.Opcode.EFFECTPLAY, 0), (Jsm.Opcode.RET, 0)), []);
        for (int callback = 0; callback < 4 && engine.Scene.GameplayLoopSounds.Count == 0; callback++)
        {
            engine.Step();
        }
        Assert.Single(engine.Scene.GameplayLoopSounds);
        engine.Restore(engine.Capture());
        engine.PublishGameplayBattleFieldReturnAudio(new(0x10, null, null, null, null, 0, 0));
        List<object> commands = [];
        engine.AudioCommandExecuted += commands.Add;
        engine.LoadField(101, Program((Jsm.Opcode.LBL, 0), (Jsm.Opcode.RET, 0)), []);
        Assert.Equal(new[] { stopsLoop ? 1 : 2 }, Assert.IsType<NativeFieldSoundDeparture>(Assert.Single(commands)).Voices);
        Assert.Equal(stopsLoop ? 0 : 1, engine.Scene.GameplayLoopSounds.Count);
    }

    [Theory]
    [Trait("Category", "GameplayRegression")]
    [InlineData(false)]
    [InlineData(true)]
    public void Older_missing_or_null_loop_ledger_keeps_native_departure_selection(bool explicitNull)
    {
        NativeGlobalSoundProcess process = NativeGlobalSoundProcess.FromBufferlessColdProcess().RecordEffect(10103, 1, out _);
        EventEngine engine = new(new GameSession(new GameState { GlobalSoundProcess = process }));
        engine.LoadField(100, Program((Jsm.Opcode.LBL, 0), (Jsm.Opcode.RET, 0)), []);
        System.Text.Json.Nodes.JsonNode saved = System.Text.Json.Nodes.JsonNode.Parse(engine.Capture().GetRawText())!;
        saved["Scene"]!.AsObject().Remove("GameplayLoopSounds");
        if (explicitNull)
        {
            saved["Scene"]!["GameplayLoopSounds"] = null;
        }
        engine.Restore(JsonSerializer.SerializeToElement(saved));
        List<object> commands = [];
        engine.AudioCommandExecuted += commands.Add;
        engine.LoadField(101, Program((Jsm.Opcode.LBL, 0), (Jsm.Opcode.RET, 0)), []);
        Assert.Equal(new[] { 1 }, Assert.IsType<NativeFieldSoundDeparture>(Assert.Single(commands)).Voices);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public async Task Installed_field_loop_survives_host_entry_results_and_intro_handoff(bool stagedEntry, bool escape, bool ordinaryCombat)
    {
        string directory = TestResources.GameDirectory;
        string source = TestResources.FixturePath("field-loop-battle-return");
        string temporary = Path.Combine(TestResources.ArtifactDirectory, "field-audio-mods");
        using GameResourceHost resources = new(directory, applicationBaseDirectory: temporary, watch: false, modsDirectory: Path.Combine(temporary, "Mods"));
        using GameAssets assets = new(directory, resources: resources.Resources, modelOverrides: resources);
        GameSession session = new(PlayerStateLoader.Load(source, directory, sharedAssets: assets, resources: resources.Resources, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy));
        session.SetFullBattlePlaythrough(true);
        using GameWorld world = new(session, directory, resources: resources.Resources, sharedAssets: assets, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, readSceneMods: () => resources.SceneMods);
        world.EnsureField();
        Assert.NotEmpty(world.Events.Scene.GameplayLoopSounds);
        GameplaySaveFieldLoopSound[] expected = world.Events.Scene.GameplayLoopSounds.Values.ToArray();
        ManualTime clock = new();
        PcmMixer mixer = new();
        using MovieClock movieClock = new(session, directory, Environment.GetEnvironmentVariable("MEMORIA_FF8_MEDIA_TOOLS"));
        using FieldAudioPresentation presentation = new(directory, movieClock.ToolsDirectory) { OutputFactory = () => new(mixer), SoundTimeProvider = clock };
        presentation.Attach(world.Events);
        world.Events.ResumeGameplayLoopSounds();
        Assert.NotEmpty(presentation.CapturePresentationSounds(0));
        ushort formation = world.Field!.RandomEncounters!.Formations[0];
        string hash = world.Events.Capture().GetProperty("ProgramHash").GetString()!;
        session.SetRandomEncounters(new(true, session.State.RandomEncounters!.Native, new(SceneKind.Field, world.Events.FieldId, world.Events.Frame, formation, hash)));
        if (stagedEntry)
        {
            GameWorld.AutoPlayBattleAdmission admission = world.CaptureAutoPlayBattleAdmission();
            _ = world.CreateBattleEntryTransition();
            NativeBattleMusicEntryPreparation music = world.BeginBattleEntryMusic(formation, admission.Flags);
            GameWorld.PreparedBattleEntry prepared = await Task.Run(() => world.PrepareCommittedBattleEntry(formation, admission.Flags, 0, BattleAtbMode.Normal, music));
            world.PublishPreparedBattleEntry(prepared);
        }
        else
        {
            world.ApplyBattleInput(new(BattleInputKind.StartEncounter, NativeSeed: 0));
        }
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        BattleAudioPresentation battleAudio = new(presentation.PlayBattleModuleSound, presentation.StopSounds, presentation.PlayBattleMusicCommand, _ => { }, presentation.StopBattleSoundVoice);
        battleAudio.Update(battle);
        if (escape)
        {
            battle.PublishNativeEscapeButtons(3);
        }
        else if (!ordinaryCombat)
        {
            ExpandedBattleInstalledEntry.AdmitDebugVictory(world);
        }
        int attacks = 0;
        for (int callback = 0; callback < (ordinaryCombat ? 10000 : 2400) && !battle.CanReturnToField; callback++)
        {
            if (ordinaryCombat && battle.ReadyPlayerCommandOrder.FirstOrDefault() is { } actor && battle.Combatants.FirstOrDefault(target => !target.IsPlayer && target.IsActive && target.IsAlive && !target.Untargetable) is { } target)
            {
                world.ApplyBattleInput(new(BattleInputKind.Attack, ActorId: actor.Id, TargetId: target.Id) { ForcePhysical = true });
                attacks++;
            }
            world.ApplyBattleInput(new(BattleInputKind.Tick));
            battleAudio.Update(battle);
        }
        Assert.True(battle.CanReturnToField);
        Assert.Equal(escape ? BattleOutcome.Escaped : BattleOutcome.Victory, battle.Outcome);
        if (ordinaryCombat)
        {
            Assert.True(attacks > 0);
            Assert.Null(battle.DebugOutcome);
        }
        BattleHudController hud = new(battle, battle.QueueAttack, () => { }, () => { }, () => world.ApplyBattleInput(new(BattleInputKind.Return)), previewRewards: () => world.PreviewBattleRewards());
        hud.SoundRequested += presentation.PlayUiSound;
        hud.ExperienceCountSoundRequested += presentation.SetBattleExperienceCountSound;
        for (int action = 0; action < 40 && world.Battle is not null; action++)
        {
            hud.AdvancePresentation(TimeSpan.FromSeconds(1));
            hud.Navigate(MenuInput.Confirm);
        }
        Assert.Null(world.Battle);
        Assert.Equal(expected, world.Events.Scene.GameplayLoopSounds.Values.ToArray());
        long returnFrame = world.Events.Frame;
        battleAudio.Update(battle);
        battleAudio.Update(null);
        presentation.SetFocusPaused(true);
        clock.Milliseconds += 1000;
        presentation.Update();
        short[] paused = new short[8820];
        mixer.Render(paused);
        Assert.All(paused, sample => Assert.Equal(0, sample));
        presentation.SetFocusPaused(false);
        for (int tick = 0; tick < 100; tick++)
        {
            clock.Milliseconds += 100;
            presentation.Update();
            short[] samples = new short[8820];
            mixer.Render(samples);
            Assert.Contains(samples, sample => sample != 0);
            world.Events.Step();
        }
        Assert.Equal(expected, world.Events.Scene.GameplayLoopSounds.Values.ToArray());
        Assert.Equal(returnFrame + 100, world.Events.Frame);
        Assert.Null(world.Events.LastFault);
        Assert.Contains(presentation.CapturePresentationSounds(0), voice => voice.Voice == expected[0].Voice && voice.SampleIndex == EventEngine.MapGlobalSoundSample(expected[0].EffectId) && voice.Position?.StartPoint == 1);
        presentation.SetOutputPreferences(0, 100, 0);
        presentation.Update();
        short[] ambience = new short[8820];
        for (int block = 0; block < 4; block++)
        {
            mixer.Render(ambience);
            Assert.Contains(ambience, sample => sample != 0);
        }
        FieldAssets destination = assets.LoadField(133);
        world.Events.LoadField(133, destination.Jsm, []);
        Assert.Equal(expected, world.Events.Scene.GameplayLoopSounds.Values.ToArray());
        Assert.Null(presentation.Error);
        TestContext.Current.TestOutputHelper!.WriteLine($"Formation {formation}, staged entry {stagedEntry}, outcome {battle.Outcome}, ordinary attacks {attacks}, native callbacks {battle.NativeHostCallbacks}; retained loops survived results, focus and ten seconds of PCM output.");
    }

    private sealed class ManualTime : TimeProvider
    {
        public long Milliseconds { get; set; }
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Milliseconds;
    }

    [Theory]
    [Trait("Category", "GameplayRegression")]
    [InlineData(68, 10103)]
    [InlineData(10103, 68)]
    public void Departure_after_restored_battle_return_uses_current_loop_identity_without_allocating(int fieldEffect, int battleEffect)
    {
        GameSession session = GameSession.CreateColdProcess();
        EventEngine engine = new(session)
        {
            ResolveGlobalSoundResource = sample => new(sample, GlobalSoundBackendStatus.Muted, new GlobalSoundLoopPolicy(1, 0, 0, 22050, 16, 1, null))
        };
        engine.LoadField(100, Program((Jsm.Opcode.LBL, 0), (Jsm.Opcode.PSHN_L, fieldEffect), (Jsm.Opcode.PSHN_L, 1), (Jsm.Opcode.PSHN_L, 128), (Jsm.Opcode.PSHN_L, 127), (Jsm.Opcode.EFFECTPLAY, 0), (Jsm.Opcode.RET, 0)), []);
        engine.Step();
        GameplaySaveFieldLoopSound retained = Assert.Single(engine.Scene.GameplayLoopSounds.Values);
        NativeGlobalSoundProcess process = session.GlobalSoundProcess!.RecordEffect((uint)battleEffect, 1, out _);
        session.SetGlobalSoundProcess(process);
        JsonElement suspended = engine.Capture();
        engine.Restore(suspended);
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(process), JsonSerializer.SerializeToElement(session.GlobalSoundProcess)));
        process = session.GlobalSoundProcess!;
        List<object> commands = [];
        engine.AudioCommandExecuted += commands.Add;
        engine.PublishGameplayBattleFieldReturnAudio(new(0x10, null, null, null, null, 0, 0));
        Assert.Collection(commands, receipt => Assert.IsType<NativeBattleMusicReturnReceipt>(receipt), playback => Assert.Equal(retained, Assert.IsType<GameplayLoopSoundPlayback>(playback).Sound));
        Assert.Same(process, session.GlobalSoundProcess);
        Assert.True(JsonElement.DeepEquals(suspended, engine.Capture()));
        commands.Clear();

        engine.LoadField(101, Program((Jsm.Opcode.LBL, 0), (Jsm.Opcode.RET, 0)), []);
        NativeFieldSoundDeparture departure = Assert.IsType<NativeFieldSoundDeparture>(Assert.Single(commands));
        bool survives = fieldEffect < 10000;
        Assert.Equal(survives ? Array.Empty<int>() : [1], departure.Voices);
        Assert.Equal(survives ? 1 : 0, engine.Scene.GameplayLoopSounds.Count);
        Assert.Same(process, session.GlobalSoundProcess);
        engine.Step();
        Assert.Equal(survives ? 1 : 0, engine.Scene.GameplayLoopSounds.Count);
        Assert.Null(engine.LastFault);
    }

    [Theory]
    [InlineData(68, 10103, false)]
    [InlineData(68, 10103, true)]
    [InlineData(10103, 68, false)]
    [InlineData(10103, 68, true)]
    public void Returned_loop_owns_departure_identity_after_battle_replaces_its_native_voice(int fieldEffect, int battleEffect, bool loopedBattleSound)
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(directory), "Installed original audio corpus is required.");
        GlobalSoundResource Resource(int sample) => GameWorld.CreateMutedGlobalSoundResource(GlobalAudioFormat.Read(directory, sample))!;
        GameSession session = GameSession.CreateColdProcess();
        EventEngine engine = new(session) { ResolveGlobalSoundResource = Resource };
        PcmMixer mixer = new();
        using FieldAudioPresentation presentation = new(directory, "") { OutputFactory = () => new(mixer) };
        presentation.Attach(engine);
        engine.LoadField(100, Program((Jsm.Opcode.LBL, 0), (Jsm.Opcode.PSHN_L, fieldEffect), (Jsm.Opcode.PSHN_L, 1), (Jsm.Opcode.PSHN_L, 128), (Jsm.Opcode.PSHN_L, 127), (Jsm.Opcode.EFFECTPLAY, 0), (Jsm.Opcode.RET, 0)), []);
        engine.Step();
        GameplaySaveFieldLoopSound retained = Assert.Single(engine.Scene.GameplayLoopSounds.Values);
        Assert.Equal((uint)fieldEffect, retained.EffectId);
        presentation.StopSounds();
        NativeBattleModuleSound request = new((uint)battleEffect, 1, null) { RawPan = 128, Pan = 128, PlaybackSampleIndex = loopedBattleSound ? 68 : 10 };
        (NativeGlobalSoundProcess process, NativeBattleModuleSound committed) = request.Commit46B2A0(session.GlobalSoundProcess);
        session.SetGlobalSoundProcess(process);
        presentation.PlayBattleModuleSound(committed);
        Assert.Null(presentation.Error);
        Assert.Equal(loopedBattleSound, Resource(committed.PlaybackSampleIndex!.Value).LoopPolicy.IsLooping());

        JsonElement suspended = engine.Capture();
        engine.Restore(suspended);
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(process), JsonSerializer.SerializeToElement(session.GlobalSoundProcess)));
        process = session.GlobalSoundProcess!;
        engine.PublishGameplayBattleFieldReturnAudio(new(0x10, null, null, null, null, 0, 0));
        PresentationSoundVoice resumed = Assert.Single(presentation.CapturePresentationSounds(0));
        Assert.Equal(EventEngine.MapGlobalSoundSample((uint)fieldEffect), resumed.SampleIndex);
        Assert.Equal(retained, Assert.Single(engine.Scene.GameplayLoopSounds.Values));
        Assert.Same(process, session.GlobalSoundProcess);
        Assert.True(JsonElement.DeepEquals(suspended, engine.Capture()));

        List<NativeFieldSoundDeparture> departures = [];
        engine.AudioCommandExecuted += command =>
        {
            if (command is NativeFieldSoundDeparture departure)
            {
                departures.Add(departure);
            }
        };
        engine.LoadField(101, Program((Jsm.Opcode.LBL, 0), (Jsm.Opcode.RET, 0)), []);
        NativeFieldSoundDeparture departure = Assert.Single(departures);
        bool survives = fieldEffect < 10000;
        Assert.Equal(survives ? Array.Empty<int>() : [1], departure.Voices);
        Assert.Equal(survives ? 1 : 0, engine.Scene.GameplayLoopSounds.Count);
        Assert.Equal(survives ? 1 : 0, presentation.SoundVoiceCount);
        Assert.Same(process, session.GlobalSoundProcess);
        Assert.Equal((uint)battleEffect, session.GlobalSoundProcess!.OriginalEffectIds[1]);
        if (survives)
        {
            short[] samples = new short[4096];
            mixer.Render(samples);
            Assert.Contains(samples, sample => sample != 0);
            engine.Step();
            Assert.Equal(retained, Assert.Single(engine.Scene.GameplayLoopSounds.Values));
        }
        Assert.Null(presentation.Error);
    }

    private static byte[] Program(params (Jsm.Opcode Opcode, int Parameter)[] operations)
    {
        byte[] bytes = new byte[16 + operations.Length * 4];
        bytes[3] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), 10);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(6), 16);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(12), checked((ushort)operations.Length));
        for (int index = 0; index < operations.Length; index++)
        {
            (Jsm.Opcode opcode, int parameter) = operations[index];
            int encoded = parameter != 0 || opcode == Jsm.Opcode.PSHN_L ? (int)opcode << 24 | parameter & 0xFFFFFF : (int)opcode;
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16 + index * 4), encoded);
        }
        return bytes;
    }
}
