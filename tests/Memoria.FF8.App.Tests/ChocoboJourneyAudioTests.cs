using System.Buffers.Binary;
using System.Collections.Immutable;
using Memoria.FF8.Assets;
using Memoria.FF8.Assets.Remastered;
using Memoria.FF8.Audio;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;
using Memoria.FF8.Tests;

namespace Memoria.FF8.App.Tests;

public sealed class ChocoboJourneyAudioTests
{
    [Fact]
    public void Effect_waves_use_the_shared_mixer_gain_and_release_on_pause()
    {
        PcmMixer mixer = new();
        using PcmAudioOutput output = new(mixer);
        int reads = 0;
        using ChocoboJourneyAudio audio = new(output, _ =>
        {
            reads++;
            return TestWave();
        });
        short[] frames = new short[64];
        audio.Play(113, 0);
        mixer.Render(frames);
        Assert.All(frames, sample => Assert.Equal(0, sample));
        Assert.Equal(0, reads);

        audio.Play(113, 100);
        mixer.Render(frames);
        short full = frames.Max();
        Assert.True(full > 0);
        audio.Update(50);
        mixer.Render(frames);
        Assert.InRange(frames.Max(), (short)1, (short)(full - 1));
        audio.Stop();
        mixer.Render(frames);
        Assert.All(frames, sample => Assert.Equal(0, sample));
        audio.Play(113, 25);
        Assert.Equal(1, reads);
        audio.Update(0);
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
        (ChocoboWorldPresentationAssets resources, string installedBank) = LocalClassicPresentation(edition);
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
    [InlineData(GameDataEdition.Classic)]
    [InlineData(GameDataEdition.Remastered)]
    public void Journey_music_is_independent_of_effects_and_silences_during_pause(GameDataEdition edition)
    {
        (ChocoboWorldPresentationAssets resources, _) = LocalClassicPresentation(edition);
        PcmMixer mixer = new(8000);
        using PcmAudioOutput output = new(mixer);
        using ChocoboJourneyAudio audio = RecreateGame.CreateChocoboJourneyAudio(resources, null, new(), output, "");
        ChocoboWorldPlayState travel = new() { World = ImmutableArray.CreateRange(new byte[512]).SetItem(47, 1), RandomSeed = 17 };
        audio.UpdatePlaybackState(null, travel, 100);
        short[] frames = new short[4096];
        Assert.True(SpinWait.SpinUntil(() =>
        {
            audio.UpdateMusic(100);
            mixer.Render(frames);
            return frames.Any(sample => sample != 0);
        }, TimeSpan.FromSeconds(5)));
        audio.UpdateMusic(0);
        audio.Play(115, 100);
        mixer.Render(frames);
        Assert.Contains(frames, sample => sample != 0);
        audio.Pause();
        mixer.Render(frames);
        Assert.All(frames, sample => Assert.Equal(0, sample));
        audio.UpdateMusic(100);
        mixer.Render(frames);
        Assert.Contains(frames, sample => sample != 0);
        audio.UpdatePlaybackState(travel, travel with { World = travel.World.SetItem(47, 8) }, 0);
        mixer.Render(frames);
        Assert.All(frames, sample => Assert.Equal(0, sample));
    }

    private static (ChocoboWorldPresentationAssets Resources, string Bank) LocalClassicPresentation(GameDataEdition edition)
    {
        string directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(PlayerLoadPresentationTests.InstalledDirectory(edition)));
        Assert.SkipUnless(File.Exists(Path.Combine(directory, "Chocobo_EN.exe")), "Select an installation containing a local Classic companion.");
        using GameAssets game = new(directory);
        Assert.Equal(edition, game.Resources.Source.Edition);
        ChocoboWorldPresentationAssets? resources = game.ReadChocoboWorldPresentationAssets();
        Assert.NotNull(resources);
        Assert.Equal(directory, resources.CompanionDirectory);
        string? bank = RecreateGame.ChocoboInstrumentBank(resources);
        Assert.SkipUnless(bank is not null, "Install the local Classic instrument bank.");
        return (resources, bank);
    }

    [Fact]
    public void Missing_preferences_choose_the_available_preset_and_custom_tracks_round_trip()
    {
        UiPreferences old = System.Text.Json.JsonSerializer.Deserialize<UiPreferences>("{}")!;
        Assert.Equal(ChocoboAudioPreset.Classic, old.ChocoboAudio.EffectivePreset(true));
        Assert.Equal(ChocoboAudioPreset.Memoria, old.ChocoboAudio.EffectivePreset(false));
        UiPreferences saved = old with { ChocoboAudio = (old.ChocoboAudio with { Preset = ChocoboAudioPreset.Custom }).WithTrack(ChocoboAudioCue.MogArrival, 13) };
        string json = System.Text.Json.JsonSerializer.Serialize(saved);
        UiPreferences restored = System.Text.Json.JsonSerializer.Deserialize<UiPreferences>(json)!;
        Assert.Equal(13, restored.ChocoboAudio.Track(ChocoboAudioCue.MogArrival));
        Assert.Null(restored.ChocoboAudio.Track(ChocoboAudioCue.Travel));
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

    [Fact]
    public void Musical_jingle_uses_music_volume_and_resumes_after_pause()
    {
        PcmMixer mixer = new();
        using PcmAudioOutput output = new(mixer);
        ResourceKey key = new("data/music/000s-lose.ogg");
        ResourceContent song = new(key, "ogg", 0, "test", () => Stream.Null);
        byte[] pcm = new byte[44100 * 4];
        for (int offset = 0; offset < pcm.Length; offset += sizeof(short))
        {
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(offset), 12000);
        }
        using ChocoboJourneyAudio audio = new(output, _ => default)
        {
            FindJingle = id => id == ChocoboJourneyAudio.SceneJingleWave ? song : null,
            DecodeJingle = (_, _, _) => Task.FromResult(new PcmAudio(pcm, 44100, 2))
        };
        var scene = new ChocoboWorldPlayState
        {
            World = ImmutableArray.CreateRange(new byte[512]).SetItem(47, 2).SetItem(48, 4).SetItem(52, 1).SetItem(55, 1),
            RandomSeed = 17
        };
        audio.PreloadJingles();
        audio.UpdatePlaybackState(scene, scene, soundVolume: 0);
        short[] frames = new short[64];
        Assert.True(SpinWait.SpinUntil(() =>
        {
            audio.UpdateMusic(100);
            mixer.Render(frames);
            return frames.Any(sample => sample != 0);
        }, TimeSpan.FromSeconds(5)));
        audio.Pause();
        mixer.Render(frames);
        Assert.All(frames, sample => Assert.Equal(0, sample));
        audio.UpdateMusic(100);
        mixer.Render(frames);
        Assert.Contains(frames, sample => sample != 0);
        audio.UpdateMusic(0);
        mixer.Render(frames);
        Assert.All(frames, sample => Assert.Equal(0, sample));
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

    [Theory]
    [InlineData(ChocoboWorldMusic.Travel, 1)]
    [InlineData(ChocoboWorldMusic.Battle, 3)]
    [InlineData(ChocoboWorldMusic.Victory, 3)]
    public async Task Remastered_music_and_effects_are_available_without_the_companion(ChocoboWorldMusic track, byte phase)
    {
        string directory = PlayerLoadPresentationTests.InstalledDirectory(GameDataEdition.Remastered);
        string tools = MediaToolsInstallation.ResolveDirectory();
        Assert.SkipUnless(File.Exists(MediaToolsInstallation.ResolveExecutable(tools, "ffmpeg")), "Set MEMORIA_FF8_MEDIA_TOOLS to the FFmpeg directory.");
        using GameAssets game = new(directory);
        RemasteredGameDataSource source = Assert.IsType<RemasteredGameDataSource>(game.Resources.GetSource<RemasteredGameDataSource>());
        ChocoboJourneyInstalledAudio installed = new(game.Resources, source.FindVorbisMusic);
        foreach (int id in new[] { 111, 113, 121 })
        {
            PcmAudio sound = Assert.Single(installed.ReadEffect(id));
            Assert.Contains(sound.Bytes, sample => sample != 0);
        }
        int levelUp = EventEngine.MapGlobalSoundSample(new NativeMusicCatalog(game.Resources).MenuSound((int)MenuSound.LevelUp));
        Assert.Equal(PcmAudioDecoder.ReadSample(game.Resources, levelUp).Bytes, Assert.Single(installed.ReadEffect(ChocoboJourneyAudio.LevelUpWave)).Bytes);
        IReadOnlyList<PcmAudio> entry = installed.ReadEffect(ChocoboJourneyAudio.BattleStartWave);
        Assert.Equal(3, entry.Count);
        for (int index = 0; index < entry.Count; index++)
        {
            PcmAudio expected = PcmAudioDecoder.ReadSample(game.Resources, 10 + index);
            Assert.Equal(expected.Bytes, entry[index].Bytes);
        }
        Assert.Empty(installed.ReadEffect(ChocoboJourneyAudio.RestWave));
        int itemUsed = EventEngine.MapGlobalSoundSample(new NativeMusicCatalog(game.Resources).MenuSound((int)MenuSound.ItemUsed));
        Assert.Equal(PcmAudioDecoder.ReadSample(game.Resources, itemUsed).Bytes, Assert.Single(installed.ReadEffect(ChocoboJourneyAudio.FindWave)).Bytes);

        ResourceContent song = Assert.IsType<ResourceContent>(installed.FindMusic(track));
        if (track == ChocoboWorldMusic.Victory)
        {
            Assert.EndsWith("/001s-win.ogg", song.Key.Path, StringComparison.Ordinal);
        }
        else if (track == ChocoboWorldMusic.Battle)
        {
            Assert.EndsWith("/005s-battle.ogg", song.Key.Path, StringComparison.Ordinal);
        }
        PreparedPcmMusic prepared = await ChocoboJourneyInstalledAudio.DecodeMusic(tools, track, song, TestContext.Current.CancellationToken);
        Assert.Equal(track != ChocoboWorldMusic.Victory, prepared.Repeats);
        Assert.True(prepared.EndFrames > prepared.Pcm.SampleRate);

        PcmMixer mixer = new();
        using PcmAudioOutput output = new(mixer);
        using ChocoboJourneyAudio audio = new(output, _ => default)
        {
            FindFallbackMusic = installed.FindMusic,
            ReadFallbackEffect = installed.ReadEffect,
            DecodeVorbis = (requested, content, _) =>
            {
                Assert.Equal(track, requested);
                Assert.Equal(song.Key, content.Key);
                return Task.FromResult(prepared);
            }
        };
        var play = new ChocoboWorldPlayState { World = ImmutableArray.CreateRange(new byte[512]).SetItem(47, phase), RandomSeed = 17 };
        short[] frames = new short[4096];
        if (track == ChocoboWorldMusic.Victory)
        {
            var victory = play with { World = play.World.SetItem(52, 16) };
            audio.UpdatePlaybackState(play, victory, 0);
        }
        else
        {
            audio.UpdatePlaybackState(null, play, 0);
        }
        Assert.True(SpinWait.SpinUntil(() =>
        {
            audio.UpdateMusic(100);
            mixer.Render(frames);
            return frames.Any(sample => sample != 0);
        }, TimeSpan.FromSeconds(5)));
        audio.Pause();
        mixer.Render(frames);
        Assert.All(frames, sample => Assert.Equal(0, sample));
        audio.Play(115, 100);
        mixer.Render(frames);
        Assert.Contains(frames, sample => sample != 0);
    }

    [Fact]
    public void Victory_wave_override_takes_precedence_over_the_installed_fanfare()
    {
        PcmMixer mixer = new();
        using PcmAudioOutput output = new(mixer);
        using ChocoboJourneyAudio audio = new(output, id => id == ChocoboJourneyAudio.WinWave ? TestWave() : default)
        {
            FindFallbackMusic = _ => throw new InvalidOperationException("The selected victory wave should play by itself.")
        };
        var battle = new ChocoboWorldPlayState { World = ImmutableArray.CreateRange(new byte[512]).SetItem(47, 3), RandomSeed = 17 };
        var victory = battle with { World = battle.World.SetItem(52, 16) };
        audio.UpdatePlaybackState(battle, victory, 100);
        audio.UpdateMusic(100);
        short[] frames = new short[64];
        mixer.Render(frames);
        Assert.Contains(frames, sample => sample != 0);
    }

    private static ImmutableArray<byte> TestWave()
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
            BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(offset), 8000);
        }
        return ImmutableArray.CreateRange(wave);
    }
}
