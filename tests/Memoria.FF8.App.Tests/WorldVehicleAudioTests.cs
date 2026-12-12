using System.Collections;
using System.Reflection;
using Memoria.FF8.Audio;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;
using System.Text.Json;

namespace Memoria.FF8.App.Tests;

public sealed class WorldVehicleAudioTests
{
    [Fact]
    public void ExamCarDeparturePublishesItsEngineToTheMixerAndRestoresOnTheFirstCallback()
    {
        string directory = TestResources.GameDirectory;
        using GameAssets assets = new(directory);
        GameSession session = GameSession.CreateColdProcess();
        session.StartNewGame();
        session.InitializeNewGameCharacterVitals(assets.ReadNewGameCharacterVitals());
        session.InitializeNewGameEconomy(assets.ReadNewGameEconomy());
        session.InitializeNewGameSalaryTable(assets.ReadNativeSalaryTable());
        session.InitializeNewGameInputConfiguration(assets.ReadNewGameInputConfiguration());
        session.Restore(session.State with { Scene = SceneKind.WorldMap, FieldId = 262, WorldArrival = new WorldTransition(63, 33, -1), FieldLoadContext = null, WorldEntryMemory = session.State.WorldEntryMemory!.WriteBytes(256, 2, 40).WriteBytes(265, 1, 128) });
        PcmMixer mixer = new();
        using FieldAudioPresentation audio = new(directory, "") { OutputFactory = () => new(mixer) };
        using WorldMapScene scene = new(session, directory);
        List<WorldVehicleSoundFrame> published = [];
        scene.PublishVehicleSound = frame =>
        {
            published.Add(frame);
            audio.PresentWorldVehicleSounds(frame);
        };
        Assert.True(scene.Apply(new(PlayerActionKind.Move, Horizontal: 1, Vertical: -1)).Accepted);
        WorldVehicleSoundFrame frame = Assert.Single(published);
        Assert.Equal(33, frame.EntityType);
        Assert.Null(audio.Error);
        PresentationSoundVoice sound = Assert.Single(audio.CapturePresentationSounds(0));
        Assert.Equal((-105, 2208), (sound.Voice, sound.SampleIndex));
        Assert.Equal((uint)Math.Clamp((frame.GraphicsSpeed >> 1) + 60, 0, 127), sound.Volume);
        short[] output = new short[8192];
        mixer.Render(output);
        Assert.Contains(output, sample => sample != 0);

        GameSession restored = new(JsonSerializer.Deserialize<GameState>(JsonSerializer.Serialize(session.State))!);
        using WorldMapScene replay = new(restored, directory);
        using FieldAudioPresentation resumed = new(directory, "") { OutputFactory = () => new(new PcmMixer()) };
        replay.PublishVehicleSound = next => resumed.PresentWorldVehicleSounds(next);
        PlayerAction wait = new(PlayerActionKind.Wait);
        Assert.Equal(scene.Apply(wait), replay.Apply(wait));
        Assert.Null(resumed.Error);
        Assert.Equal(2208, Assert.Single(resumed.CapturePresentationSounds(0)).SampleIndex);
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(session.State), JsonSerializer.SerializeToElement(restored.State)));
        audio.PresentWorldVehicleSounds(null);
        Assert.Equal(0, audio.SoundVoiceCount);
    }

    [Theory]
    [InlineData(32, 0, 60, -105)]
    [InlineData(33, 64, 92, -105)]
    [InlineData(34, 200, 127, -105)]
    [InlineData(35, -200, 0, -105)]
    [InlineData(36, 0, 60, -105)]
    [InlineData(37, 0, 60, -105)]
    [InlineData(38, 0, 60, -105)]
    [InlineData(39, 64, 92, -112)]
    [InlineData(40, 0, 60, -112)]
    [InlineData(132, 0, 60, -105)]
    [InlineData(48, 0, 60, -108)]
    [InlineData(48, 64, 92, -108)]
    [InlineData(48, 200, 127, -108)]
    [InlineData(50, 0, 80, -106)]
    [InlineData(50, 128, 112, -106)]
    [InlineData(50, 200, 127, -106)]
    public void Original_engine_sample_loops_with_native_speed_gain_without_restarting(int entity, int speed, int volume, int voice)
    {
        PcmMixer mixer = new();
        using FieldAudioPresentation audio = new(TestResources.GameDirectory, "") { OutputFactory = () => new(mixer) };
        audio.PresentWorldVehicleSounds(new(entity, speed, 0, 0));
        Assert.Null(audio.Error);
        Assert.Equal(1, audio.SoundVoiceCount);
        object active = Voices(audio)[voice]!;
        PcmAudioOutput.Buffer primary = Property<PcmAudioOutput.Buffer>(active, "Primary");
        PcmAudioOutput.Buffer? loop = Property<PcmAudioOutput.Buffer?>(active, "Loop");
        Assert.True(primary.IsPlaying);
        Assert.Equal(volume, Property<float>(active, "Volume"));
        int sample = entity switch
        {
            48 => 2788,
            50 => 2786,
            39 or 40 => 2785,
            _ => 2208
        };
        Assert.Equal(sample, Property<int>(active, "SampleIndex"));
        GlobalAudioSampleDescriptor descriptor = GlobalAudioFormat.Read(TestResources.GameDirectory, sample);
        Assert.True(loop is not null || (descriptor.PlaybackFlags & 1) != 0);
        short[] output = new short[8192];
        mixer.Render(output);
        if (volume > 0)
        {
            Assert.Contains(output, sample => sample != 0);
        }
        else
        {
            Assert.All(output, sample => Assert.Equal(0, sample));
        }
        int position = primary.PositionBytes;
        Assert.True(position > 0);
        audio.PresentWorldVehicleSounds(new(entity, 0, 0, 0));
        Assert.Same(active, Voices(audio)[voice]);
        Assert.Equal(position, primary.PositionBytes);
        Assert.Equal(entity == 50 ? 80 : 60, Property<float>(active, "Volume"));
        audio.PresentWorldVehicleSounds(new(0, 0, 0, 0));
        Assert.Equal(0, audio.SoundVoiceCount);
        Assert.True(primary.IsDisposed);
        Assert.True(loop is null || loop.IsDisposed);
    }

    [Theory]
    [InlineData(33, -400, 0)]
    [InlineData(34, 0, 64)]
    [InlineData(33, 400, 127)]
    public void Garden_water_wake_uses_height_gain_and_stops_when_leaving_water(byte ground, int height, int volume)
    {
        using FieldAudioPresentation audio = new(TestResources.GameDirectory, "") { OutputFactory = () => new(new PcmMixer()) };
        audio.PresentWorldVehicleSounds(new(48, 0, height, ground));
        Assert.Null(audio.Error);
        Assert.Equal(2, audio.SoundVoiceCount);
        object wake = Voices(audio)[-109]!;
        Assert.Equal(volume, Property<float>(wake, "Volume"));
        audio.PresentWorldVehicleSounds(new(48, 0, height, 0));
        Assert.Equal(1, audio.SoundVoiceCount);
        Assert.True(Property<PcmAudioOutput.Buffer>(wake, "Primary").IsDisposed);
        audio.PresentWorldVehicleSounds(new(50, 0, height, ground));
        Assert.Equal(1, audio.SoundVoiceCount);
        Assert.NotNull(Voices(audio)[-106]);
        audio.PresentWorldVehicleSounds(null);
        Assert.Equal(0, audio.SoundVoiceCount);
    }

    private static IDictionary Voices(FieldAudioPresentation audio) => (IDictionary)typeof(FieldAudioPresentation).GetField("voices", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(audio)!;

    private static T Property<T>(object instance, string name) => (T)instance.GetType().GetProperty(name)!.GetValue(instance)!;

}
