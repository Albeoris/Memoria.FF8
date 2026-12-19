using System.Text;

namespace Memoria.FF8.Mods.Tests;

public sealed class SeventhHeavenModImporterTests : IDisposable
{
    private readonly DirectoryInfo work = Directory.CreateTempSubdirectory();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SelectsTheFirstActiveFolderAndPreservesMetadataAndResourceBytes(bool archive)
    {
        string path = Package(archive, """
            <ModInfo>
              <ID>fa8bdeb7-e0df-43f5-a3dd-40fc3f8b9196</ID>
              <Name>Model and music</Name>
              <Author>Test author</Author>
              <Version>1.20</Version>
              <GameLanguage>EN, FR</GameLanguage>
              <ConfigOption><ID>UseModel</ID><Type>Bool</Type><Default>1</Default></ConfigOption>
              <ConfigOption>
                <ID>Variant</ID><Type>List</Type><Default>2</Default>
                <Option Value="1" Name="First" />
                <Option Value="2" Name="Second" PreviewAudio="common\music\vgmstream\sample.ogg" />
              </ConfigOption>
              <ModFolder Folder="choices\first" ActiveWhen="Variant = 1" />
              <ModFolder Folder="choices\second">
                <ActiveWhen><And><Option>UseModel = 1</Option><Option>Variant = 2</Option></And></ActiveWhen>
              </ModFolder>
              <ModFolder Folder="common" />
              <OrderConstraints><Before>de78e7bb-bf33-4347-a384-7a3b14926942</Before></OrderConstraints>
            </ModInfo>
            """, ("common/char/AAAA.HRC", 0), ("common/music/vgmstream/song.ogg", 9), ("common/music/vgmstream/sample.ogg", 8),
            ("choices/first/char/aaaa.hrc", 1), ("choices/second/char/aaaa.hrc", 2), ("choices/second-extra/char/unwanted.hrc", 3), ("battle/scene.bin", 4));
        JunctionModPackage package = SeventhHeavenModImporter.Open(path);
        Assert.Equal("Model and music", package.Name);
        Assert.Equal(path, package.SourcePath);
        Assert.Equal(Guid.Parse("fa8bdeb7-e0df-43f5-a3dd-40fc3f8b9196"), package.Manifest.Id);
        Assert.Equal("Test author", package.Manifest.Author);
        Assert.Equal("1.20", package.Manifest.Version);
        Assert.Equal(["EN", "FR"], package.Manifest.GameLanguages);
        Assert.Equal(Guid.Parse("de78e7bb-bf33-4347-a384-7a3b14926942"), Assert.Single(package.Manifest.Before));
        Assert.Equal(2, package.Manifest.Options["Variant"]);
        Assert.Equal(new JunctionOptionValue("Variant", "Second", 2), package.Manifest.OptionValues[1]);
        Assert.Empty(package.HextDocuments);
        Assert.Empty(package.Manifest.Behaviors);
        Assert.Equal(2, package.Files.Count);
        JunctionReplacement model = Assert.Single(package.Files, file => file.RelativePath == "char/aaaa.hrc");
        Assert.Equal("choices/second/char/aaaa.hrc", model.SourcePath);
        Assert.Equal(archive, model.FileSegment is not null);
        Assert.Equal(2, Read(model));
        Assert.Equal(9, Read(Assert.Single(package.Files, file => file.RelativePath == "music/vgmstream/song.ogg")));

        JunctionModPackage first = SeventhHeavenModImporter.Open(path, new Dictionary<string, int> { ["variant"] = 1 });
        Assert.Equal(1, Read(Assert.Single(first.Files, file => file.RelativePath == "char/aaaa.hrc")));
        Assert.Equal(1, first.Manifest.Options["Variant"]);
        JunctionModPackage fallback = SeventhHeavenModImporter.Open(path, new Dictionary<string, int> { ["UseModel"] = 0 });
        Assert.Equal(0, Read(Assert.Single(fallback.Files, file => file.RelativePath == "char/AAAA.HRC")));
        Assert.Throws<InvalidDataException>(() => SeventhHeavenModImporter.Open(path, new Dictionary<string, int> { ["Variant"] = 3 }));
        Assert.Throws<InvalidDataException>(() => SeventhHeavenModImporter.Open(path, new Dictionary<string, int> { ["UseModel"] = 2 }));
        Assert.Throws<InvalidDataException>(() => SeventhHeavenModImporter.Open(path, new Dictionary<string, int> { ["Missing"] = 0 }));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MapsTheRootWithoutExposingDisabledFoldersOrPreviews(bool archive)
    {
        string path = Package(archive, """
            <ModInfo>
              <PreviewFile>thumb.png</PreviewFile>
              <ConfigOption><ID>UseModel</ID><Type>Bool</Type><Default>0</Default></ConfigOption>
              <ModFolder Folder="optional" ActiveWhen="UseModel=1" />
            </ModInfo>
            """, ("optional/char/aaaa.hrc", 0), ("battle/scene.bin", 1), ("thumb.png", 2), ("ReadMe.txt", 3));
        JunctionModPackage package = SeventhHeavenModImporter.Open(path);
        Assert.Equal("battle/scene.bin", Assert.Single(package.Files).RelativePath);
        Assert.Equal("EN", Assert.Single(package.Manifest.GameLanguages));
    }

    [Fact]
    public void RecognizesTheMonitoredMusicFolderAndItsOggDeclarations()
    {
        string path = Package(true, """
            <ModInfo>
              <Readme>docs\notes.md</Readme>
              <FFNxConfig>
                <use_external_music>true</use_external_music>
                <external_music_path>music\vgmstream</external_music_path>
                <external_music_ext>ogg</external_music_ext>
              </FFNxConfig>
            </ModInfo>
            """, ("vgmstream/theme.ogg", 5), ("docs/notes.md", 1), ("vgmstream/desktop.ini", 2));
        JunctionModPackage package = SeventhHeavenModImporter.Open(path);
        Assert.True(package.Manifest.UseExternalMusic);
        Assert.Equal("music/vgmstream", package.Manifest.ExternalMusicPath);
        JunctionReplacement song = Assert.Single(package.Files);
        Assert.Equal("music/vgmstream/theme.ogg", song.RelativePath);
        Assert.Equal("vgmstream/theme.ogg", song.SourcePath);
        Assert.Equal(5, Read(song));
    }

    [Fact]
    public void AllowsStaticResourcesUntilTheUserSelectsAnExternalSoundProvider()
    {
        string path = Package(true, """
            <ModInfo>
              <ConfigOption><ID>UseEffects</ID><Type>Bool</Type><Default>0</Default></ConfigOption>
              <FFNxConfig><use_external_sfx UseEffects="1">true</use_external_sfx></FFNxConfig>
              <ModFolder Folder="sounds" ActiveWhen="UseEffects = 1" />
              <ModFolder Folder="common" />
            </ModInfo>
            """, ("common/char/aaaa.hrc", 4), ("sounds/sfx/sound.ogg", 9));
        Assert.Equal(4, Read(Assert.Single(SeventhHeavenModImporter.Open(path).Files)));
        NotSupportedException error = Assert.Throws<NotSupportedException>(() => SeventhHeavenModImporter.Open(path, new Dictionary<string, int> { ["UseEffects"] = 1 }));
        Assert.Contains("use_external_sfx", error.Message);
    }

    [Fact]
    public void UsesSeventhHeavenComparisonOrderAndAcceptsSpacesInOptionIds()
    {
        string path = Package(false, """
            <ModInfo>
              <ConfigOption><ID>Use alternative</ID><Type>Bool</Type><Default>1</Default></ConfigOption>
              <ModFolder Folder="literal" ActiveWhen="1" />
              <ModFolder Folder="yes" ActiveWhen="Use alternative &lt; 0" />
              <ModFolder Folder="no" ActiveWhen="Use alternative &gt;= 0" />
            </ModInfo>
            """, ("literal/char/aaaa.hrc", 0), ("yes/char/aaaa.hrc", 1), ("no/char/aaaa.hrc", 2));
        Assert.Equal(1, Read(Assert.Single(SeventhHeavenModImporter.Open(path).Files)));
        JunctionModPackage disabled = SeventhHeavenModImporter.Open(path, new Dictionary<string, int> { ["Use alternative"] = 0 });
        Assert.Equal(2, Read(Assert.Single(disabled.Files)));
    }

    [Fact]
    public void RestrictsLanguageDependentSelectionsToTheChosenLanguage()
    {
        string path = Package(true, """
            <ModInfo>
              <GameLanguage>ANY</GameLanguage>
              <ModFolder Folder="en"><ActiveWhen><GameLanguage>EN</GameLanguage></ActiveWhen></ModFolder>
              <ModFolder Folder="fr"><ActiveWhen><GameLanguage>FR</GameLanguage></ActiveWhen></ModFolder>
            </ModInfo>
            """, ("en/kernel/kernel2.bin", 1), ("fr/kernel/kernel2.bin", 2));
        JunctionModPackage package = SeventhHeavenModImporter.Open(path);
        Assert.Equal("EN", Assert.Single(package.Manifest.GameLanguages));
        Assert.Equal(1, Read(Assert.Single(package.Files)));
    }

    [Fact]
    public void StreamsCompressedLgpAndFieldReplacements()
    {
        string path = Path.Combine(work.FullName, "mod.IRO");
        JunctionImporterTests.WriteArchive(path, 0x10002, ("MOD.XML", 0, "<ModInfo />"u8.ToArray()), (@"battle.lgp\aaaa", 1, Convert.FromBase64String("B0FCQ+7z")), (@"flevel.lgp\test.chunk.1", 0, [7]));
        JunctionModPackage package = SeventhHeavenModImporter.Open(path);
        using MemoryStream data = new();
        JunctionReplacement model = Assert.Single(package.Files, file => file.RelativePath == "battle.lgp/aaaa");
        Assert.Null(model.FileSegment);
        model.CopyTo(data);
        Assert.Equal("ABCABCABC", Encoding.ASCII.GetString(data.ToArray()));
        Assert.Equal(7, Read(Assert.Single(package.Files, file => file.RelativePath == "flevel.lgp/test.chunk.1")));
    }

    [Theory]
    [InlineData("inactive/HeXt/ff7/en/patch.txt")]
    [InlineData("inactive/patch.hext")]
    [InlineData("inactive/patch.DLL")]
    [InlineData("inactive/app.exe")]
    [InlineData("inactive/plugin.asi")]
    [InlineData("inactive/plugins/plugin.dat")]
    [InlineData("inactive/script.lua")]
    public void RejectsCodeAnywhereInThePackageEvenInDisabledFolders(string file)
    {
        string path = Package(true, """
            <ModInfo>
              <ConfigOption><ID>Enabled</ID><Type>Bool</Type><Default>0</Default></ConfigOption>
              <ModFolder Folder="inactive" ActiveWhen="Enabled=1" />
              <ModFolder Folder="active" />
            </ModInfo>
            """, ("active/char/aaaa.hrc", 1), (file, 2));
        Assert.Contains(file, Assert.Throws<NotSupportedException>(() => SeventhHeavenModImporter.Open(path)).Message);
    }

    [Theory]
    [InlineData("<LoadLibrary>library.dll</LoadLibrary>")]
    [InlineData("<LoadAssembly>code.dll</LoadAssembly>")]
    [InlineData("<LoadPlugin>plugin.dll</LoadPlugin>")]
    [InlineData("<LoadPrograms />")]
    [InlineData("<Conditional Folder='dynamic' />")]
    [InlineData("<Variable Name='Counter'>1</Variable>")]
    [InlineData("<FFNxConfig><use_external_music>false</use_external_music></FFNxConfig>")]
    [InlineData("<FFNxConfig><use_external_sfx Missing='1'>true</use_external_sfx></FFNxConfig>")]
    [InlineData("<FFNxConfig><use_external_sfx>true</use_external_sfx></FFNxConfig>")]
    [InlineData("<FFNxConfig><ff7_fps_limiter>1</ff7_fps_limiter></FFNxConfig>")]
    [InlineData("<ModFolder Folder='inactive'><ActiveWhen><And><Option>0</Option><RuntimeVar /></And></ActiveWhen></ModFolder>")]
    [InlineData("<GameLanguage>DE</GameLanguage>")]
    public void RejectsUnsupportedDirectivesEvenInInactiveConditions(string directive)
    {
        string path = Package(false, $"<ModInfo>{directive}</ModInfo>", ("char/aaaa.hrc", 1));
        Assert.Throws<NotSupportedException>(() => SeventhHeavenModImporter.Open(path));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NestedResourceRootsAndDecimalCommaVersionsUseTheSelectedLanguageOnce(bool archive)
    {
        string path = Package(archive, """
            <ModInfo>
              <Version>1,00</Version>
              <ConfigOption><ID>Language</ID><Type>Bool</Type><Default>1</Default></ConfigOption>
              <ModFolder Folder="Pack" />
              <ModFolder Folder="Pack/Base" />
              <ModFolder Folder="Pack/Langs/E" ActiveWhen="Language=1" />
              <ModFolder Folder="Pack/Langs/F" ActiveWhen="Language=0" />
            </ModInfo>
            """, ("Pack/Base/magic/spell_00.dds", 1), ("Pack/Langs/E/magic/name_1_00.dds", 2), ("Pack/Langs/F/magic/name_1_00.dds", 3));
        JunctionModPackage package = SeventhHeavenModImporter.Open(path);
        Assert.Equal("1.00", package.Manifest.Version);
        Assert.Equal(2, package.Files.Count);
        Assert.Contains(package.Files, file => file.RelativePath == "magic/name_1_00.dds" && file.SourcePath == "Pack/Langs/E/magic/name_1_00.dds");
        Assert.Contains(package.Files, file => file.RelativePath == "magic/spell_00.dds");
    }

    [Fact]
    public void OnlyIndexedImagesAreAddressedAndTrackPreviewsCanAlsoBeFunctionalResources()
    {
        string path = Package(true, """
            <ModInfo>
              <ConfigOption><ID>Track</ID><Type>List</Type><Default>1</Default>
                <Option Value="1" Name="Alternate" PreviewAudio="vgmstream/nointro.ogg" />
              </ConfigOption>
            </ModInfo>
            """, ("menu/red_00.dds", 1), ("menu/red_00bu.dds", 2), ("movies/opening.ogg", 3), ("vgmstream/nointro.ogg", 4));
        JunctionModPackage package = SeventhHeavenModImporter.Open(path);
        Assert.Equal(3, package.Files.Count);
        Assert.Contains(package.Files, file => file.RelativePath == "music/vgmstream/nointro.ogg");
        Assert.Contains(package.Files, file => file.RelativePath == "movies/opening.ogg");
        Assert.Contains(package.Files, file => file.RelativePath == "menu/red_00.dds");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OpeningCreditsPreserveNativeAndExternalTextureAddresses(bool archive)
    {
        string path = Package(archive, """<ModInfo><ModFolder Folder="prelude" /></ModInfo>""",
            ("prelude/cr/name1_a_00.DDS", 1), ("prelude/cr/opback_a.tex", 2), ("prelude/cr/ff7logo_00.png", 3));
        JunctionModPackage package = SeventhHeavenModImporter.Open(path);
        Assert.Equal(3, package.Files.Count);
        Assert.Equal(1, Read(Assert.Single(package.Files, file => file.RelativePath == "cr/name1_a_00.DDS")));
        Assert.Equal(2, Read(Assert.Single(package.Files, file => file.RelativePath == "cr/opback_a.tex")));
        Assert.Equal(3, Read(Assert.Single(package.Files, file => file.RelativePath == "cr/ff7logo_00.png")));
    }

    [Theory]
    [InlineData("ReShadePreset.ini")]
    [InlineData("textures/unmapped.png")]
    [InlineData("flevel.lgp/test.chunk.10")]
    [InlineData("music/vgmstream/song.psf")]
    public void RejectsUnsupportedActiveFilesWithoutPublishingPartialResults(string unsupported)
    {
        string path = Package(true, "<ModInfo />", ("char/aaaa.hrc", 1), (unsupported, 2));
        Assert.Contains(unsupported, Assert.Throws<NotSupportedException>(() => SeventhHeavenModImporter.Open(path)).Message);
    }

    [Theory]
    [InlineData("<RuntimeVar Var='Byte:0x400000' Values='1'/>")]
    [InlineData("<RuntimeVar Var='Unknown' Values='1'/>")]
    [InlineData("<Or><RuntimeVar Var='FieldID' Values='1'/><Unknown/></Or>")]
    [InlineData("<Not/>")]
    [InlineData("<RuntimeVar Var='FieldID' Values='2' Offset='1'/>")]
    public void UnsupportedRuntimeBranchesAreRejectedEvenForDisabledOptions(string expression)
    {
        string path = Package(true, $"<ModInfo><Conditional Folder='x' ActiveWhen='0'>{expression}</Conditional></ModInfo>", ("x/char/aaaa.hrc", 1));
        Assert.Throws<NotSupportedException>(() => SeventhHeavenModImporter.Open(path));
    }

    [Fact]
    public void AdvancedFacialAnimationsRequireSelectingTheNativeMode()
    {
        string path = Package(true, """
            <ModInfo>
              <ConfigOption><Type>List</Type><ID>eyes</ID><Default>1</Default><Option Value="0" Name="Off"/><Option Value="1" Name="On"/></ConfigOption>
              <FFNxConfig><ff7_advanced_blinking eyes="0">false</ff7_advanced_blinking></FFNxConfig>
              <FFNxConfig><ff7_advanced_blinking eyes="1">true</ff7_advanced_blinking></FFNxConfig>
            </ModInfo>
            """, ("direct/char/aaaa.hrc", 1));
        JunctionModPackage needsSelection = SeventhHeavenModImporter.Open(path, null, requireReplacements: true);
        Assert.Empty(needsSelection.Files);
        Assert.Contains("option.eyes", Assert.Single(needsSelection.Diagnostics));
        Assert.Single(SeventhHeavenModImporter.Open(path, new Dictionary<string, int> { ["eyes"] = 0 }).Files);
    }

    [Theory]
    [InlineData("music/vgmstream/aseri.ogg")]
    [InlineData("movies/opening.avi")]
    [InlineData("kernel/kernel.bin")]
    [InlineData("flevel/maplist")]
    public void RejectsSessionConditionsForResourcesLoadedOutsideTheSelectedScene(string file)
    {
        string path = Package(true, """<ModInfo><Conditional Folder="x"><RuntimeVar Var="PPV" Values="1"/></Conditional></ModInfo>""", ("x/" + file, 1));
        Assert.Throws<NotSupportedException>(() => SeventhHeavenModImporter.Open(path));
    }

    private string Package(bool archive, string manifest, params (string Path, byte Value)[] payload)
    {
        if (archive)
        {
            string path = Path.Combine(work.FullName, "mod.iro");
            JunctionImporterTests.WriteArchive(path, 0x10002, [("mod.xml", 0, Encoding.UTF8.GetBytes(manifest)), .. payload.Select(file => (file.Path.Replace('/', '\\'), 0, new byte[] { file.Value }))]);
            return path;
        }
        File.WriteAllText(Path.Combine(work.FullName, "mod.xml"), manifest);
        foreach ((string path, byte value) in payload)
        {
            string file = Path.Combine(work.FullName, path);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, [value]);
        }
        return work.FullName;
    }

    private static int Read(JunctionReplacement file)
    {
        using Stream stream = file.OpenRead();
        int value = stream.ReadByte();
        Assert.Equal(-1, stream.ReadByte());
        return value;
    }

    public void Dispose()
    {
        work.Delete(recursive: true);
    }
}
