using System.Security.Cryptography;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7FieldMusicTests
{
    [Theory]
    [InlineData("music_ogg")]
    [InlineData("music/vgmstream")]
    [InlineData("vgmstream")]
    public void FieldMusicUsesTheMountedVariantAndRejectsOtherSessionConditions(string folder)
    {
        DirectoryInfo work = Directory.CreateTempSubdirectory();
        try
        {
            string field = Directory.CreateDirectory(Path.Combine(work.FullName, "data", "field")).FullName;
            File.WriteAllBytes(Path.Combine(field, "flevel.lgp"), []);
            File.WriteAllBytes(Path.Combine(field, "char.lgp"), []);
            string original = Directory.CreateDirectory(Path.Combine(work.FullName, "data", "music_ogg")).FullName;
            File.WriteAllBytes(Path.Combine(original, "chu.ogg"), [0]);
            string mods = Path.Combine(work.FullName, "Mods");
            string mod = Directory.CreateDirectory(Path.Combine(mods, "SeventhHeaven", "mod")).FullName;
            string choice = Directory.CreateDirectory(Path.Combine(mod, "alternate", folder)).FullName;
            string path = Path.Combine(choice, "chu.ogg");
            File.WriteAllBytes(path, [1]);
            string manifest = Path.Combine(mod, "mod.xml");
            File.WriteAllText(manifest, """<ModInfo><Conditional Folder="alternate"><RuntimeVar Var="FieldID" Values="507"/></Conditional></ModInfo>""");
            using SeventhHeavenMount mount = new();
            Ff7Installation installation = mount.Open(new LaunchOptions { GameDirectory = work.FullName, Ff7GameDirectory = work.FullName, Ff7ResourceLanguage = "en", ModsDirectory = mods });
            Ff7Installation selected = installation.ForContext(default(Ff7ResourceContext) with { FieldId = 507 });
            Assert.False(installation.HasSameMusicSource(selected, "CHU"));
            Assert.True(installation.HasSameMusicSource(selected, "other"));
            Assert.Equal(1, File.ReadAllBytes(Ff7MusicResources.ResolvePath(selected, "chu"))[0]);
            Assert.Equal(0, File.ReadAllBytes(Ff7MusicResources.ResolvePath(installation, "chu"))[0]);
            Assert.Same(installation, selected.ForContext(default));
            File.WriteAllText(manifest, """<ModInfo><Conditional Folder="alternate"><And><RuntimeVar Var="FieldID" Values="507"/><RuntimeVar Var="PPV" Values="1"/></And></Conditional></ModInfo>""");
            Assert.Throws<NotSupportedException>(() => SeventhHeavenModImporter.Open(mod));
        }
        finally
        {
            work.Delete(recursive: true);
        }
    }

    [Fact]
    public void SameTrackChangesOnlyWithItsFieldSourceAndResumesFromTheSelectedSamples()
    {
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? tools = Environment.GetEnvironmentVariable("MEMORIA_FF8_MEDIA_TOOLS");
        Assert.SkipUnless(Directory.Exists(game) && Directory.Exists(tools), "Select installed FFVII music and media tools.");
        Ff7Installation original = Ff7Installation.Discover(game!);
        Ff7PcExecutableData native = Ff7PcExecutableData.Load(original);
        int track = native.MusicNames.ToList().FindIndex(name => string.Equals(name, "chu", StringComparison.OrdinalIgnoreCase));
        Assert.True(track > 0);
        string selectedPath = Ff7MusicResources.ResolvePath(original, "kurai");
        var installation = original.WithConditionalReplacements([
            new("music_ogg/chu.ogg", () => selectedPath, context => context.FieldId == native.InitialField),
            new("music/vgmstream/other.ogg", () => throw new InvalidOperationException(), context => context.FieldId == 1)
        ]);
        using Ff7Session initial = Ff7Session.NewGame(installation);
        using Ff7PreludeMusicTests.AudioScene scene = new(TitleMusicTrack.Off);
        scene.Set("installation", installation);
        scene.Set("mediaToolsDirectory", tools!);
        scene.Set("<Session>k__BackingField", initial);
        Play(installation);
        var baseline = Assert.IsType<Ff7MusicVoicePosition>(scene.Get("musicSource"));
        scene.Invoke("UpdateFieldMusic", installation.ForContext(default(Ff7ResourceContext) with { FieldId = 1 }), track);
        Assert.Same(baseline, scene.Get("musicSource"));
        Play(initial.CurrentResources);
        var selected = Assert.IsType<Ff7MusicVoicePosition>(scene.Get("musicSource"));
        Assert.NotEqual(baseline.Fingerprint, selected.Fingerprint);
        using FileStream input = File.OpenRead(selectedPath);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(input)), selected.Fingerprint);
        scene.Render(4096);
        var voice = Assert.IsAssignableFrom<IMusicPlayback>(scene.Get("musicPlayback"));
        long position = (long)voice.CaptureFramePosition(0).PositionFrames;
        Assert.Equal(4096, position);
        Ff7SessionSave saved = initial.Capture() with
        {
            Process = initial.Host.Process with { NativeMusicTrack = track },
            AudioPresentation = new() { Music = selected with { PositionFrames = position } }
        };
        short[] expected = scene.Render(512);
        Play(installation);
        Assert.Equal(baseline, scene.Get("musicSource"));
        using Ff7Session restored = Ff7Session.Restore(installation, saved);
        scene.Set("<Session>k__BackingField", restored);
        scene.Invoke("RestoreAudioPresentation", saved.AudioPresentation, true);
        Play(restored.CurrentResources);
        Assert.Equal(selected, scene.Get("musicSource"));
        Assert.Equal(expected, scene.Render(512));

        void Play(Ff7Installation resources)
        {
            scene.Invoke("UpdateFieldMusic", resources, track);
            scene.WaitForDecode();
            scene.Decoder.Pump();
        }
    }
}
