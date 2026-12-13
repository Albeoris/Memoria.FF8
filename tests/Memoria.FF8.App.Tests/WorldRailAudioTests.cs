using System.Buffers.Binary;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Audio;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class WorldRailAudioTests
{
    [Theory]
    [InlineData(64)]
    [InlineData(66)]
    public void RidingEachOriginalRoutePublishesTrainAudioAndRestoresItsFirstDownstreamCallback(short entry)
    {
        string directory = TestResources.GameDirectory;
        using InstalledBattleResourceFixture installed = new(directory);
        using GameAssets assets = new(directory, resources: installed.Host.Resources);
        ReadOnlySpan<byte> nativeSlot = assets.ReadNativeMemory().Read(0xC75FA4, 20);
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(nativeSlot));
        Assert.Equal(16u, BinaryPrimitives.ReadUInt32LittleEndian(nativeSlot[4..]));
        Assert.Equal(128u, BinaryPrimitives.ReadUInt32LittleEndian(nativeSlot[8..]));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(nativeSlot[12..]));
        Assert.Equal((ushort)42, BinaryPrimitives.ReadUInt16LittleEndian(nativeSlot[16..]));
        GameSession session = NativeTrainRideTests.CreateComponent(assets);
        WorldTransition packet = new(entry, 16, -1);
        using PreparedWorldEntry prepared = WorldEntryPreflight.Prepare(session.State, directory, packet, resources: installed.Host.Resources);
        session.CommitPreparedWorldEntry(packet, prepared.InitialState, session.WorldControls!, prepared.ValidateAdoption, prepared.InitialSavedWorld);
        using WorldMapScene scene = prepared.Adopt(session);
        ManualTime time = new();
        PcmMixer mixer = new();
        using FieldAudioPresentation audio = new(directory, "", () => installed.Host.Mods.Catalog) { OutputFactory = () => new(mixer), SoundTimeProvider = time };
        scene.PublishVehicleSound = frame => audio.PresentWorldVehicleSounds(frame);
        Assert.True(scene.Apply(new(PlayerActionKind.Wait, Frames: 40)).Accepted);
        Assert.Null(audio.Error);
        PresentationSoundVoice voice = Assert.Single(audio.CapturePresentationSounds(0));
        Assert.Equal((-107, 2787), (voice.Voice, voice.SampleIndex));
        time.Milliseconds = 200;
        audio.Update();
        short[] output = new short[8192];
        mixer.Render(output);
        Assert.Contains(output, sample => sample != 0);
        GameSession restored = new(JsonSerializer.Deserialize<GameState>(JsonSerializer.Serialize(session.State))!);
        using WorldMapScene replay = new(restored, directory, installed.Host.Resources);
        ManualTime resumedTime = new();
        PcmMixer resumedMixer = new();
        using FieldAudioPresentation resumed = new(directory, "", () => installed.Host.Mods.Catalog) { OutputFactory = () => new(resumedMixer), SoundTimeProvider = resumedTime };
        replay.PublishVehicleSound = frame => resumed.PresentWorldVehicleSounds(frame);
        Assert.Equal(scene.Apply(new(PlayerActionKind.Wait)), replay.Apply(new(PlayerActionKind.Wait)));
        Assert.Null(resumed.Error);
        Assert.Equal(2787, Assert.Single(resumed.CapturePresentationSounds(0)).SampleIndex);
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(session.State), JsonSerializer.SerializeToElement(restored.State)));
        Assert.True(scene.Apply(new(PlayerActionKind.Wait, Frames: 600)).Accepted);
        Assert.NotNull(scene.CurrentDialogue);
        Assert.True(scene.Apply(new(PlayerActionKind.Choose, Value: 1)).Accepted);
        Assert.NotNull(scene.State.NativeFootRuntime?.StationTrainProcess);
        NativeTrainWorldRuntimeState sourceTrain = scene.State.NativeFootRuntime!.StationTrains!;
        Assert.Equal(WorldVehicleSoundFrame.FromWorld(sourceTrain.ToWorldState(), 0).RailVolume, WorldVehicleSoundFrame.FromWorld(scene.State, 0).RailVolume);
        Assert.True(scene.Apply(new(PlayerActionKind.Wait)).Accepted);
        Assert.Null(audio.Error);
        Assert.Contains(audio.CapturePresentationSounds(0), voice => voice.Voice == -107);
        GameSession stationReload = new(JsonSerializer.Deserialize<GameState>(JsonSerializer.Serialize(session.State))!);
        using WorldMapScene stationReplay = new(stationReload, directory, installed.Host.Resources);
        resumed.PresentWorldVehicleSounds(null);
        WorldVehicleSoundFrame? restoredFrame = null;
        stationReplay.PublishVehicleSound = frame =>
        {
            restoredFrame = frame;
            resumed.PresentWorldVehicleSounds(frame);
        };
        Assert.Equal(scene.Apply(new(PlayerActionKind.Wait)), stationReplay.Apply(new(PlayerActionKind.Wait)));
        Assert.NotNull(restoredFrame);
        Assert.NotNull(restoredFrame.Value.RailVolume);
        Assert.Equal(2787, Assert.Single(resumed.CapturePresentationSounds(0)).SampleIndex);
        resumedTime.Milliseconds = 200;
        resumed.Update();
        short[] restoredOutput = new short[8192];
        resumedMixer.Render(restoredOutput);
        Assert.Contains(restoredOutput, sample => sample != 0);
        Assert.Null(resumed.Error);
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(session.State), JsonSerializer.SerializeToElement(stationReload.State)));
        audio.PresentWorldVehicleSounds(null);
        Assert.Equal(0, audio.SoundVoiceCount);
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void RailSelectionUsesFirstNodeProximityUnsignedDistanceTieOrderAndBankSpeedDeficit()
    {
        WorldRailSoundSelection selection = new();
        Assert.Null(selection.Volume);
        selection.Consider(false, 0, 100, 100);
        selection.Consider(true, uint.MaxValue, 100, 100);
        selection.Consider(true, 0x7FFFFFF, 100, 100);
        Assert.Null(selection.Volume);
        selection.Consider(true, 16000000, 100, 100);
        Assert.Equal(84, selection.Volume);
        selection.Consider(true, 0, 100, 0);
        Assert.Equal(65, selection.Volume);
        selection.Consider(true, 0, 100, 100);
        Assert.Equal(65, selection.Volume);
        WorldRailSoundSelection moving = new();
        moving.Consider(true, 0, 100, 100);
        Assert.Equal(90, moving.Volume);
        WorldRailSoundSelection edge = new();
        edge.Consider(true, 0x7FFFFFE, 100, 0);
        Assert.Equal(0, edge.Volume);
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void DistanceUsesAllNearNodesCurvedWordHeightAndSignedWordSubtraction()
    {
        NativeWorldFootCameraState camera = new(0, 0, 0, 0, 0, 0, 0, 0, 0, -7168);
        NativeWorldPathProjectionCertificate context = NativeWorldPathProjectionCertificate.CreateFoot(camera);
        NativeWorldPathPosition source = new(0, 0, 0);
        NativeWorldPathNodeProjection projection = new(1, NativeWorldPathNodeProjection.NativeRule, source, context.Camera, context.Origin, new(-32768, 2, 3), false);
        NativeWorldPathNodePresentation first = new(null, null, projection);
        Assert.Equal(26u, WorldRailGeometry.DistanceSquared([first], new(32767, 5, 7), context));
        NativeWorldPathNodePresentation second = new(null, null, projection with { Words = new(32767, 5, 7) });
        Assert.Equal(0u, WorldRailGeometry.DistanceSquared([first, second], new(32767, 5, 7), context));
    }

    [Fact]
    public void RailGainRampsForTwoHundredMillisecondsKeepsItsLoopWhenIneligibleAndStopsOnWorldExit()
    {
        ManualTime time = new();
        PcmMixer mixer = new();
        using FieldAudioPresentation audio = new(TestResources.GameDirectory, "") { OutputFactory = () => new(mixer), SoundTimeProvider = time };
        audio.PresentWorldVehicleSounds(new(0, 10000, 0, 0));
        Assert.Equal(0, audio.SoundVoiceCount);
        audio.PresentWorldVehicleSounds(new(0, -10000, 0, 0) { RailVolume = 65 });
        Assert.Equal(0u, Assert.Single(audio.CapturePresentationSounds(0)).Volume);
        time.Milliseconds = 200;
        audio.Update();
        Assert.Null(audio.Error);
        PresentationSoundVoice first = Assert.Single(audio.CapturePresentationSounds(0));
        Assert.Equal((-107, 2787, 65u), (first.Voice, first.SampleIndex, first.Volume));
        mixer.Render(new short[4096]);
        audio.PresentWorldVehicleSounds(new(0, 0, 0, 0));
        time.Milliseconds = 300;
        audio.Update();
        Assert.InRange(Assert.Single(audio.CapturePresentationSounds(0)).Volume, 32u, 33u);
        audio.PresentWorldVehicleSounds(new(0, 0, 0, 0));
        time.Milliseconds = 400;
        audio.Update();
        Assert.InRange(Assert.Single(audio.CapturePresentationSounds(0)).Volume, 16u, 17u);
        time.Milliseconds = 500;
        audio.Update();
        Assert.Equal(0u, Assert.Single(audio.CapturePresentationSounds(0)).Volume);
        audio.PresentWorldVehicleSounds(new(0, 0, 0, 0) { RailVolume = 90 });
        time.Milliseconds = 700;
        audio.Update();
        Assert.Equal(90u, Assert.Single(audio.CapturePresentationSounds(0)).Volume);
        audio.PresentWorldVehicleSounds(null);
        Assert.Empty(audio.CapturePresentationSounds(0));
    }

    [Theory]
    [InlineData(9, 22, -107, 2787)]
    [InlineData(11, 66, -104, 2209)]
    public void ScriptedRailAndShipOwnersPublishTheirDistinctNativeSlots(short entry, short entity, int voiceId, int sampleId)
    {
        string directory = TestResources.GameDirectory;
        using InstalledBattleResourceFixture installed = new(directory);
        using GameAssets assets = new(directory, resources: installed.Host.Resources);
        GameSession session = NativeTrainRideTests.CreateComponent(assets);
        session.Restore(session.State with { FieldId = entity == 66 ? 123 : session.State.FieldId, WorldEntryMemory = session.State.WorldEntryMemory!.WriteBytes(256, 2, entity == 66 ? 45 : 348) });
        WorldTransition packet = new(entry, entity, entity == 66 ? (short)61 : (short)59);
        using PreparedWorldEntry prepared = WorldEntryPreflight.Prepare(session.State, directory, packet, nativeSourceFieldName: entity == 66 ? "bcport_2" : null, resources: installed.Host.Resources);
        session.CommitPreparedWorldEntry(packet, prepared.InitialState, session.WorldControls!, prepared.ValidateAdoption, prepared.InitialSavedWorld);
        using WorldMapScene scene = prepared.Adopt(session);
        ManualTime time = new();
        PcmMixer mixer = new();
        using FieldAudioPresentation audio = new(directory, "", () => installed.Host.Mods.Catalog) { OutputFactory = () => new(mixer), SoundTimeProvider = time };
        scene.PublishVehicleSound = frame => audio.PresentWorldVehicleSounds(frame);
        Assert.True(scene.Apply(new(PlayerActionKind.Wait, Frames: 40)).Accepted);
        Assert.Null(audio.Error);
        Assert.Contains(audio.CapturePresentationSounds(0), voice => voice.Voice == voiceId && voice.SampleIndex == sampleId);
        if (entity >= 65)
        {
            Assert.Contains(audio.CapturePresentationSounds(0), voice => voice.Voice == -107 && voice.SampleIndex == 2787);
        }
        time.Milliseconds = 200;
        audio.Update();
        short[] output = new short[8192];
        mixer.Render(output);
        Assert.Contains(output, sample => sample != 0);
    }

    [Theory]
    [InlineData(65, 0, 126)]
    [InlineData(66, -512, 123)]
    [InlineData(66, -32768, 90)]
    public void ShipMotorUsesSignedCameraPitchAndKeepsItsOwnVoice(int entity, short pitch, uint volume)
    {
        using FieldAudioPresentation audio = new(TestResources.GameDirectory, "") { OutputFactory = () => new(new PcmMixer()) };
        audio.PresentWorldVehicleSounds(new(entity, 9999, 9999, 0) { CameraPitch = pitch });
        Assert.Null(audio.Error);
        PresentationSoundVoice voice = Assert.Single(audio.CapturePresentationSounds(0));
        Assert.Equal((-104, 2209, volume), (voice.Voice, voice.SampleIndex, voice.Volume));
        audio.PresentWorldVehicleSounds(new(16, 0, 0, 0));
        Assert.Empty(audio.CapturePresentationSounds(0));
    }

    [Theory]
    [InlineData(0, 290)]
    [InlineData(48, 750)]
    public void NormalFootAndGardenBystandersHearTheOriginalEligibleBackgroundBank(byte entity, ushort story)
    {
        string directory = TestResources.GameDirectory;
        using InstalledBattleResourceFixture installed = new(directory);
        using GameAssets assets = new(directory, resources: installed.Host.Resources);
        using WorldAssets worldAssets = new(directory, resources: installed.Host.Resources);
        NativeTrainRailBank initial = NativeTrainRailBank.Create(worldAssets.ReadScriptedPath(0), 1);
        NativeWorldPathPosition position = initial.Nodes[0].Position;
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(assets, world: true);
        var entry = document.Progression!.Story.WorldEntry!.Value.SetItem(0, unchecked((byte)story)).SetItem(1, (byte)(story >> 8)).SetItem(8, 0).SetItem(9, 0);
        document = document with
        {
            Resume = document.Resume with { World = document.Resume.World! with { X = position.X, Z = -position.Z, Height = checked((short)position.Y), EntityType = entity } },
            Progression = document.Progression with { Story = document.Progression.Story with { WorldEntry = entry } }
        };
        GameSession session = new(GameplaySaveSessionLoader.Restore(document, directory, sharedAssets: assets));
        using GameWorld world = new(session, directory, sharedAssets: assets);
        world.EnsureField();
        Assert.True(world.Apply(new(PlayerActionKind.Wait, Frames: 40)).Accepted);
        WorldState state = session.State.World!;
        Assert.Null(state.NativeTrainRuntime);
        Assert.Null(state.NativeScriptedRuntime);
        if (entity == 0)
        {
            Assert.NotNull(state.NativeFootRuntime?.NormalObjects);
        }
        else
        {
            Assert.NotNull(state.NativeGardenRuntime?.BackgroundRails);
        }
        WorldVehicleSoundFrame frame = WorldVehicleSoundFrame.FromWorld(state, 99999);
        Assert.NotNull(frame.RailVolume);
        ManualTime time = new();
        PcmMixer mixer = new();
        using FieldAudioPresentation audio = new(directory, "", () => installed.Host.Mods.Catalog) { OutputFactory = () => new(mixer), SoundTimeProvider = time };
        audio.PresentWorldVehicleSounds(frame);
        Assert.Null(audio.Error);
        Assert.Contains(audio.CapturePresentationSounds(0), voice => voice.Voice == -107 && voice.SampleIndex == 2787);
        time.Milliseconds = 200;
        audio.Update();
        short[] output = new short[8192];
        mixer.Render(output);
        Assert.Contains(output, sample => sample != 0);
    }

    private sealed class ManualTime : TimeProvider
    {
        public long Milliseconds { get; set; }
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Milliseconds;
    }
}
