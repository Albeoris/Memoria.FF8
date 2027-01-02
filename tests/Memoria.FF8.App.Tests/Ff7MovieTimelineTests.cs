using System.Diagnostics;
using Memoria.FF7.Resources;
using Memoria.FF8.Media;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7MovieTimelineTests
{
    [Theory]
    [InlineData(15, 12, 12)]
    [InlineData(30, 20, 10)]
    [InlineData(15, 32, 32)]
    [InlineData(30, 60, 30)]
    [InlineData(30, 21, 11)]
    public void EncodedImagesUseOneLogicalCallbackPerFifteenthOfASecond(int fps, int images, int logicalFrames)
    {
        // Container duration can be rounded or include a longer audio tail. It
        // must not invent script frames or change the encoded playback duration.
        MovieInformation information = new(320, 224, fps, images / (double)fps + 0.125, images);
        Ff7MovieSource source = new("movie.avi", information, Ff7MovieSource.ReadNativeFrameCount(information), 15);
        Assert.Equal(logicalFrames, source.NativeFrameCount);
        Assert.Same(information, source.Information);
        Assert.Equal(15, source.NativeInformation.FramesPerSecond);

        MovieFrameTimeline timeline = new(source.NativeInformation, 0);
        List<int> callbacks = [];
        for (int image = 0; image < images; image++)
        {
            callbacks.AddRange(timeline.AdvanceTo(image / (double)fps));
        }
        Assert.Equal(Enumerable.Range(0, logicalFrames), callbacks);
        Assert.Empty(timeline.AdvanceTo(information.DurationSeconds));

        int restoredFrame = logicalFrames / 2;
        double restoredSeconds = restoredFrame / source.LogicalFramesPerSecond;
        Assert.Equal(restoredFrame * (fps / 15), MovieFrameTimeline.FrameAt(restoredSeconds, information));
        MovieFrameTimeline restored = new(source.NativeInformation, restoredFrame);
        List<int> resumed = [];
        for (int image = restoredFrame * (fps / 15); image < images; image++)
        {
            resumed.AddRange(restored.AdvanceTo(image / (double)fps));
        }
        Assert.Equal(Enumerable.Range(restoredFrame, logicalFrames - restoredFrame), resumed);
    }

    [Theory]
    [InlineData(18769, 1001, 36, 36, 1)]
    [InlineData(29963, 799, 71, 36, 2)]
    [InlineData(30, 1, 127, 64, 2)]
    public void ReplacementMoviePreservesCameraIndicesAcrossSeek(int numerator, int denominator, int images, int cameras, int stride)
    {
        double fps = (double)numerator / denominator;
        MovieInformation information = new(1280, 896, fps, images / fps, images);
        (int count, double rate) = Ff7MovieSource.ReadTimeline(information, true, cameras);
        Assert.Equal(cameras, count);
        Assert.Equal(fps / stride, rate);
        Ff7MovieSource source = new("clip.avi", information, count, rate);
        int restored = cameras / 2;
        Assert.Equal(restored * stride, MovieFrameTimeline.FrameAt(restored / rate, information));
        MovieFrameTimeline timeline = new(source.NativeInformation, restored);
        Assert.Equal(Enumerable.Range(restored, cameras - restored), timeline.AdvanceTo(information.DurationSeconds));
    }

    [Theory]
    [InlineData(24, 24)]
    [InlineData(29.97, 30)]
    [InlineData(60, 60)]
    [InlineData(15, 0)]
    [InlineData(30, -1)]
    public void UnsupportedOrUncountedTimelinesFailBeforePresentation(double fps, int images)
    {
        Assert.Throws<NotSupportedException>(() => Ff7MovieSource.ReadNativeFrameCount(new(320, 224, fps, 1, images)));
    }

    [Theory]
    [InlineData("last4_2.avi", 20, 12)]
    [InlineData("last4_3.avi", 20, 12)]
    [InlineData("white2.avi", 60, 32)]
    public void InstalledShortMoviesUseExactDisplayCountsAndRetainEncodedTiming(string name, int doubledImages, int ordinaryImages)
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? tools = Environment.GetEnvironmentVariable("MEMORIA_FF8_MEDIA_TOOLS");
        Assert.SkipWhen(string.IsNullOrEmpty(root) || string.IsNullOrEmpty(tools), "Select installed FFVII resources and media tools for exact movie timeline checks.");
        Ff7Installation installation = Ff7Installation.Discover(root!);
        string path = Path.Combine(installation.GetRequired(Ff7ResourceRole.Movies).Path, name);
        MovieInformation information = FfmpegMovieDecoder.Probe(tools!, path);
        Assert.True(information.FramesPerSecond is 15 or 30);
        int expectedImages = information.FramesPerSecond == 30 ? doubledImages : ordinaryImages;
        Assert.Equal(expectedImages, information.FrameCount);
        Assert.Equal(information.FramesPerSecond == 30 ? doubledImages / 2 : ordinaryImages, Ff7MovieSource.ReadNativeFrameCount(information));
        Assert.InRange(information.DurationSeconds, expectedImages / information.FramesPerSecond, expectedImages / information.FramesPerSecond + 0.001);
        int logicalCount = Ff7MovieSource.ReadNativeFrameCount(information);
        foreach (int restoredFrame in new[] { 0, logicalCount / 2, logicalCount - 1 })
        {
            double seconds = restoredFrame / 15d;
            using FfmpegMovieDecoder decoder = new(tools!, path, seconds, information);
            MovieFrameTimeline timeline = new(new(information.Width, information.Height, 15, logicalCount / 15d, logicalCount), restoredFrame);
            List<int> callbacks = [];
            int decoded = 0;
            Stopwatch timeout = Stopwatch.StartNew();
            while (!decoder.VideoFinished && timeout.Elapsed < TimeSpan.FromSeconds(10))
            {
                while (decoder.TryGetNextFrame(double.MaxValue, out MovieFrame? frame))
                {
                    callbacks.AddRange(timeline.AdvanceTo(seconds + frame.Index / information.FramesPerSecond));
                    decoded++;
                }
                while (decoder.TryGetAudio(out _))
                {
                }
                Thread.Yield();
            }
            Assert.True(decoder.VideoFinished, "The bounded movie decode did not finish.");
            Assert.Null(decoder.Error);
            Assert.Equal(expectedImages - restoredFrame * (int)(information.FramesPerSecond / 15), decoded);
            Assert.Equal(Enumerable.Range(restoredFrame, logicalCount - restoredFrame), callbacks);
        }
    }
}
