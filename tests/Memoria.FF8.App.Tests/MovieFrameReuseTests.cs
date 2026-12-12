using System.Diagnostics;
using System.Numerics;
using System.Security.Cryptography;
using Memoria.FF8.Assets;
using Memoria.FF8.Audio;
using Memoria.FF8.Media;
using Memoria.FF8.Platform;
using Memoria.FF8.Rendering;
using Memoria.FF8.Resources;
using Microsoft.Xna.Framework.Graphics;
using Rectangle = Microsoft.Xna.Framework.Rectangle;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class MovieFrameReuseTests
{
    [Fact]
    public void MountedMovieKeepsItsAudibleClockAndDrawsAfterAHostStall()
    {
        string tools = MediaToolsInstallation.ResolveDirectory(Environment.GetEnvironmentVariable("MEMORIA_FF8_MEDIA_TOOLS"));
        using InstalledBattleResourceFixture resources = new(TestResources.GameDirectory);
        Assert.SkipUnless(resources.HasInstalledDemaster, "Select installed Demaster resources.");
        string path = resources.Host.ResolveGameFile(MovieClock.GetMovieRelativePath(0, 30));
        MovieInformation information = FfmpegMovieDecoder.ProbePresentation(tools, path);
        double start = Math.Min(15, information.DurationSeconds / 4);
        using GpuTestDevice device = new();
        PcmMixer mixer = new();
        using PcmAudioOutput audio = new(mixer);
        using MoviePresentation movie = new(device.Device, audio, tools, path, start, information);
        Stopwatch timeout = Stopwatch.StartNew();
        while (!movie.HasFrame && timeout.Elapsed < TimeSpan.FromSeconds(15))
        {
            movie.Update();
            Thread.Sleep(1);
        }
        Assert.True(movie.HasFrame);
        MovieFrameRevision first = movie.FrameRevision;
        Thread.Sleep(200);
        movie.Update();
        Assert.Equal(start, movie.PositionSeconds, 9);
        Assert.Equal(first, movie.FrameRevision);
        for (int block = 0; block < 20; block++)
        {
            mixer.Render(new short[441 * 2]);
            Thread.Sleep(1);
        }
        Assert.InRange(movie.PositionSeconds - start, .1, .2 + 1e-9);
        timeout.Restart();
        while (movie.FrameRevision == first && timeout.Elapsed < TimeSpan.FromSeconds(15))
        {
            movie.Update();
            Thread.Sleep(1);
        }
        Assert.NotEqual(first, movie.FrameRevision);
        using SpriteBatch batch = new(device.Device);
        using RenderTarget2D target = device.CreateTarget(320, 224);
        device.Device.SetRenderTarget(target);
        batch.Begin();
        movie.Draw(batch, new Rectangle(0, 0, 320, 224));
        batch.End();
        Assert.Contains(GpuTestDevice.Read(target), pixel => pixel.A == 255);
    }

    [Fact]
    public void AudiblePlaybackCatchesUpCallbacksAndDrawsAfterAHostStallWithoutClockDrift()
    {
        (string tools, string path) = OriginalOpening();
        MovieInformation information = FfmpegMovieDecoder.Probe(tools, path);
        using GpuTestDevice device = new();
        PcmMixer mixer = new();
        using PcmAudioOutput audio = new(mixer);
        double start = 215 / information.FramesPerSecond;
        using MoviePresentation movie = new(device.Device, audio, tools, path, start, information);
        List<int> native = [];
        List<int> media = [];
        Stopwatch timeout = Stopwatch.StartNew();
        while (!movie.HasFrame && timeout.Elapsed < TimeSpan.FromSeconds(10))
        {
            movie.Update((playback, _) =>
            {
                native.Add(playback.FrameIndex);
                return true;
            }, media.Add);
            Thread.Sleep(1);
        }
        Assert.True(movie.HasFrame);
        MovieFrameRevision first = movie.FrameRevision;
        Thread.Sleep(200);
        movie.Update((_, _) => throw new InvalidOperationException("Wall time advanced a movie without any audible samples."));
        Assert.Equal(start, movie.PositionSeconds, 9);
        Assert.Equal(first, movie.FrameRevision);

        // Audio continues while the host cannot update or draw. The next update
        // must publish every native callback up to the audible output position.
        for (int block = 0; block < 20; block++)
        {
            mixer.Render(new short[441 * 2]);
            Thread.Sleep(1);
        }
        Assert.InRange(movie.PositionSeconds - start, 0.1, 0.2 + 1e-9);
        timeout.Restart();
        int target = MovieFrameTimeline.FrameAt(movie.PositionSeconds, information);
        while (media[^1] < target && timeout.Elapsed < TimeSpan.FromSeconds(10))
        {
            movie.Update((playback, _) =>
            {
                native.Add(playback.FrameIndex);
                return true;
            }, media.Add);
            Thread.Sleep(1);
        }
        Assert.Equal(target, media[^1]);
        Assert.Equal(Enumerable.Range(215, target - 215 + 1), native);
        Assert.Equal(native, media);
        using SpriteBatch batch = new(device.Device);
        using RenderTarget2D targetSurface = device.CreateTarget(320, 224);
        device.Device.SetRenderTarget(targetSurface);
        batch.Begin();
        movie.Draw(batch, new Rectangle(0, 0, 320, 224));
        batch.End();
        Assert.Contains(GpuTestDevice.Read(targetSurface), pixel => pixel.R != 0 || pixel.G != 0 || pixel.B != 0);
    }

    [Fact]
    public void CompositorReusesVideoPixelsWhileActorsChangeAndRedrawsForNewFramesAndSources()
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        FieldAssets original = assets.LoadField(229);
        FieldModel model = original.Models.First(candidate => candidate.Faces.Count > 0);
        FieldCamera camera = new(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, new Vector3(0, 0, 2048), Vector2.Zero, 1024);
        FieldAssets field = new(229, "movie", [], [], [], camera, new FieldWalkmesh([]), [model]);
        ActorVisual actor = new(0, 0, 0, 0, 0, 192, 0, 0, true, PolygonColor: new Vector3(128));
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        FieldRenderer renderer = new(field, 320, 224, nativeMovieViewport: true, allocateSoftwareFramebuffer: false) { TriangleRenderer = gpu };
        byte[] blue = [0, 0, 200, 255, 0, 0, 200, 255, 0, 0, 200, 255, 0, 0, 200, 255];
        byte[] red = [200, 0, 0, 255, 200, 0, 0, 255, 200, 0, 0, 255, 200, 0, 0, 255];
        object source = new();
        MovieFrameRevision first = new(source, 1);
        renderer.RenderMovieFrame(blue, 2, 2, camera, [actor], null, first);
        var firstPixels = GpuTestDevice.Read(gpu.Target);
        renderer.RenderMovieFrame(blue, 2, 2, camera, [], null, first);
        Assert.Equal(0, gpu.FrameTextureUploadBytes);
        var withoutActor = GpuTestDevice.Read(gpu.Target);
        Assert.False(firstPixels.AsSpan().SequenceEqual(withoutActor));

        renderer.RenderMovieFrame(red, 2, 2, camera, [], null, new(source, 2));
        Assert.Equal(red.Length, gpu.FrameTextureUploadBytes);
        var changed = GpuTestDevice.Read(gpu.Target);
        Assert.False(changed.AsSpan().SequenceEqual(withoutActor));
        renderer.RenderMovieFrame(blue, 2, 2, camera, [], null, new(new object(), 2));
        Assert.Equal(blue.Length, gpu.FrameTextureUploadBytes);
        Assert.True(withoutActor.AsSpan().SequenceEqual(GpuTestDevice.Read(gpu.Target)));
        renderer.RenderMovieFrame(blue, 2, 2, camera, [], null);
        Assert.Equal(blue.Length, gpu.FrameTextureUploadBytes);
    }

    [Fact]
    public void BorrowedVideoBuffersStayBoundedAndPublicFramesSurviveReuseAndDecoderDisposal()
    {
        (string tools, string path) = OriginalOpening();
        MovieInformation information = FfmpegMovieDecoder.Probe(tools, path);
        using FfmpegMovieDecoder decoder = new(tools, path, 215 / information.FramesPerSecond, information);
        using DecodedMovieFrame borrowed = WaitForFrame(decoder);
        byte[] borrowedHash = SHA256.HashData(borrowed.Pixels);
        MovieFrame? detached = null;
        Stopwatch timeout = Stopwatch.StartNew();
        while (detached is null && timeout.Elapsed < TimeSpan.FromSeconds(10))
        {
            decoder.TryGetNextFrame(double.MaxValue, out detached);
            while (decoder.TryGetAudio(out _))
            {
            }
            Thread.Sleep(1);
        }
        MovieFrame publicFrame = Assert.IsType<MovieFrame>(detached);
        byte[] publicHash = SHA256.HashData(publicFrame.Rgba);
        Assert.Equal(0, borrowed.Index);
        Assert.Equal(1, publicFrame.Index);
        for (int index = 2; index < 18; index++)
        {
            using DecodedMovieFrame next = WaitForFrame(decoder);
            Assert.Equal(index, next.Index);
            Assert.NotSame(borrowed.Pixels, next.Pixels);
            Assert.NotSame(publicFrame.Rgba, next.Pixels);
        }
        Assert.InRange(decoder.CreatedVideoBuffers, 2, 5);
        decoder.Dispose();
        Assert.Equal(borrowedHash, SHA256.HashData(borrowed.Pixels));
        Assert.Equal(publicHash, SHA256.HashData(publicFrame.Rgba));
        Assert.False(decoder.TryGetNextFrame(double.MaxValue, out _));
        using FfmpegMovieDecoder seek = new(tools, path, 280 / information.FramesPerSecond, information);
        using DecodedMovieFrame sought = WaitForFrame(seek);
        Assert.Equal(0, sought.Index);
        Assert.False(borrowedHash.AsSpan().SequenceEqual(SHA256.HashData(sought.Pixels)));
    }

    [Fact]
    public void CatchupStopsAtTheRequestedNativeCallbackAndOnlyDrawsTheLastAcceptedVideoFrame()
    {
        (string tools, string path) = OriginalOpening();
        MovieInformation information = FfmpegMovieDecoder.Probe(tools, path);
        using GpuTestDevice device = new();
        using PcmAudioOutput audio = new();
        using MoviePresentation movie = new(device.Device, audio, tools, path, 215 / information.FramesPerSecond, information, audioEnabled: false);
        List<int> media = [];
        List<int> native = [];
        Stopwatch timeout = Stopwatch.StartNew();
        while (!movie.HasFrame && timeout.Elapsed < TimeSpan.FromSeconds(10))
        {
            movie.Update((playback, _) =>
            {
                native.Add(playback.FrameIndex);
                return true;
            }, media.Add);
            Thread.Sleep(1);
        }
        Assert.Equal(215, Assert.Single(native));
        MovieFrameRevision before = movie.FrameRevision;
        movie.Suspend();
        Thread.Sleep(100);
        movie.Update((_, _) => throw new InvalidOperationException("Paused movie advanced."), media.Add);
        Assert.Equal(before, movie.FrameRevision);
        movie.Resume();
        Thread.Sleep(300);
        movie.Update((playback, _) =>
        {
            native.Add(playback.FrameIndex);
            return playback.FrameIndex < 217;
        }, media.Add);
        Assert.Equal([215, 216, 217], native);
        Assert.Equal(native, media);
        MovieFrameRevision terminal = movie.FrameRevision;
        Assert.Same(before.Owner, terminal.Owner);
        Assert.Equal(before.Revision + 2, terminal.Revision);
        movie.Update((_, _) => throw new InvalidOperationException("Stopped movie advanced."), _ => throw new InvalidOperationException("Stopped decoder published more media."));
        Assert.Equal(terminal, movie.FrameRevision);
        using SpriteBatch batch = new(device.Device);
        using RenderTarget2D target = device.CreateTarget(320, 224);
        device.Device.SetRenderTarget(target);
        batch.Begin();
        movie.Draw(batch, new Rectangle(0, 0, 320, 224));
        batch.End();
        Assert.Contains(GpuTestDevice.Read(target), pixel => pixel.R != 0 || pixel.G != 0 || pixel.B != 0);
    }

    private static (string Tools, string Path) OriginalOpening()
    {
        string tools = MediaToolsInstallation.ResolveDirectory(Environment.GetEnvironmentVariable("MEMORIA_FF8_MEDIA_TOOLS"));
        string path = Path.Combine(TestResources.GameDirectory, "Data", "movies", "disc00_30h.avi");
        Assert.SkipUnless(File.Exists(path) && File.Exists(Path.Combine(tools, "ffmpeg.exe")) && File.Exists(Path.Combine(tools, "ffprobe.exe")), "Select the original Classic opening movie and media tools.");
        return (tools, path);
    }

    private static DecodedMovieFrame WaitForFrame(FfmpegMovieDecoder decoder)
    {
        Stopwatch timeout = Stopwatch.StartNew();
        while (timeout.Elapsed < TimeSpan.FromSeconds(10))
        {
            while (decoder.TryGetAudio(out _))
            {
            }
            if (decoder.TryTakeNextFrame(double.MaxValue, out DecodedMovieFrame? frame))
            {
                return frame;
            }
            Assert.Null(decoder.Error);
            Assert.False(decoder.VideoFinished);
            Thread.Sleep(1);
        }
        throw new TimeoutException("The selected original video frame was not decoded in time.");
    }
}

public sealed class Ff7MovieMetadataCacheTests
{
    [Fact]
    public void ExactMetadataReusesRequestsAndDetectsRestampedEditsAndReplacementFiles()
    {
        string dir = TestResources.ArtifactFile("ff7-movie-revision");
        Directory.CreateDirectory(dir);
        string first = Path.Combine(dir, "first.avi");
        string second = Path.Combine(dir, "second.avi");
        string replacement = Path.Combine(dir, "replaced.avi");
        File.WriteAllBytes(first, [120, 0]);
        File.WriteAllBytes(second, [20, 0]);
        DateTime writeTime = File.GetLastWriteTimeUtc(first);
        int probes = 0;
        Ff7MovieMetadataCache cache = new("", (_, path) =>
        {
            probes++;
            return new(320, 224, 15, 8, File.ReadAllBytes(path)[0]);
        });
        MovieInformation original = cache.Read(1, 0, first);
        Assert.Equal(120, original.FrameCount);
        Assert.Equal(20, cache.Read(1, 5, second).FrameCount);
        Assert.Same(original, cache.Read(1, 0, first));
        Assert.Equal(2, probes);
        Assert.NotSame(original, cache.Read(2, 0, first));
        Assert.Equal(3, probes);

        File.WriteAllBytes(first, [121, 0]);
        File.SetLastWriteTimeUtc(first, writeTime);
        Assert.Throws<IOException>(() => original.SourceVersion!.Validate());
        Assert.Equal(121, cache.Read(1, 0, first).FrameCount);
        File.WriteAllBytes(replacement, [122, 0]);
        File.SetLastWriteTimeUtc(replacement, writeTime);
        File.Move(replacement, first, overwrite: true);
        Assert.Equal(122, cache.Read(1, 0, first).FrameCount);
        Assert.Equal(5, probes);
        using FileStream stream = File.OpenRead(first);
        stream.Position = 1;
        Assert.Equal(VerifiedFileRevision.Capture(stream), VerifiedFileRevision.Capture(stream));
        Assert.Equal(1, stream.Position);
    }

    [Fact]
    public void MovieHandoffProtectsOneSelectedFileAndReleasesItAfterUse()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "This check exercises Windows sharing during a movie handoff.");
        DirectoryInfo temp = Directory.CreateTempSubdirectory();
        try
        {
            string movie = Path.Combine(temp.FullName, "test.avi");
            string other = Path.Combine(temp.FullName, "other.avi");
            File.WriteAllBytes(movie, [120, 0]);
            File.WriteAllBytes(other, [120, 0]);
            Ff7MovieMetadataCache cache = new("", (_, path) => new(320, 224, 15, 8, File.ReadAllBytes(path)[0]));
            MovieInformation information;
            using (MovieFileRead selected = new(movie))
            {
                information = cache.Read(1, 0, selected);
                selected.Validate(movie, information.SourceVersion!);
                Assert.Throws<IOException>(() => selected.Validate(other, information.SourceVersion!));
                Assert.Throws<IOException>(() => File.WriteAllBytes(movie, [121, 0]));
                Assert.Equal(120, information.FrameCount);
            }
            DateTime stamp = File.GetLastWriteTimeUtc(movie);
            File.WriteAllBytes(movie, [121, 0]);
            File.SetLastWriteTimeUtc(movie, stamp);
            Assert.Throws<IOException>(() => information.SourceVersion!.Validate());
            Assert.Equal(121, cache.Read(1, 0, movie).FrameCount);
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }
}
