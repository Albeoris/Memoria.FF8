using System.Diagnostics;
using System.Runtime.InteropServices;
using Memoria.FF8.Media;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class Ff9MovieSeekTests
{
    [Fact]
    public void SkeletonBeforeVideoUsesTheSameTrackForTimingAndPresentation()
    {
        using MemoryStream data = new();
        void Page(byte flags, byte serial, byte[] packet, byte granule = 0)
        {
            byte[] page = new byte[28];
            "OggS"u8.CopyTo(page);
            page[5] = flags;
            page[6] = granule;
            page[14] = serial;
            page[26] = 1;
            page[27] = checked((byte)packet.Length);
            data.Write(page);
            data.Write(packet);
        }
        Page(2, 1, "fishead\0"u8.ToArray());
        byte[] video = new byte[42];
        video[0] = 0x80;
        "theora"u8.CopyTo(video.AsSpan(1));
        video[15] = 3;
        video[18] = 2;
        video[25] = 30;
        video[29] = 1;
        Page(2, 2, video);
        Page(4, 2, [0], 24);
        data.Position = 0;
        MovieTiming timing = MovieTiming.Read(data);
        Assert.Equal(new MovieTiming(24, 30, 1), timing);
        string file = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(file, data.ToArray());
            MovieInformation info = Ff9Scene.ReadMovieInformation(file, timing);
            Assert.Equal(768, info.Width);
            Assert.Equal(512, info.Height);
            Assert.Equal(["-threads:v", "1", "-i", file], FfmpegMovieDecoder.InputArguments(file, info.VideoCodec));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task SecondMovieFadeContainsNoGreenBandsInPlaybackOrPreview()
    {
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        string? tools = Environment.GetEnvironmentVariable("MEMORIA_FF8_MEDIA_TOOLS");
        Assert.SkipUnless(Directory.Exists(game) && Directory.Exists(tools), "Select installed FFIX movies and FFmpeg tools.");
        string path = Path.Combine(game, "StreamingAssets", "ma", "FMV002.bytes");
        using FileStream stream = File.OpenRead(path);
        MovieInformation information = Ff9Scene.ReadMovieInformation(path, MovieTiming.Read(stream));
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        using FfmpegMovieDecoder decoder = new(tools, path, 0, information, selected: null, timelineStartFrame: 0);
        await using CatalogMediaPlayback playback = await CatalogMediaPlayback.OpenAsync(tools, new("FMV002", path), null, true, timeout.Token, audioEnabled: false);
        CatalogMediaSide preview = playback.Before;
        Assert.Null(preview.Error);
        for (int i = 0; i < information.FramesPerSecond * 1.5; i++)
        {
            double seconds = (i + 0.5) / information.FramesPerSecond;
            while (preview.VideoAvailableThrough <= seconds * CatalogMediaPlayback.SampleRate)
            {
                await Task.Delay(1, timeout.Token);
            }
            preview.UpdateImage(seconds);
            Assert.NotNull(preview.Image);
            CheckFade(MemoryMarshal.AsBytes(preview.Image.Pixels.AsSpan()), preview.Image.Width, i);
            DecodedMovieFrame? image;
            while (!decoder.TryTakeNextFrame(double.MaxValue, out image))
            {
                Assert.Null(decoder.Error);
                Assert.False(decoder.VideoFinished);
                await Task.Delay(1, timeout.Token);
            }
            using (image)
            {
                Assert.Equal(i, image.Index);
                CheckFade(image.Pixels, information.Width, i);
            }
        }
        Assert.True(preview.ImageTime > 1);

        static void CheckFade(ReadOnlySpan<byte> pixels, int width, int frame)
        {
            // The opening fades into warm light. Sample each row across the center of the image.
            for (int offset = width / 2 * 4; offset < pixels.Length; offset += width * 4)
            {
                if (pixels[offset + 1] > Math.Max(pixels[offset], pixels[offset + 2]) + 64)
                {
                    Assert.Fail($"Unexpected green band in frame {frame}, row {offset / (width * 4)}.");
                }
            }
        }
    }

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
