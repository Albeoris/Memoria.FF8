using System.Diagnostics;
using Memoria.FF8.Assets;
using Memoria.FF8.Assets.Remastered;
using Memoria.FF8.Audio;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class RemasteredDualMusicTests
{
    [Fact]
    public async Task MountedTownAndSeaMusicRemainIndependentAcrossSecondaryGainAndStop()
    {
        string game = TestResources.GameDirectory;
        Assert.SkipUnless(File.Exists(Path.Combine(game, "main.zzz")), "An installed Remastered profile is required.");
        using RemasteredGameDataSource source = new(game);
        string tools = MediaToolsInstallation.ResolveDirectory();
        Assert.SkipUnless(File.Exists(MediaToolsInstallation.ResolveExecutable(tools, "ffmpeg")), "The configured media decoder is required.");
        PcmMixer mixer = new();
        using FieldAudioPresentation audio = new(game, tools) { FindVorbisMusic = source.FindVorbisMusic, OutputFactory = () => new(mixer) };
        audio.PlayMusic(42, 0, 127, 106, identityResolved: true);
        await Ready(audio, 1);
        AssertAudible(mixer);
        audio.PlayMusic(44, 1, 60, 110, identityResolved: true);
        await Ready(audio, 2);
        Assert.Equal(new[] { 42, 44 }, audio.CapturePlaybackPositions()!.Music.Select(track => track.MusicId));
        audio.SetMusicGain(1, null, 0, 0);
        AssertAudible(mixer);
        audio.SetMusicGain(0, null, 0, 0);
        audio.SetMusicGain(1, null, 60, 0);
        AssertAudible(mixer);
        audio.SetMusicGain(0, null, 127, 0);
        audio.Execute(new NativeMusicStop(1, 102, 0, 0, 0, 0, 1, 1, 1, true, GlobalSoundBackendStatus.Muted));
        AssertAudible(mixer);
        Assert.Equal(42, Assert.Single(audio.CapturePlaybackPositions()!.Music).MusicId);
    }

    [Fact]
    public async Task Focus_pause_freezes_a_new_secondary_fade_until_output_resumes()
    {
        string game = TestResources.GameDirectory;
        Assert.SkipUnless(File.Exists(Path.Combine(game, "main.zzz")), "An installed Remastered profile is required.");
        string tools = MediaToolsInstallation.ResolveDirectory();
        Assert.SkipUnless(File.Exists(MediaToolsInstallation.ResolveExecutable(tools, "ffmpeg")), "The configured media decoder is required.");
        using RemasteredGameDataSource source = new(game);
        PcmMixer mixer = new();
        using FieldAudioPresentation audio = new(game, tools) { FindVorbisMusic = source.FindVorbisMusic, OutputFactory = () => new(mixer) };
        audio.PlayMusic(44, 1, 60, 125, identityResolved: true);
        await Ready(audio, 1);
        audio.SetFocusPaused(true);
        audio.SetMusicGain(1, null, 0, 180);
        await Task.Delay(250, TestContext.Current.CancellationToken);
        audio.Update();
        short[] silence = new short[4096];
        mixer.Render(silence);
        Assert.All(silence, sample => Assert.Equal(0, sample));
        audio.SetFocusPaused(false);
        audio.Update();
        AssertAudible(mixer);
        await Task.Delay(250, TestContext.Current.CancellationToken);
        audio.Update();
        mixer.Render(silence);
        Assert.All(silence, sample => Assert.Equal(0, sample));
    }

    private static void AssertAudible(PcmMixer mixer)
    {
        short[] pcm = new short[44100];
        mixer.Render(pcm);
        Assert.Contains(pcm, sample => sample != 0);
    }

    private static async Task Ready(FieldAudioPresentation audio, int count)
    {
        Stopwatch clock = Stopwatch.StartNew();
        while (audio.CapturePlaybackPositions()?.Music.Length != count && clock.Elapsed < TimeSpan.FromSeconds(30))
        {
            audio.Update();
            Assert.Null(audio.Error);
            await Task.Delay(5);
        }
        Assert.Equal(count, audio.CapturePlaybackPositions()!.Music.Length);
    }
}
