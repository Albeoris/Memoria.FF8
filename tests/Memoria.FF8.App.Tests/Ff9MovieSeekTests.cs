using System.Diagnostics;
using Memoria.FF8.Media;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class Ff9MovieSeekTests
{
    [Fact]
    public void MovieClockWaitsForTheDecodedCameraBeforeAdvancingTheField()
    {
        MovieTiming timing = new(1200, 15, 1);
        Assert.Equal(176, Ff9Scene.MovieTicksAt(timing, 88, 176 / 30d));
        Assert.Equal(177, Ff9Scene.MovieTicksAt(timing, 88, 177 / 30d));
        Assert.Equal(177, Ff9Scene.MovieTicksAt(timing, 88, 179 / 30d));
        Assert.Equal(179, Ff9Scene.MovieTicksAt(timing, 89, 179 / 30d));
        Assert.Equal(2397, Ff9Scene.MovieTicksAt(timing, 1198, 80));
        Assert.Equal(2400, Ff9Scene.MovieTicksAt(timing, 1199, 80));
    }

    [Fact]
    public void FinalMovieFadeAdvancesOnBothHalvesOfOneDecodedImage()
    {
        MovieState movie = new() { Timing = new MovieTiming(1798, 15, 1), Ticks = 3477 };
        Assert.Equal(0, Ff9Scene.EndingFade(movie));
        movie.Ticks++;
        Assert.Equal(1 / 60f, Ff9Scene.EndingFade(movie));
        int image = movie.Frame;
        movie.Ticks++;
        Assert.Equal(image, movie.Frame);
        Assert.Equal(2 / 60f, Ff9Scene.EndingFade(movie));
        movie.Ticks = 3537;
        Assert.Equal(1, Ff9Scene.EndingFade(movie));
    }

    [Theory]
    [InlineData(0x409)]
    [InlineData(0x413)]
    public void LongMovieSeekProducesExactlyTheLastTwoImages(int id)
    {
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        string? tools = Environment.GetEnvironmentVariable("MEMORIA_FF8_MEDIA_TOOLS");
        Assert.SkipUnless(Directory.Exists(game) && Directory.Exists(tools), "Select installed FFIX movies and FFmpeg tools.");
        using Ff9Resources resources = new(game);
        string path = resources.MoviePath(id);
        using FileStream stream = File.OpenRead(path);
        MovieInformation information = Ff9Scene.ReadMovieInformation(path, MovieTiming.Read(stream));
        int first = information.FrameCount - 2;
        using FfmpegMovieDecoder decoder = new(tools, path, first / information.FramesPerSecond, information, selected: null, timelineStartFrame: first);
        int count = 0;
        Stopwatch timeout = Stopwatch.StartNew();
        while (!decoder.VideoFinished && timeout.Elapsed < TimeSpan.FromSeconds(30))
        {
            if (decoder.TryTakeNextFrame(double.MaxValue, out DecodedMovieFrame? image))
            {
                using (image)
                {
                    Assert.Equal(count++, image.Index);
                }
            }
            else
            {
                Thread.Yield();
            }
        }
        Assert.True(decoder.VideoFinished);
        Assert.Null(decoder.Error);
        Assert.Equal(2, count);
        Assert.InRange(decoder.CreatedVideoBuffers, 1, 3);
    }

    [Theory]
    [InlineData(0x105, 345)] // A late Ogg input seek restarts this movie.
    [InlineData(0x10d, 241)] // A run of held frames in the middle.
    [InlineData(0x20a, 477)] // The last decoded image spans the remaining granules.
    public void MovieRestoresTheDisplayedImageAndTheRemainingHalfFrame(int id, int ticks)
    {
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        string? tools = Environment.GetEnvironmentVariable("MEMORIA_FF8_MEDIA_TOOLS");
        Assert.SkipUnless(Directory.Exists(game) && Directory.Exists(tools), "Select installed FFIX movies and FFmpeg tools.");
        using Ff9Resources resources = new(game);
        string path = resources.MoviePath(id);
        using FileStream stream = File.OpenRead(path);
        MovieState state = new() { Id = id, Ticks = ticks, Timing = MovieTiming.Read(stream), Playing = true };
        MovieInformation information = Ff9Scene.ReadMovieInformation(path, state.Timing);
        using FfmpegMovieDecoder sequential = new(tools, path, 0, information, selected: null, timelineStartFrame: 0);
        double start = ticks / (double)Ff9Session.FieldTicksPerSecond;
        using FfmpegMovieDecoder resumed = new(tools, path, start, information, selected: null, timelineStartFrame: state.Frame);
        Stopwatch timeout = Stopwatch.StartNew();
        for (int i = 0; i < state.Frame; i++)
        {
            using DecodedMovieFrame skipped = Take(sequential, double.MaxValue);
            Assert.Equal(i, skipped.Index);
        }

        for (int i = 0; i < 2; i++)
        {
            using DecodedMovieFrame expected = Take(sequential, double.MaxValue);
            using DecodedMovieFrame actual = Take(resumed, i / (double)Ff9Session.FieldTicksPerSecond);
            Assert.Equal(state.Frame + i, expected.Index);
            Assert.Equal(i, actual.Index);
            Assert.True(actual.Pixels.AsSpan().SequenceEqual(expected.Pixels));
            Assert.False(resumed.TryTakeNextFrame(0, out _));
        }
        Assert.InRange(resumed.CreatedVideoBuffers, 1, 5);
        Assert.InRange(sequential.CreatedVideoBuffers, 1, 5);

        DecodedMovieFrame Take(FfmpegMovieDecoder decoder, double elapsed)
        {
            while (timeout.Elapsed < TimeSpan.FromSeconds(30))
            {
                if (decoder.TryTakeNextFrame(elapsed, out DecodedMovieFrame? frame))
                {
                    return frame;
                }
                Assert.Null(decoder.Error);
                Assert.False(decoder.VideoFinished);
                Thread.Yield();
            }
            throw new TimeoutException("Timed out waiting for a movie image.");
        }
    }
}
