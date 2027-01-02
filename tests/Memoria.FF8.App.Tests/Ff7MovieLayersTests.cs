using System.Buffers.Binary;
using System.Diagnostics;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Media;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7MovieLayersTests
{
    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void MovieLayersFollowTheSelectedResourceContextIndependently()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory();
        try
        {
            string field = temp.CreateSubdirectory("data/field").FullName;
            File.WriteAllBytes(Path.Combine(field, "flevel.lgp"), []);
            File.WriteAllBytes(Path.Combine(field, "char.lgp"), []);
            string video = Path.Combine(temp.CreateSubdirectory("data/movies").FullName, "sqlogo.avi");
            string music = Path.Combine(temp.FullName, "music.ogg");
            string voice = Path.Combine(temp.FullName, "voice.ogg");
            File.WriteAllBytes(video, [1]);
            File.WriteAllBytes(music, [2]);
            File.WriteAllBytes(voice, [3]);
            Ff7Installation installed = Ff7Installation.Discover(temp.FullName, "en").WithConditionalReplacements([
                new("movies/sqlogo.ogg", () => music, context => context.FieldId == 1),
                new("movies/SQLOGO_VA.ogg", () => voice, context => context.PPV > 0)
            ]);
            for (int bits = 0; bits < 4; bits++)
            {
                Ff7Installation selected = installed.ForContext(new(bits & 1, bits >> 1, 0, 0, 0, 0));
                Ff7MovieResources movie = Assert.IsType<Ff7MovieResources>(Ff7MovieResources.FindOpeningMovie(selected, "sqlogo"));
                Assert.Equal(video, movie.Path);
                Assert.Equal((bits & 1) != 0 ? music : null, movie.ExternalAudioPath);
                Assert.Equal((bits & 2) != 0 ? voice : null, movie.ExternalVoicePath);
                Assert.Equal((bits & 2) != 0 ? new MovieAudioOverlay(voice, 3) : null, Ff7MovieSource.VoiceLayer(movie));
            }
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task VoiceMixSeeksAndPausesWithExternalOrEmbeddedAudioAndAlsoWorksOnSilentVideo()
    {
        string? tools = Environment.GetEnvironmentVariable("MEMORIA_FF8_MEDIA_TOOLS");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(tools), "Select FFmpeg and FFprobe for the movie mix check.");
        DirectoryInfo temp = Directory.CreateTempSubdirectory();
        try
        {
            string movie = Path.Combine(temp.FullName, "movie.avi");
            string silent = Path.Combine(temp.FullName, "silent.avi");
            string audio = Path.Combine(temp.FullName, "music.wav");
            string voice = Path.Combine(temp.FullName, "voice.wav");
            ProcessStartInfo start = new(MediaToolPaths.ResolveExecutable(tools, "ffmpeg"))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                ArgumentList =
                {
                    "-v", "error", "-f", "lavfi", "-i", "color=black:s=16x16:r=10:d=0.4",
                    "-f", "lavfi", "-i", "aevalsrc=0.25|0:s=44100:d=0.4",
                    "-f", "lavfi", "-i", "aevalsrc='if(lt(t,0.2),-0.125,0.125)|0':s=44100:d=0.3",
                    "-f", "lavfi", "-i", "aevalsrc='0.0625|if(lt(t,0.2),-0.125,0.125)':s=44100:d=1",
                    "-map", "0:v", "-map", "1:a", "-c:v", "ffv1", "-c:a", "pcm_s16le", movie,
                    "-map", "0:v", "-c:v", "ffv1", silent,
                    "-map", "2:a", "-c:a", "pcm_s16le", audio,
                    "-map", "3:a", "-c:a", "pcm_s16le", voice
                }
            };
            using Process process = Process.Start(start)!;
            string diagnostic = await process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
            await process.WaitForExitAsync(TestContext.Current.CancellationToken);
            Assert.True(process.ExitCode == 0, diagnostic);

            await Check(movie, audio, 0, 2048, -12288, 6144);
            await Check(movie, audio, 0.2, 10240, 12288, 6144);
            await Check(movie, null, 0.2, 14336, 12288, 14336);
            await Check(silent, null, 0.2, 6144, 12288, 6144);

            async Task Check(string clip, string? external, double offset, double firstLeft, double firstRight, double lastLeft)
            {
                Ff7MovieResources source = new(clip, null) { ExternalAudioPath = external, ExternalVoicePath = voice };
                using FfmpegMovieDecoder decoder = new(tools, clip, offset, null, selected: null, externalAudioPath: source.ExternalAudioPath, audioOverlay: Ff7MovieSource.VoiceLayer(source));
                Queue<byte[]> pcm = new();
                Stopwatch timer = Stopwatch.StartNew();
                while (!decoder.VideoFinished || !decoder.AudioFinished)
                {
                    Assert.True(timer.Elapsed < TimeSpan.FromSeconds(15), "Movie decoder timed out.");
                    decoder.TryGetFrame(double.MaxValue, out _);
                    while (decoder.TryGetAudio(out byte[]? buffer))
                    {
                        pcm.Enqueue(buffer!);
                    }
                    await Task.Delay(1, TestContext.Current.CancellationToken);
                }
                Assert.Null(decoder.Error);
                int frames = (int)Math.Round((0.4 - offset) * 44100);
                Assert.Equal(frames * 4, pcm.Sum(buffer => buffer.Length));
                MoviePcmPlayback sound = new(() => pcm.TryDequeue(out byte[]? buffer) ? buffer : null);
                sound.Pause(true);
                sound.RenderFrame(out double left, out double right);
                Assert.Equal((0d, 0d), (left, right));
                Assert.Equal(0, sound.PositionSecondsBeforeQueuedFrames(0));
                sound.Pause(false);
                sound.RenderFrame(out left, out right);
                Assert.Equal((firstLeft, firstRight), (left, right));
                for (int i = 1; i < frames; i++)
                {
                    sound.RenderFrame(out left, out right);
                }
                Assert.Equal((lastLeft, 12288d), (left, right));
            }
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task InstalledSoundtrackProvidesBothMovieLayersWithoutSwitchingTheOpeningMusicCue()
    {
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? archive = Environment.GetEnvironmentVariable("MEMORIA_FF7_MOVIE_MUSIC_MOD");
        string? tools = Environment.GetEnvironmentVariable("MEMORIA_FF8_MEDIA_TOOLS");
        Assert.SkipUnless(Directory.Exists(game) && File.Exists(archive) && Directory.Exists(tools), "Select FFVII, a soundtrack with two opening layers and FFmpeg.");
        JunctionModPackage package = SeventhHeavenModImporter.Open(archive!);
        ModPackage mod = new("soundtrack", package.Name, ModFormat.SeventhHeaven, true, true, ModEffectiveStatus.Active, archive!) { JunctionMetadata = package.Manifest };
        var files = package.Files.Select(file => new ModFile(mod.Id, mod.Format, file.RelativePath, 1, () =>
        {
            using MemoryStream data = new();
            file.CopyTo(data);
            return data.ToArray();
        }, file.CopyTo));
        using SeventhHeavenMount mount = new();
        Ff7Installation original = Ff7Installation.Discover(game!, "en");
        Ff7Installation installed = mount.Apply(original, new ModCatalogSnapshot(1, [mod], files));
        Assert.False(installed.ExternalOpeningMusic);
        Assert.NotEqual(Ff7MusicResources.ResolvePath(original, "ob"), Ff7MusicResources.ResolvePath(installed, "ob"));
        Assert.True(File.Exists(Ff7MusicResources.ResolvePath(installed, "ob")));
        using Ff7Session session = Ff7Session.NewGame(installed);
        for (int tick = 0; tick < 12 && session.Host.Process.Movie is not { Playing: true }; tick++)
        {
            session.AdvanceTick();
        }
        Ff7Movie movie = Assert.IsType<Ff7Movie>(session.Host.Process.Movie);
        Assert.True(movie.Playing);
        Ff7MovieResources resource = session.ReadMovieResources(movie.PreparedId);
        Assert.True(File.Exists(resource.ExternalAudioPath));
        Assert.True(File.Exists(resource.ExternalVoicePath));
        MovieInformation information = FfmpegMovieDecoder.ProbePresentation(tools!, resource.Path);
        MovieAudioOverlay overlay = Assert.IsType<MovieAudioOverlay>(Ff7MovieSource.VoiceLayer(resource));
        const double offset = 75.25;
        byte[] main = await ReadBlock(offset, resource.ExternalAudioPath, null);
        byte[] voice = await ReadBlock(offset, resource.ExternalVoicePath, null);
        byte[] mix = await ReadBlock(offset, resource.ExternalAudioPath, overlay);
        Assert.Equal(main.Length, mix.Length);
        Assert.Equal(voice.Length, mix.Length);
        Assert.NotEqual(main, mix);
        for (int i = 0; i < mix.Length; i += 2)
        {
            int expected = Math.Clamp(Sample(main, i) + 3 * Sample(voice, i), short.MinValue, short.MaxValue);
            // Independent decoders round to PCM16 before the reference sum.
            Assert.InRange(Sample(mix, i), expected - 3, expected + 3);
        }
        double tail = information.DurationSeconds - 0.25;
        Assert.Equal(await ReadBlock(tail, resource.ExternalAudioPath, null), await ReadBlock(tail, resource.ExternalAudioPath, overlay));

        static int Sample(byte[] pcm, int index) => BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(index));

        async Task<byte[]> ReadBlock(double start, string? audio, MovieAudioOverlay? layer)
        {
            using FfmpegMovieDecoder decoder = new(tools!, resource.Path, start, information, selected: null, externalAudioPath: audio, audioOverlay: layer);
            Stopwatch timer = Stopwatch.StartNew();
            byte[]? block;
            while (!decoder.TryGetAudio(out block))
            {
                Assert.Null(decoder.Error);
                Assert.True(!decoder.AudioFinished && timer.Elapsed < TimeSpan.FromSeconds(15), "Expected decoded movie audio after seeking.");
                await Task.Delay(1, TestContext.Current.CancellationToken);
            }
            return block!;
        }
    }
}
