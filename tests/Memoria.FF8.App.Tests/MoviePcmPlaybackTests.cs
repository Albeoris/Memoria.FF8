using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Memoria.FF8.Audio;
using Memoria.FF8.Media;

namespace Memoria.FF8.App.Tests;

public sealed class MoviePcmPlaybackTests
{
    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void PresentationClockFollowsAudiblePcmAcrossStallsAndDecoderUnderruns()
    {
        Queue<byte[]> chunks = new([new byte[4410 * 4]]);
        bool finished = false;
        MoviePcmPlayback sound = new(() => chunks.TryDequeue(out byte[]? chunk) ? chunk : null, () => finished);
        PcmMixer mixer = new();
        using PcmAudioOutput output = new(mixer);
        output.AddSource(sound, output.Movie);
        MoviePresentation movie = (MoviePresentation)RuntimeHelpers.GetUninitializedObject(typeof(MoviePresentation));
        SetField(movie, "decoder", RuntimeHelpers.GetUninitializedObject(typeof(FfmpegMovieDecoder)));
        SetField(movie, "sound", sound);
        SetField(movie, "audioOutput", output);
        SetField(movie, "soundAttached", true);
        SetField(movie, "clock", Stopwatch.StartNew());

        mixer.Render(new short[4410 * 2]);
        Assert.Equal(0.1, movie.PositionSeconds, 9);
        Assert.Equal(0.09, sound.PositionSecondsBeforeQueuedFrames(441), 9);
        // Model a host stall followed by a decoder underrun: neither wall time nor
        // mixed silence represents any additional audible source samples.
        Thread.Sleep(150);
        mixer.Render(new short[8820 * 2]);
        Assert.Equal(0.1, movie.PositionSeconds, 9);
        chunks.Enqueue(new byte[4410 * 4]);
        mixer.Render(new short[4410 * 2]);
        Assert.Equal(0.2, movie.PositionSeconds, 9);
        sound.Pause(true);
        mixer.Render(new short[4410 * 2]);
        Assert.Equal(0.2, movie.PositionSeconds, 9);
        sound.Pause(false);
        finished = true;
        mixer.Render(new short[4410 * 2]);
        Assert.Equal(0.3, movie.PositionSeconds, 9);
        Assert.False(sound.HasPendingAudio(0));
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void OutputClockRunsVideoOnlyClipsAfterConfirmedAudioEof()
    {
        MoviePcmPlayback sound = new(() => null, () => true);
        PcmMixer mixer = new();
        mixer.Add(sound, new PcmMixBus());
        mixer.Render(new short[4410 * 2]);
        Assert.Equal(0.1, sound.PositionSecondsBeforeQueuedFrames(0), 9);
        Assert.False(sound.HasPendingAudio(0));
    }

    private static void SetField(object owner, string name, object value)
    {
        owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(owner, value);
    }

    [Fact]
    public void PausePreservesTheNextFrameAndCompletionWaitsForQueuedMovieAudio()
    {
        Queue<byte[]> chunks = new([[1, 0, 2, 0, 3, 0, 4, 0]]);
        MoviePcmPlayback movie = new(() => chunks.TryDequeue(out byte[]? chunk) ? chunk : null);
        PcmMixer mixer = new();
        using PcmAudioOutput output = new(mixer);
        output.AddSource(movie, output.Movie);
        short[] frame = new short[2];

        mixer.Render(frame);
        Assert.Equal(new short[] { 1, 2 }, frame);
        movie.Pause(true);
        mixer.Render(frame);
        Assert.Equal(new short[] { 0, 0 }, frame);
        Assert.True(movie.HasPendingAudio(0));
        movie.Pause(false);
        mixer.Render(frame);
        Assert.Equal(new short[] { 3, 4 }, frame);
        Assert.True(movie.HasPendingAudio(1));
        mixer.Render(frame);
        Assert.False(movie.HasPendingAudio(1));

        output.RemoveSource(movie);
    }

    [Fact]
    public void ResumingBeforeFirstImageClearsTheAudioPause()
    {
        Queue<byte[]> chunks = new([[1, 0, 2, 0]]);
        MoviePcmPlayback sound = new(() => chunks.TryDequeue(out byte[]? chunk) ? chunk : null);
        MoviePresentation presentation = (MoviePresentation)RuntimeHelpers.GetUninitializedObject(typeof(MoviePresentation));
        Stopwatch clock = new();
        typeof(MoviePresentation).GetField("sound", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(presentation, sound);
        typeof(MoviePresentation).GetField("clock", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(presentation, clock);

        presentation.Suspend();
        sound.RenderFrame(out double left, out double right);
        Assert.Equal((0d, 0d), (left, right));
        presentation.Resume();
        Assert.False(clock.IsRunning);
        sound.RenderFrame(out left, out right);
        Assert.Equal((1d, 2d), (left, right));
    }

    [Fact]
    public void MovieBusGainLeavesOtherAudioAndPlaybackPositionsIndependent()
    {
        Queue<byte[]> chunks = new([[10, 0, 20, 0, 30, 0, 40, 0]]);
        MoviePcmPlayback movie = new(() => chunks.TryDequeue(out byte[]? chunk) ? chunk : null);
        PcmMixer mixer = new();
        using PcmAudioOutput output = new(mixer);
        using PcmAudioOutput.Buffer effect = output.Create([100, 0], 44100, 1);
        effect.Play(true);
        output.AddSource(movie, output.Movie);
        short[] frame = new short[2];

        output.Movie.Gain = 0;
        mixer.Render(frame);
        Assert.Equal(new short[] { 100, 100 }, frame);
        output.Movie.Gain = 0.5;
        mixer.Render(frame);
        Assert.Equal(new short[] { 115, 120 }, frame);
        Assert.False(movie.HasPendingAudio(0));
    }

    [Fact]
    public void MutedPlaybackDrainsAudioAgainstTheMovieClockWithoutADevice()
    {
        Queue<byte[]> chunks = new([new byte[44100 * 4]]);
        MoviePcmPlayback movie = new(() => chunks.TryDequeue(out byte[]? chunk) ? chunk : null);

        movie.AdvanceSilently(0.5);
        Assert.Empty(chunks);
        Assert.True(movie.HasPendingAudio(0));
        movie.Pause(true);
        movie.AdvanceSilently(1);
        Assert.True(movie.HasPendingAudio(0));
        movie.Pause(false);
        movie.AdvanceSilently(1);
        Assert.False(movie.HasPendingAudio(0));
    }
}
