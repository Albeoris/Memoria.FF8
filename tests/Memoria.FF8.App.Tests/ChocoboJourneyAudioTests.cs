using System.Buffers.Binary;
using System.Collections.Immutable;
using Memoria.FF8.Assets;
using Memoria.FF8.Assets.Remastered;
using Memoria.FF8.Audio;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class ChocoboJourneyAudioTests
{
    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void Victory_plays_the_selected_wave_with_effects_volume_and_releases_on_pause()
    {
        var original = new ChocoboWorldPresentationAssets(ImmutableDictionary<int, ChocoboWorldBitmap>.Empty, ImmutableDictionary<int, ImmutableArray<byte>>.Empty.Add(110, TestWave(8000)));
        var selected = ChocoboWorldPresentationAssets.Overlay(original, [new(ChocoboWorldPresentationResource.WaveKey(110), "wav", 1, "test", TestWave(12000).ToArray())]);
        Assert.NotNull(selected);
        PcmMixer mixer = new();
        using PcmAudioOutput output = new(mixer);
        using ChocoboJourneyAudio audio = new(output, selected, "");
        short[] frames = new short[64];
        var battle = State(3);
        var victory = State(3, step: 16);
        audio.UpdatePlaybackState(battle, victory, soundVolume: 0);
        mixer.Render(frames);
        Assert.All(frames, sample => Assert.Equal(0, sample));

        audio.UpdatePlaybackState(battle, victory, soundVolume: 100);
        audio.UpdateMusic(0);
        mixer.Render(frames);
        Assert.All(frames, sample => Assert.Equal(12000, sample));
        audio.Update(50);
        mixer.Render(frames);
        Assert.InRange(frames.Max(), (short)5900, (short)6100);
        audio.Pause();
        audio.Update(100);
        mixer.Render(frames);
        Assert.All(frames, sample => Assert.Equal(0, sample));
    }

    [Fact]
    public void Native_effects_follow_phase_and_scene_cues_instead_of_hit_or_item_changes()
    {
        byte[] image = new byte[512];
        image[1] = 1;
        image[47] = 3;
        image[52] = 2;
        ChocoboWorldPlayState waiting = new() { World = ImmutableArray.CreateRange(image), RandomSeed = 17 };
        ChocoboWorldPlayState strike = waiting with { World = waiting.World.SetItem(52, 5).SetItem(56, 4) };
        Assert.Null(ChocoboJourneyAudio.Cue(waiting, strike));
        Assert.Null(ChocoboJourneyAudio.Cue(strike, strike));
        ChocoboWorldPlayState win = strike with { World = strike.World.SetItem(52, 16) };
        Assert.Equal(110, ChocoboJourneyAudio.Cue(strike, win));
        ChocoboWorldPlayState recovery = strike with { World = strike.World.SetItem(47, 8) };
        Assert.Equal(113, ChocoboJourneyAudio.Cue(strike, recovery));
        ChocoboWorldPlayState encounter = waiting with { World = waiting.World.SetItem(47, 2).SetItem(48, 6).SetItem(52, 0) };
        Assert.Equal(115, ChocoboJourneyAudio.Cue(encounter, waiting));
        Assert.Null(ChocoboJourneyAudio.Cue(recovery, encounter));
        ChocoboWorldPlayState findCue = encounter with { World = encounter.World.SetItem(52, 1).SetItem(55, 2) };
        ChocoboWorldPlayState nextClip = findCue with { World = findCue.World.SetItem(55, 3), AnimationTicks = 22 };
        Assert.Equal(121, ChocoboJourneyAudio.Cue(findCue, nextClip));
        ChocoboWorldPlayState found = encounter with { World = encounter.World.SetItem(47, 1).SetItem(20, 1) };
        Assert.Null(ChocoboJourneyAudio.Cue(encounter, found));
        ChocoboWorldPlayState levelUp = found with { World = found.World.SetItem(1, 2) };
        Assert.Equal(111, ChocoboJourneyAudio.Cue(found, levelUp));
    }

    [Theory]
    [InlineData(GameDataEdition.Classic, ChocoboWorldMusic.Travel, 48d)]
    [InlineData(GameDataEdition.Classic, ChocoboWorldMusic.Battle, 79.66589255625)]
    [InlineData(GameDataEdition.Remastered, ChocoboWorldMusic.Travel, 48d)]
    [InlineData(GameDataEdition.Remastered, ChocoboWorldMusic.Battle, 79.66589255625)]
    public void Installed_music_renders_and_repeats_at_its_stream_timing(GameDataEdition edition, ChocoboWorldMusic track, double duration)
    {
        (ChocoboWorldPresentationAssets resources, string installedBank) = InstalledPresentation(edition);
        Assert.True(resources.TryGetMusicStream(track, out var stream));
        MusicSegment segment = MusicSegment.ReadMidiStream(stream.AsSpan(), 480);
        Assert.Equal(duration, segment.SecondsAt(segment.Length), precision: 8);
        const int sampleRate = 8000;
        SegmentSynthesizer synth = new(new DlsBank(File.ReadAllBytes(installedBank)), sampleRate);
        synth.Play(segment, ChocoboJourneyAudio.MusicBankGain);
        int audibleFrames = 0;
        double peak = 0;
        for (int frame = 0; frame < (int)((duration + 0.1) * sampleRate); frame++)
        {
            synth.RenderFrame(out double left, out double right);
            peak = Math.Max(peak, Math.Max(Math.Abs(left), Math.Abs(right)));
            if (Math.Abs(left) + Math.Abs(right) > 0.001)
            {
                audibleFrames++;
            }
        }
        Assert.True(audibleFrames > sampleRate);
        Assert.True(peak < short.MaxValue);
        Assert.True(synth.IsPlaying);
        Assert.InRange(synth.PositionSeconds, 0.099, 0.101);
    }

    [Theory]
    [InlineData(GameDataEdition.Classic, ChocoboWorldMusic.Travel, 1)]
    [InlineData(GameDataEdition.Classic, ChocoboWorldMusic.Battle, 3)]
    [InlineData(GameDataEdition.Remastered, ChocoboWorldMusic.Travel, 1)]
    [InlineData(GameDataEdition.Remastered, ChocoboWorldMusic.Battle, 3)]
    public void Journey_music_matches_the_companion_stream_and_bank_through_pause_and_volume_changes(GameDataEdition edition, ChocoboWorldMusic track, byte phase)
    {
        (ChocoboWorldPresentationAssets journey, string bankPath) = InstalledPresentation(edition);
        var original = Assert.IsType<ChocoboWorldPresentationAssets>(NativeChocoboWorldPresentationReader.TryRead(Path.Combine(journey.CompanionDirectory!, "Chocobo_EN.exe")));
        Assert.True(original.TryGetMusicStream(track, out var events));
        const int sampleRate = 8000;
        var reference = new SegmentSynthesizer(new DlsBank(File.ReadAllBytes(bankPath)), sampleRate);
        reference.Play(MusicSegment.ReadMidiStream(events.AsSpan(), 480), ChocoboJourneyAudio.MusicBankGain);
        PcmMixer expectedMixer = new(sampleRate);
        expectedMixer.Add(reference);
        PcmMixer mixer = new(sampleRate);
        using PcmAudioOutput output = new(mixer);
        using GameAssets game = new(PlayerLoadPresentationTests.InstalledDirectory(edition));
        var source = game.Resources.GetSource<RemasteredGameDataSource>();
        var installed = new ChocoboJourneyInstalledAudio(game.Resources, path => source?.FindVorbisMusic(path));
        var classic = new ChocoboAudioSettings { Preset = ChocoboAudioPreset.Classic };
        using ChocoboJourneyAudio audio = new(output, journey, "", installed, classic);
        ChocoboWorldPlayState play = State(phase);
        audio.UpdatePlaybackState(null, play, soundVolume: 0);
        short[] actual = new short[4096];
        short[] expected = new short[actual.Length];
        expectedMixer.Render(expected);
        Assert.Contains(expected, sample => sample != 0);
        Assert.True(SpinWait.SpinUntil(() =>
        {
            audio.UpdateMusic(100);
            mixer.Render(actual);
            return actual.Any(sample => sample != 0);
        }, TimeSpan.FromSeconds(5)));
        Assert.Equal(expected, actual);

        audio.Pause();
        mixer.Render(actual);
        Assert.All(actual, sample => Assert.Equal(0, sample));
        audio.UpdateMusic(50);
        reference.Volume(FieldAudioPresentation.OutputGain(ChocoboJourneyAudio.MusicBankGain, 50));
        expectedMixer.Render(expected);
        mixer.Render(actual);
        Assert.Equal(expected, actual);
        audio.UpdateMusic(0);
        audio.Play(ChocoboJourneyAudio.BattleStartWave, 100);
        mixer.Render(actual);
        Assert.Contains(actual, sample => sample != 0);
        audio.Update(0);
        mixer.Render(actual);
        Assert.All(actual, sample => Assert.Equal(0, sample));
        audio.UpdatePlaybackState(play, State(8), soundVolume: 0);
        audio.UpdateMusic(100);
        mixer.Render(actual);
        Assert.All(actual, sample => Assert.Equal(0, sample));
    }

    [Theory]
    [InlineData(GameDataEdition.Classic)]
    [InlineData(GameDataEdition.Remastered)]
    public void Gameplay_cues_play_the_complete_companion_waves(GameDataEdition edition)
    {
        (ChocoboWorldPresentationAssets journey, _) = InstalledPresentation(edition);
        var original = Assert.IsType<ChocoboWorldPresentationAssets>(NativeChocoboWorldPresentationReader.TryRead(Path.Combine(journey.CompanionDirectory!, "Chocobo_EN.exe")));
        using GameAssets game = new(PlayerLoadPresentationTests.InstalledDirectory(edition));
        var source = game.Resources.GetSource<RemasteredGameDataSource>();
        var installed = new ChocoboJourneyInstalledAudio(game.Resources, path => source?.FindVorbisMusic(path));
        var custom = new ChocoboAudioSettings { Preset = ChocoboAudioPreset.Custom }.WithTrack(ChocoboAudioCue.Travel, 1);
        var travel = State(1);
        var battle = State(3);
        var scene = State(2, kind: 4, step: 1, clip: 1);
        var arrival = State(2, kind: 0, step: 1, clip: 1, ticks: 163);
        var mog = arrival with { AnimationTicks = 105 };
        var find = State(2, kind: 5, step: 1, clip: 2);
        foreach (var (before, after, waveId) in new[]
        {
            (travel, battle, 115),
            (battle, State(3, step: 16), 110),
            (battle, State(8), 113),
            (travel, State(9), 117),
            (travel, travel with { World = travel.World.SetItem(1, 2) }, 111),
            (scene, scene, 118),
            (arrival, arrival, 119),
            (mog, mog, 120),
            (find, find, 121)
        })
        {
            Assert.True(original.TryGetWave(waveId, out var bytes));
            var expected = WaveFileDecoder.Read(bytes.ToArray());
            Assert.Equal(1, expected.Channels);
            var mixer = new PcmMixer(expected.SampleRate);
            using PcmAudioOutput output = new(mixer);
            using ChocoboJourneyAudio audio = new(output, journey, "", installed, custom);
            audio.UpdatePlaybackState(before, after, soundVolume: 100);
            audio.UpdateMusic(0);
            short[] stereo = new short[expected.Pcm.Length];
            mixer.Render(stereo);
            for (int index = 0; index < stereo.Length; index += 2)
            {
                short mono = BinaryPrimitives.ReadInt16LittleEndian(expected.Pcm.AsSpan(index));
                Assert.Equal(mono, stereo[index]);
                Assert.Equal(mono, stereo[index + 1]);
            }
            mixer.Render(stereo.AsSpan(0, 2));
            Assert.Equal(0, stereo[0]);
            Assert.Equal(0, stereo[1]);
        }
    }

    [Theory]
    [InlineData(GameDataEdition.Classic)]
    [InlineData(GameDataEdition.Remastered)]
    public async Task Custom_travel_changes_only_its_slot_and_clearing_it_restores_companion_music(GameDataEdition edition)
    {
        (ChocoboWorldPresentationAssets journey, _) = InstalledPresentation(edition);
        using GameAssets game = new(PlayerLoadPresentationTests.InstalledDirectory(edition));
        var source = game.Resources.GetSource<RemasteredGameDataSource>();
        var installed = new ChocoboJourneyInstalledAudio(game.Resources, path => source?.FindVorbisMusic(path));
        string tools = MediaToolsInstallation.ResolveDirectory();
        if (edition == GameDataEdition.Remastered)
        {
            Assert.SkipUnless(File.Exists(MediaToolsInstallation.ResolveExecutable(tools, "ffmpeg")), "Set MEMORIA_FF8_MEDIA_TOOLS to the FFmpeg directory.");
        }
        var classic = new ChocoboAudioSettings { Preset = ChocoboAudioPreset.Classic };
        var custom = new ChocoboAudioSettings { Preset = ChocoboAudioPreset.Custom }.WithTrack(ChocoboAudioCue.Travel, 1);
        var selected = Assert.IsType<ResourceContent>(installed.FindTrack(1));
        short[] winner = await RenderInstalled(selected, ChocoboWorldMusic.Travel);
        short[] original = RenderJourney(classic, 1);
        Assert.False(original.AsSpan().SequenceEqual(winner));
        Assert.Equal(winner, RenderJourney(custom, 1));
        Assert.Equal(original, RenderJourney(custom.WithTrack(ChocoboAudioCue.Travel, null), 1));
        Assert.Equal(original, RenderJourney(custom.WithTrack(ChocoboAudioCue.Travel, int.MaxValue), 1));
        Assert.Equal(RenderJourney(classic, 3), RenderJourney(custom, 3));
        var automatic = System.Text.Json.JsonSerializer.Deserialize<ChocoboAudioSettings>("{\"Preset\":\"Automatic\",\"Tracks\":{\"Travel\":1}}")!;
        Assert.Equal(original, RenderJourney(automatic, 1));

        var memoria = new ChocoboAudioSettings { Preset = ChocoboAudioPreset.Memoria };
        var battleSong = Assert.IsType<ResourceContent>(installed.FindMusic(ChocoboWorldMusic.Battle));
        Assert.Equal(await RenderInstalled(battleSong, ChocoboWorldMusic.Battle), RenderJourney(memoria, 3));
        Assert.Equal(winner, RenderJourney(memoria, 3, victory: true));

        short[] RenderJourney(ChocoboAudioSettings settings, byte phase, bool victory = false)
        {
            var mixer = new PcmMixer(8000);
            using PcmAudioOutput output = new(mixer);
            using ChocoboJourneyAudio audio = new(output, journey, tools, installed, settings);
            var play = State(phase);
            if (victory)
            {
                audio.UpdatePlaybackState(play, State(3, step: 16), soundVolume: 0);
            }
            else
            {
                audio.UpdatePlaybackState(null, play, soundVolume: 0);
            }
            return FirstAudibleBlock(mixer, () => audio.UpdateMusic(100));
        }

        async Task<short[]> RenderInstalled(ResourceContent track, ChocoboWorldMusic cue)
        {
            var mixer = new PcmMixer(8000);
            using PcmAudioOutput output = new(mixer);
            if (edition == GameDataEdition.Classic)
            {
                var segment = await installed.DecodeSegment(track, mixer.SampleRate, uint.MaxValue, TestContext.Current.CancellationToken);
                segment.Volume(ChocoboJourneyAudio.MusicBankGain);
                output.AddSource(segment, output.Music);
                return FirstAudibleBlock(mixer);
            }
            var music = await ChocoboJourneyInstalledAudio.DecodeMusic(tools, cue, track, TestContext.Current.CancellationToken);
            using var voice = music.Start(output, 0, false, ChocoboJourneyAudio.MusicBankGain, 100, false);
            return FirstAudibleBlock(mixer);
        }
    }

    private static short[] FirstAudibleBlock(PcmMixer mixer, Action? update = null)
    {
        short[] samples = new short[4096];
        Assert.True(SpinWait.SpinUntil(() =>
        {
            update?.Invoke();
            mixer.Render(samples);
            return samples.Any(sample => sample != 0);
        }, TimeSpan.FromSeconds(15)));
        return samples;
    }

    [Theory]
    [InlineData(GameDataEdition.Classic)]
    [InlineData(GameDataEdition.Remastered)]
    public async Task Custom_jingle_overrides_a_wave_mod_and_uses_music_volume_and_pause(GameDataEdition edition)
    {
        (ChocoboWorldPresentationAssets journey, _) = InstalledPresentation(edition);
        using GameAssets game = new(PlayerLoadPresentationTests.InstalledDirectory(edition));
        var source = game.Resources.GetSource<RemasteredGameDataSource>();
        var installed = new ChocoboJourneyInstalledAudio(game.Resources, path => source?.FindVorbisMusic(path));
        string tools = MediaToolsInstallation.ResolveDirectory();
        if (edition == GameDataEdition.Remastered)
        {
            Assert.SkipUnless(File.Exists(MediaToolsInstallation.ResolveExecutable(tools, "ffmpeg")), "Set MEMORIA_FF8_MEDIA_TOOLS to the FFmpeg directory.");
        }
        var resources = ChocoboWorldPresentationAssets.Overlay(journey, [new(ChocoboWorldPresentationResource.WaveKey(118), "wav", 1, "test", TestWave(12000).ToArray())]);
        var custom = new ChocoboAudioSettings { Preset = ChocoboAudioPreset.Custom }.WithTrack(ChocoboAudioCue.SceneJingle, 13);
        var selected = Assert.IsType<ResourceContent>(installed.FindTrack(13));
        PcmAudio jingle = await installed.DecodeJingle(tools, 118, selected, TestContext.Current.CancellationToken);
        var reference = new PcmMixer();
        using var expectedVoice = reference.Create(jingle.Bytes, jingle.SampleRate, jingle.Channels);
        expectedVoice.Play(repeat: false);
        var mixer = new PcmMixer();
        using PcmAudioOutput output = new(mixer);
        using ChocoboJourneyAudio audio = new(output, resources, tools, installed, custom);
        var scene = State(2, kind: 4, step: 1, clip: 1);
        audio.UpdatePlaybackState(scene, scene, soundVolume: 0);
        short[] expected = FirstAudibleBlock(reference);
        short[] actual = FirstAudibleBlock(mixer, () => audio.UpdateMusic(100));
        Assert.Equal(expected, actual);
        audio.Pause();
        mixer.Render(actual);
        Assert.All(actual, sample => Assert.Equal(0, sample));
        audio.UpdateMusic(50);
        expectedVoice.Volume(FieldAudioPresentation.OutputGain(0, 50));
        reference.Render(expected);
        mixer.Render(actual);
        Assert.Equal(expected, actual);
        audio.UpdateMusic(0);
        mixer.Render(actual);
        Assert.All(actual, sample => Assert.Equal(0, sample));

        using ChocoboJourneyAudio cleared = new(output, resources, tools, installed, custom.WithTrack(ChocoboAudioCue.SceneJingle, null));
        cleared.UpdatePlaybackState(scene, scene, soundVolume: 100);
        cleared.UpdateMusic(0);
        mixer.Render(actual.AsSpan(0, 64));
        Assert.All(actual.Take(64), sample => Assert.Equal(12000, sample));
    }

    [Theory]
    [InlineData(GameDataEdition.Classic)]
    [InlineData(GameDataEdition.Remastered)]
    public void Memoria_plays_the_installed_battle_effects_and_keeps_rest_silent(GameDataEdition edition)
    {
        (ChocoboWorldPresentationAssets journey, _) = InstalledPresentation(edition);
        using GameAssets game = new(PlayerLoadPresentationTests.InstalledDirectory(edition));
        var source = game.Resources.GetSource<RemasteredGameDataSource>();
        var installed = new ChocoboJourneyInstalledAudio(game.Resources, path => source?.FindVorbisMusic(path));
        var mixer = new PcmMixer();
        using PcmAudioOutput output = new(mixer);
        using ChocoboJourneyAudio audio = new(output, journey, "", installed, new ChocoboAudioSettings { Preset = ChocoboAudioPreset.Memoria });
        audio.UpdatePlaybackState(State(1), State(3), soundVolume: 100);
        var reference = new PcmMixer();
        using PcmAudioOutput expectedOutput = new(reference);
        foreach (int id in new[] { 10, 11, 12 })
        {
            var sample = PcmAudioDecoder.ReadSample(game.Resources, id);
            var voice = expectedOutput.Create(sample.Bytes, sample.SampleRate, sample.Channels);
            voice.Play(loop: false);
        }
        Assert.Equal(FirstAudibleBlock(reference), FirstAudibleBlock(mixer));
        audio.Pause();
        audio.UpdatePlaybackState(State(1), State(9), soundVolume: 100);
        short[] actual = new short[4096];
        mixer.Render(actual);
        Assert.All(actual, sample => Assert.Equal(0, sample));
    }

    [Fact]
    public void Jingle_fade_only_changes_the_last_second_and_reaches_silence()
    {
        const int stereoFrame = 4;
        const int sampleRate = ChocoboJourneyInstalledAudio.SampleRate;
        byte[] pcm = new byte[2 * sampleRate * stereoFrame];
        for (int offset = 0; offset < pcm.Length; offset += sizeof(short))
        {
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(offset), 20000);
        }
        ChocoboJourneyInstalledAudio.FadeJingle(pcm);
        Assert.Equal(20000, BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(sampleRate * stereoFrame - stereoFrame)));
        Assert.Equal(20000, BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(sampleRate * stereoFrame)));
        Assert.InRange((int)BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(3 * sampleRate * stereoFrame / 2)), 9998, 10002);
        Assert.Equal(0, BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(pcm.Length - stereoFrame)));
        Assert.Equal(0, BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(pcm.Length - sizeof(short))));
    }

    [Theory]
    [InlineData(GameDataEdition.Remastered)]
    [InlineData(GameDataEdition.Classic)]
    public async Task Installed_jingles_decode_to_the_original_sample_lengths(GameDataEdition edition)
    {
        string directory = PlayerLoadPresentationTests.InstalledDirectory(edition);
        string tools = MediaToolsInstallation.ResolveDirectory();
        if (edition == GameDataEdition.Remastered)
        {
            Assert.SkipUnless(File.Exists(MediaToolsInstallation.ResolveExecutable(tools, "ffmpeg")), "Set MEMORIA_FF8_MEDIA_TOOLS to the FFmpeg directory.");
        }
        using GameAssets game = new(directory);
        var source = game.Resources.GetSource<RemasteredGameDataSource>();
        var installed = new ChocoboJourneyInstalledAudio(game.Resources, path => source?.FindVorbisMusic(path));
        foreach (var (cue, wave, frames, name) in new[]
        {
            (ChocoboAudioCue.SceneJingle, 118, 322556, "000s-lose"),
            (ChocoboAudioCue.MogArrival, 119, 87656, "013s-battle2"),
            (ChocoboAudioCue.MogScene, 120, 175960, "059s-pinch")
        })
        {
            int track = ChocoboJourneyInstalledAudio.JingleTrack(cue);
            Assert.Contains(installed.Tracks(), item => item.Id == track);
            ResourceContent song = Assert.IsType<ResourceContent>(installed.FindTrack(track));
            Assert.Equal(name, Path.GetFileNameWithoutExtension(song.Key.Path), ignoreCase: true);
            PcmAudio jingle = await installed.DecodeJingle(tools, wave, song, TestContext.Current.CancellationToken);
            Assert.Equal(frames * 4, jingle.Bytes.Length);
            Assert.Contains(jingle.Bytes, sample => sample != 0);
            Assert.Equal(new byte[4], jingle.Bytes[^4..]);
        }
    }

    private static ChocoboWorldPlayState State(byte phase, byte kind = 0, byte step = 0, byte clip = 0, int ticks = 0)
    {
        byte[] image = new byte[512];
        image[1] = 1;
        image[47] = phase;
        image[48] = kind;
        image[52] = step;
        image[55] = clip;
        return new ChocoboWorldPlayState { World = ImmutableArray.CreateRange(image), AnimationTicks = ticks, RandomSeed = 17 };
    }

    private static (ChocoboWorldPresentationAssets Resources, string Bank) InstalledPresentation(GameDataEdition edition)
    {
        string directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(PlayerLoadPresentationTests.InstalledDirectory(edition)));
        string bank = Path.Combine(directory, "Data", "Music", "dmusic", "FF8.dls");
        Assert.SkipUnless(File.Exists(Path.Combine(directory, "Chocobo_EN.exe")) && File.Exists(bank), "Select an installation containing the local Chocobo World companion and its instrument bank.");
        using GameAssets game = new(directory);
        Assert.Equal(edition, game.Resources.Source.Edition);
        ChocoboWorldPresentationAssets? resources = game.ReadChocoboWorldPresentationAssets();
        Assert.NotNull(resources);
        Assert.Equal(directory, resources.CompanionDirectory);
        Assert.Equal(bank, resources.InstrumentBankPath);
        return (resources, bank);
    }

    private static ImmutableArray<byte> TestWave(short sample)
    {
        byte[] wave = new byte[44 + 512];
        "RIFF"u8.CopyTo(wave);
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(4), wave.Length - 8);
        "WAVEfmt "u8.CopyTo(wave.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(22), 1);
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(24), 44100);
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(28), 88200);
        BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(32), 2);
        BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(34), 16);
        "data"u8.CopyTo(wave.AsSpan(36));
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(40), wave.Length - 44);
        for (int offset = 44; offset < wave.Length; offset += 2)
        {
            BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(offset), sample);
        }
        return ImmutableArray.CreateRange(wave);
    }
}
