using System.Text;
using System.Text.Json;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Audio;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7PsfMusicTests
{
    [Fact]
    public void MusicResourcesKeepLibrariesWithinTheMountedDirectoryAndLimitSettings()
    {
        Assert.Equal("music/psf/test library.psflib", Ff7MusicResources.LibraryPath("Test Library.psflib"));
        Assert.Throws<InvalidDataException>(() => Ff7MusicResources.LibraryPath("../other.psflib"));
        Assert.Throws<InvalidDataException>(() => Ff7MusicResources.LibraryPath("other\\track.psflib"));
        Assert.Throws<InvalidDataException>(() => Ff7MusicResources.LibraryPath("track.psf"));
        Assert.Equal(1.11, Read("[track]\nrelative_speed = 1.11 # synchronization")["TRACK"]);
        Assert.Throws<NotSupportedException>(() => Read("[track]\nrelative_speed = 0"));
        Assert.Throws<NotSupportedException>(() => Read("[track]\nrelative_speed = NaN"));
        Assert.Throws<NotSupportedException>(() => Read("[track]\nrelative_speed = 2\nrelative_speed = 3"));
        Assert.Throws<NotSupportedException>(() => Read("[track]\nunknown = 1"));

        static IReadOnlyDictionary<string, double> Read(string config)
        {
            using MemoryStream stream = new(Encoding.UTF8.GetBytes(config));
            return Ff7MusicResources.ReadRelativeSpeeds(stream);
        }
    }

    [Fact]
    public void StreamingPositionIsIndependentOfPcmLoopBoundsAndValidatesSeparately()
    {
        Ff7MusicVoicePosition music = new(1, new string('1', 64), 44100, 2, 96000, 0, 0, false) { IsStreaming = true };
        Ff7AudioPresentationState state = new() { Music = music };
        JsonSerializer.Deserialize<Ff7AudioPresentationState>(JsonSerializer.Serialize(state))!.Validate();
        foreach (var invalid in new[] { music with { PositionFrames = -1 }, music with { LoopStarted = true }, music with { LoopEndFrames = 1 }, music with { IsStreaming = false } })
        {
            Assert.Throws<InvalidDataException>(() => (state with { Music = invalid }).Validate());
        }
        Assert.Equal(2, Ff7FieldHost.NormalizeNativeMusicTrack(1));
        Assert.Equal(1, Ff7FieldHost.NormalizeNativeMusicTrack(1, externalOpeningMusic: true));
    }

    [Fact]
    public void InstalledArchiveOptionsSelectTheMatchingMovieSoundtrackAndOneFormatPerTrack()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF7_PSF_MOD");
        Assert.SkipUnless(File.Exists(path), "Select a FFVII PSF archive with opening, demo and sync options.");
        for (int bits = 0; bits < 8; bits++)
        {
            int demo = bits & 1;
            int sync = (bits >> 1) & 1;
            int opening = (bits >> 2) & 1;
            var package = SeventhHeavenModImporter.Open(path!, new Dictionary<string, int> { ["demo_music"] = demo, ["psf_sync"] = sync, ["override_opening_audio"] = opening });
            var files = package.Files.Select(file => file.RelativePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Assert.Equal(opening + demo > 0, package.Manifest.ExternalOpeningMusic);
            Assert.Equal(opening + demo > 0, files.Contains("movies/opening.ogg"));
            Assert.Equal(sync == 1, files.Contains("music/psf/config.toml"));
            Assert.Equal(demo == 1, files.Contains("music/psf/main_menu.psf"));
            Assert.Equal(demo == 1, files.Contains("music/psf/oa.psf"));
            Assert.Equal(demo == 0, files.Contains("music/psf/oa.minipsf"));
        }
    }

    [Fact]
    public async Task InstalledDemoAndSyncOptionsPrefetchTheMenuStreamAndRespectAnExplicitTitleChoice()
    {
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF7_PSF_MOD");
        Assert.SkipUnless(Directory.Exists(game) && File.Exists(path), "Select an installed FFVII game and PSF music archive.");
        DirectoryInfo work = Directory.CreateTempSubdirectory();
        try
        {
            string mods = Path.Combine(work.FullName, "Mods");
            string folder = Directory.CreateDirectory(Path.Combine(mods, "SeventhHeaven")).FullName;
            File.Copy(path!, Path.Combine(folder, "Music.iro"));
            File.WriteAllText(Path.Combine(folder, "Music.iro.ini"), "option.demo_music=1\noption.psf_sync=1\noption.override_opening_audio=0");
            using SeventhHeavenMount mount = new();
            Ff7Installation installation = mount.Open(new LaunchOptions { GameDirectory = work.FullName, Ff7GameDirectory = game!, ModsDirectory = mods });
            Assert.True(installation.ExternalOpeningMusic);
            Assert.True(Ff7MusicResources.HasMainMenuTrack(installation));
            Assert.Equal(1.11, Ff7MusicResources.ReadRelativeSpeed(installation, "tb"));
            Assert.Equal(1, Ff7MusicResources.ReadRelativeSpeed(installation, "oa"));
            foreach ((string selection, string expected) in new[] { (TitleMusicTrack.Default, "main_menu"), ("track:oa", "oa") })
            {
                using Ff7PreludeMusicTests.AudioScene scene = new(selection);
                scene.Set("installation", installation);
                scene.Invoke("UpdatePreludeAudio", false, 127);
                scene.WaitForDecode();
                scene.Invoke("UpdatePreludeAudio", true, 127);
                Ff7PsfMusic prelude = Assert.IsType<Ff7PsfMusic>(scene.Get("musicPlayback"));
                scene.Render(256);
                Assert.Equal(256, prelude.CaptureFramePosition(0).PositionFrames);
                scene.WaitForDecode();
                scene.Invoke("FinishPreludeAudio");
                Ff7PsfMusic title = Assert.IsType<Ff7PsfMusic>(scene.Get("musicPlayback"));
                Assert.NotSame(prelude, title);
                string track = Ff7MusicResources.ResolvePath(installation, expected);
                Assert.EndsWith(".psf", track, StringComparison.OrdinalIgnoreCase);
                using Ff7PsfMusic reference = await Ff7PsfMusic.PrepareAsync(installation, expected, track, true, null, TestContext.Current.CancellationToken);
                Assert.Equal(reference.Fingerprint, title.Fingerprint);
                scene.Render(256);
                Assert.Equal(256, title.CaptureFramePosition(0).PositionFrames);
                Assert.Equal(256, prelude.CaptureFramePosition(0).PositionFrames);
            }
        }
        finally
        {
            work.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task InstalledOpeningUsesTheScriptCueAndResumesTheSameStreamAcrossTheOriginalHandover()
    {
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF7_PSF_MOD");
        Assert.SkipUnless(Directory.Exists(game) && File.Exists(path), "Select an installed FFVII game and PSF music archive.");
        DirectoryInfo work = Directory.CreateTempSubdirectory();
        try
        {
            string mods = Path.Combine(work.FullName, "Mods");
            string folder = Directory.CreateDirectory(Path.Combine(mods, "SeventhHeaven")).FullName;
            File.Copy(path!, Path.Combine(folder, "Music.iro"));
            using SeventhHeavenMount mount = new();
            Ff7Installation installation = mount.Open(new LaunchOptions { GameDirectory = work.FullName, Ff7GameDirectory = game!, ModsDirectory = mods });
            Assert.True(installation.ExternalOpeningMusic);
            string track = Ff7MusicResources.ResolvePath(installation, "oa");
            Assert.EndsWith(".minipsf", track, StringComparison.OrdinalIgnoreCase);
            using Ff7Session session = Ff7Session.NewGame(installation);
            for (int tick = 0; tick < 12 && session.Host.Process.Movie is not { Playing: true }; tick++)
            {
                session.AdvanceTick();
            }
            Ff7Movie movie = Assert.IsType<Ff7Movie>(session.Host.Process.Movie);
            Assert.True(movie.Playing);
            Assert.True(File.Exists(Ff7MovieResources.Load(installation, movie.PreparedId).ExternalAudioPath));
            Assert.Equal(0, session.Host.Process.NativeMusicTrack);
            for (int current = movie.Frame; current < 1760 && session.Host.Process.NativeMusicRequest != 1; current++)
            {
                session.Host.PublishMovieFrame(current, false);
                session.AdvanceTick();
                session.AdvanceTick();
            }
            Assert.Equal(665, session.Host.Process.Movie?.Frame);
            Assert.Equal(1, session.Host.Process.NativeMusicTrack);
            CancellationToken token = TestContext.Current.CancellationToken;
            var mixer = new PcmMixer();
            using PcmAudioOutput output = new(mixer);
            bool repeat = session.Host.DescribeNativeMusic(1).Loops;
            using Ff7PsfMusic voice = await Ff7PsfMusic.PrepareAsync(installation, "oa", track, repeat, null, token);
            voice.Start(output, 0, paused: true);
            short[] samples = new short[4096];
            mixer.Render(samples);
            Assert.Equal(0, voice.CaptureFramePosition(0).PositionFrames);
            voice.Pause(false);
            for (int block = 0; block < 100 && samples.All(sample => sample == 0); block++)
            {
                mixer.Render(samples);
                await Task.Delay(5, token);
            }
            Assert.Contains(samples, sample => sample != 0);
            long frame = (long)voice.CaptureFramePosition(0).PositionFrames;
            Ff7MusicVoicePosition position = new(1, voice.Fingerprint, 44100, 2, frame, 0, 0, false) { IsStreaming = true };
            Ff7SessionSave saved = session.Capture() with { AudioPresentation = new() { Music = position } };
            using Ff7Session restored = Ff7Session.Restore(installation, saved);
            restored.Host.PublishMovieFrame(1760, false);
            restored.AdvanceTick();
            Assert.Equal(1, restored.Host.Process.NativeMusicTrack);
            Assert.Equal(1, restored.Host.Process.NativeMusicRequest);
            short[] next = new short[512];
            mixer.Render(next);
            voice.Dispose();
            using Ff7PsfMusic resumed = await Ff7PsfMusic.PrepareAsync(installation, "oa", track, repeat, saved.AudioPresentation.Music, token);
            resumed.Start(output, 0, paused: false);
            Assert.Equal(frame, resumed.CaptureFramePosition(0).PositionFrames);
            short[] actual = new short[next.Length];
            mixer.Render(actual);
            Assert.Equal(next, actual);
        }
        finally
        {
            work.Delete(recursive: true);
        }
    }
}
