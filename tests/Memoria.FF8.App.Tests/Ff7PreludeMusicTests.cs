using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Memoria.FF7.Resources;
using Memoria.FF8.Audio;
using Memoria.FF8.GameUi;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7PreludeMusicTests
{
    [Fact]
    public void SkipDuringLogoDiscardsEvenAReadyPreludeWhenTitleMusicIsOff()
    {
        using AudioScene scene = new(TitleMusicTrack.Off);
        bool published = false;
        scene.Queue(() => published = true);
        scene.Invoke("FinishPreludeAudio");
        Assert.False(published);
        Assert.Equal(0, scene.Decoder.ReadyCount);
        Assert.Null(scene.Get("musicPlayback"));
        Assert.Equal(new short[2], scene.Render(1));
    }

    [Fact]
    public void SkipCutsThePreludeAndPublishesTheReadyTitleInTheSameUpdate()
    {
        using AudioScene scene = new(TitleMusicTrack.Default);
        PreparedPcmMusic prelude = Track(1000);
        scene.Set("preludeMusic", prelude);
        scene.Queue(() => scene.Invoke("StartTitleMusic", Track(2000)));
        scene.Invoke("UpdatePreludeAudio", false, 127);
        Assert.Equal(new short[2], scene.Render(1));
        scene.Set("musicPlayback", Ff7Scene.CreateTitleMusicPlayback(scene.Output, prelude, 100, false));
        Assert.Equal(new short[] { 1000, 1000 }, scene.Render(1));
        scene.Invoke("FinishPreludeAudio");
        Assert.Equal(new short[] { 2000, 2000 }, scene.Render(1));
        Assert.Null(scene.Get("preludeMusic"));
        Assert.Null(scene.Get("musicSource"));

        static PreparedPcmMusic Track(short sample) => new(new(BitConverter.GetBytes(sample), 44100, 1), new(0, 2), repeats: true);
    }

    [Fact]
    public void TitleSelectionListsInstalledAndModdedTracksWithoutExtractingTheSoundtrack()
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory();
        try
        {
            string data = Path.Combine(directory.FullName, "data");
            string field = Directory.CreateDirectory(Path.Combine(data, "field")).FullName;
            File.WriteAllBytes(Path.Combine(field, "flevel.lgp"), []);
            File.WriteAllBytes(Path.Combine(field, "char.lgp"), []);
            string music = Directory.CreateDirectory(Path.Combine(data, "music_ogg")).FullName;
            File.WriteAllBytes(Path.Combine(music, "kurai.ogg"), []);
            string selected = Path.Combine(directory.FullName, "selected.wav");
            File.WriteAllBytes(selected, []);
            int extracted = 0;
            var installation = Ff7Installation.Discover(directory.FullName).WithReplacementSources(new Dictionary<string, Func<string>>
            {
                ["music/vgmstream/pre.ogg"] = () => throw new InvalidOperationException("Unselected track extracted."),
                ["music/vgmstream/tifa.wav"] = () =>
                {
                    extracted++;
                    return selected;
                }
            });
            string[] names = ["unused", "KURAI", "PRE", "tifa", "missing", "TIFA"];
            TitleMusicTrack[] tracks = TitleMusicTrack.ReadFf7(installation, names);
            Assert.Equal(["track:kurai", "track:pre", "track:tifa"], tracks.Select(track => track.Key));
            Assert.Equal("KURAI", TitleMusicTrack.ResolveFf7("track:missing", tracks, names));
            string track = TitleMusicTrack.ResolveFf7("track:tifa", tracks, names);
            Assert.Equal(0, extracted);
            Assert.Equal(selected, Ff7MusicResources.ResolvePath(installation, track));
            Assert.Equal(1, extracted);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task OriginalCueAndSelectedTitleUseTheirReplacementAudioAndRestartAtTheLogoBoundary()
    {
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? tools = Environment.GetEnvironmentVariable("MEMORIA_FF8_MEDIA_TOOLS");
        Assert.SkipUnless(Directory.Exists(game) && Directory.Exists(tools), "Select installed FFVII music and media tools.");
        Ff7Installation original = Ff7Installation.Discover(game!);
        Assert.Equal("pre", Ff7PcExecutableData.Load(original).MusicNames[0x5F].ToLowerInvariant());
        var installation = original.WithReplacements(new Dictionary<string, string>
        {
            ["music/vgmstream/pre.ogg"] = Ff7MusicResources.ResolvePath(original, "kurai"),
            ["music/vgmstream/tifa.ogg"] = Ff7MusicResources.ResolvePath(original, "pre")
        });
        using AudioScene scene = new("track:tifa");
        scene.Set("installation", installation);
        scene.Set("mediaToolsDirectory", tools!);
        Ff7MusicCache cache = new();
        scene.Set("musicCache", cache);
        scene.Invoke("UpdatePreludeAudio", false, 127);
        scene.WaitForDecode();
        scene.Invoke("UpdatePreludeAudio", false, 127);
        scene.WaitForDecode();
        Assert.Equal(new short[2], scene.Render(1));
        var prelude = await cache.PrepareAsync(tools!, original, "kurai", PcmMusicRepeat.WholeTrackIfUntagged, TestContext.Current.CancellationToken);
        var title = await cache.PrepareAsync(tools!, original, "pre", PcmMusicRepeat.WholeTrackIfUntagged, TestContext.Current.CancellationToken);
        scene.Invoke("UpdatePreludeAudio", true, 127);
        CheckOutput(prelude.Music);
        scene.Invoke("UpdatePreludeAudio", true, 0);
        Assert.Equal(new short[128], scene.Render(64));
        scene.Invoke("RestartPreludeAudio");
        scene.Invoke("UpdatePreludeAudio", false, 127);
        Assert.Null(scene.Get("musicPlayback"));
        scene.Invoke("UpdatePreludeAudio", true, 127);
        CheckOutput(prelude.Music);
        scene.Invoke("FinishPreludeAudio");
        CheckOutput(title.Music);

        void CheckOutput(PreparedPcmMusic expected)
        {
            short[] samples = scene.Render(44100 * 3);
            Assert.Contains(samples, sample => sample != 0);
            Assert.True(MemoryMarshal.AsBytes(samples.AsSpan()).SequenceEqual(expected.Pcm.Bytes.AsSpan(0, samples.Length * sizeof(short))));
        }
    }

    internal sealed class AudioScene : IDisposable
    {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        private readonly Ff7Scene scene = (Ff7Scene)RuntimeHelpers.GetUninitializedObject(typeof(Ff7Scene));
        private readonly PcmMixer mixer = new();

        public AudioScene(string selection)
        {
            Output = new(mixer);
            Set("audioEnabled", true);
            Set("audioOutput", Output);
            Set("musicDecoder", Decoder);
            Set("titleMusicSelection", selection);
            UiPreferences preferences = new() { Ff7TitleMusic = selection };
            Set("dialoguePreferences", (Func<UiPreferences>)(() => preferences));
        }

        public PcmAudioOutput Output { get; }
        public AudioDecodeQueue Decoder { get; } = new(exception => throw exception);

        public void Queue(Action apply)
        {
            object owner = typeof(Ff7Scene).GetField("MusicDecodeOwner", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            Decoder.Queue(owner, _ => Task.FromResult(true), _ => apply());
            WaitForDecode();
        }

        public void WaitForDecode()
        {
            Assert.True(SpinWait.SpinUntil(() => Decoder.ReadyCount == 1, TimeSpan.FromSeconds(15)));
        }

        public short[] Render(int frames)
        {
            short[] samples = new short[frames * 2];
            mixer.Render(samples);
            return samples;
        }

        public object? Get(string name) => typeof(Ff7Scene).GetField(name, PrivateInstance)!.GetValue(scene);
        public void Set(string name, object value) => typeof(Ff7Scene).GetField(name, PrivateInstance)!.SetValue(scene, value);
        public void Invoke(string name, params object[] arguments) => typeof(Ff7Scene).GetMethod(name, PrivateInstance)!.Invoke(scene, arguments);

        public void Dispose()
        {
            Invoke("StopMusicAudio");
            Decoder.Dispose();
            Output.Dispose();
        }
    }
}
