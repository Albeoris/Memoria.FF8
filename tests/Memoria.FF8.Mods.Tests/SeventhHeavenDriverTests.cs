using System.Text;
using Memoria.FF7.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods.Tests;

public sealed class SeventhHeavenDriverTests : IDisposable
{
    private readonly DirectoryInfo work = Directory.CreateTempSubdirectory();
    private string Package => Path.Combine(work.FullName, "Mods", "SeventhHeaven", "Bank");

    private void Write(string file, string text = "sample")
    {
        string path = Path.Combine(Package, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    [Fact]
    public void MountSelectsContextualSamplesAndKeepsCursorsLocalToPlayback()
    {
        string field = Directory.CreateDirectory(Path.Combine(work.FullName, "data", "field")).FullName;
        File.WriteAllBytes(Path.Combine(field, "flevel.lgp"), []);
        File.WriteAllBytes(Path.Combine(field, "char.lgp"), []);
        Write("mod.xml", """
            <ModInfo>
              <FFNxConfig>
                <use_external_sfx>true</use_external_sfx>
                <external_audio_number_of_channels>2</external_audio_number_of_channels>
                <ff7_footsteps>true</ff7_footsteps>
                <external_sfx_always_centered>true</external_sfx_always_centered>
                <ff7_advanced_blinking>true</ff7_advanced_blinking>
              </FFNxConfig>
            </ModInfo>
            """);
        Write("sfx/config.toml", """
            [md1stin_7_159]
            sequential = [7, 8]
            [md1stin_159]
            sequential = [9]
            [wm_footsteps_1_4_159]
            sequential = [10]
            """);
        foreach (int id in new[] { 7, 8, 9, 10, 159 })
        {
            Write($"sfx/{id}.ogg");
        }
        Write("Ambient/config.toml", """
            [field_66]
            sequential = ["1580"]
            fade_in = 0.2
            fade_out = 1.5
            """);
        Write("Ambient/1580.ogg");
        using SeventhHeavenMount mount = new();
        Ff7Installation game = mount.Open(new LaunchOptions { GameDirectory = work.FullName, Ff7GameDirectory = work.FullName, Ff7ResourceLanguage = "en", ModsDirectory = Path.Combine(work.FullName, "Mods") });
        Assert.True(game.ModOptions.AdvancedBlinking && game.ModOptions.ExternalSfx && game.ModOptions.CenterExternalSfx && game.ModOptions.Footsteps);
        Ff7SoundMap sounds = Ff7SoundMap.Load(game, false);
        Assert.Equal("7", sounds.SelectFieldSound(game, "MD1STIN", 7, 159)?.Name);
        Assert.Equal("7", Ff7SoundMap.Load(game, false).SelectFieldSound(game, "md1stin", 7, 159)?.Name);
        Assert.Equal("8", sounds.SelectFieldSound(game, "md1stin", 7, 159)?.Name);
        Assert.Equal("7", sounds.SelectFieldSound(game, "md1stin", 7, 159)?.Name);
        Assert.Equal("9", sounds.SelectFieldSound(game, "md1stin", 3, 159)?.Name);
        Assert.Equal("159", sounds.SelectFieldSound(game, "other", 3, 159)?.Name);
        Assert.Equal("10", sounds.SelectWorldStep(game, 1, 4)?.Name);
        Assert.Null(sounds.SelectWorldStep(game, 2, 4));
        Assert.Null(sounds.SelectFieldSound(game, "other", 3, 41));
        Ff7ExternalSound ambient = Assert.IsType<Ff7ExternalSound>(Ff7SoundMap.Load(game, true).Select(game, "field_66"));
        Assert.Equal("sample", File.ReadAllText(ambient.Path));
        Assert.Equal(0.2, ambient.FadeIn);
        Assert.Equal(1.5, ambient.FadeOut);
    }

    [Fact]
    public async Task MusicComparisonResolvesTheSelectedMiniPsfLibraryAndBios()
    {
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF7_PSF_MOD");
        Assert.SkipUnless(Directory.Exists(game) && File.Exists(path), "Select FFVII and a PSF music archive.");
        string mods = Path.Combine(work.FullName, "Mods");
        string folder = Directory.CreateDirectory(Path.Combine(mods, "SeventhHeaven")).FullName;
        File.Copy(path!, Path.Combine(folder, "Music.iro"));
        using ModRuntime runtime = new(work.FullName, watch: false, modsDirectory: mods);
        CancellationToken token = TestContext.Current.CancellationToken;
        using ModPreviewDocument preview = ModPreviewDocument.Open(Assert.Single(runtime.ReadSeventhHeaven().Packages), token);
        ModPreviewEntry track = preview.Entries.First(entry => entry.IsMedia && entry.Name.EndsWith(".minipsf", StringComparison.OrdinalIgnoreCase));
        using ModPreviewMediaSources media = await preview.OpenMediaAsync(track, new(work.FullName) { Ff7GameDirectory = game, Ff7ResourceLanguage = "en" }, token);
        ExternalMusicSelection selected = Assert.IsType<ExternalMusicSelection>(media.After.ExternalMusic);
        Assert.Equal(524288, selected.BiosFile!.ReadBytes().Length);
        string dependency = Memoria.FF8.Audio.PsfDocument.Read(selected.File.ReadBytes()).Libraries.First();
        Assert.NotEmpty(selected.ResolveDependency(track.Id, dependency).ReadBytes());
        Assert.Throws<InvalidDataException>(() => selected.ResolveDependency(track.Id, "../outside.psflib"));
    }

    [Theory]
    [InlineData("[field_1]\nsequential = [\"../2\"]")]
    [InlineData("[field_1]\nsequential = []")]
    [InlineData("[field_1]\nsequential = [\"2\"]\n[field_1]\nsequential = [\"3\"]")]
    public void RejectsInvalidSequences(string configuration)
    {
        using MemoryStream stream = new(Encoding.UTF8.GetBytes(configuration));
        Assert.Throws<InvalidDataException>(() => Ff7SoundMap.Read(stream, true));
    }

    [Fact]
    public void OptionalSaveIsNeverMountedAndOriginalMarkersDoNotSelectVoicePluginOrImplicitRoot()
    {
        Write("mod.xml", """
            <ModInfo>
              <Conditional Folder="alternate"><RuntimeVar Var="Byte:0x719C60" Values="233"/></Conditional>
            </ModInfo>
            """);
        Write("alternate/voice/plugin-only.ogg");
        Write("char/aaaa.hrc");
        Assert.Empty(SeventhHeavenModImporter.Open(Package).Files);
        Write("mod.xml", "<ModInfo/>");
        File.Delete(Path.Combine(Package, "alternate", "voice", "plugin-only.ogg"));
        Write("save/save09.ff7");
        Assert.Equal("char/aaaa.hrc", Assert.Single(SeventhHeavenModImporter.Open(Package).Files).SourcePath);
    }

    [Fact]
    public void NativeCanvasSelectsFourByThreeAndExcludesDisabledAnimationFrames()
    {
        Write("mod.xml", """
            <ModInfo>
              <ConfigOption><Type>List</Type><ID>UNCROP</ID><Default>1</Default><Option Value="0" Name="Off"/><Option Value="1" Name="On"/></ConfigOption>
              <FFNxConfig>
                <enable_uncrop UNCROP="0">false</enable_uncrop>
                <enable_uncrop UNCROP="1">true</enable_uncrop>
                <enable_animated_textures>true</enable_animated_textures>
                <disable_animated_textures_on_field><item>md1stin</item></disable_animated_textures_on_field>
              </FFNxConfig>
              <ModFolder Folder="normal" ActiveWhen="ffnx_aspect_ratio = 0"/>
              <ModFolder Folder="wide" ActiveWhen="ffnx_aspect_ratio = 2"/>
            </ModInfo>
            """);
        Write("normal/field/md1stin/md1stin_00_00.dds");
        Write("normal/field/md1stin/md1stin_00_00_abc.dds");
        Write("normal/field/ancnt1/ancnt1_16_11_99ee9e5767e056da.dds");
        Write("wide/char/aaaa.hrc");
        Assert.Empty(SeventhHeavenModImporter.Open(Package, null, requireReplacements: true).Files);
        JunctionModPackage selected = SeventhHeavenModImporter.Open(Package, new Dictionary<string, int> { ["UNCROP"] = 0 });
        Assert.Equal(2, selected.Files.Count);
        Assert.All(selected.Files, file => Assert.StartsWith("normal/", file.SourcePath));
        Assert.DoesNotContain(selected.Files, file => file.SourcePath.EndsWith("_abc.dds", StringComparison.Ordinal));
    }

    public void Dispose()
    {
        work.Delete(true);
    }
}
