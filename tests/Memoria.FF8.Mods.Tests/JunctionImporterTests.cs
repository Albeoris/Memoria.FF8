using System.Text;

namespace Memoria.FF8.Mods.Tests;

public sealed class JunctionImporterTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "ff8-junction-import-" + Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData(0x10000)]
    [InlineData(0x10001)]
    [InlineData(0x10002)]
    public void ReadsVersionedArchivesWithoutCrossingPayloadBoundaries(int version)
    {
        string path = Archive(version, ("movies/test.cam", 0, "first"u8.ToArray()), ("movies/second.cam", 0, "second"u8.ToArray()));
        JunctionArchive archive = new(path);
        using Stream stream = archive.Find("MOVIES\\TEST.CAM")!.OpenRead();
        byte[] buffer = new byte[100];
        Assert.Equal(5, stream.Read(buffer));
        Assert.Equal("first", Encoding.UTF8.GetString(buffer, 0, 5));
        Assert.Equal(0, stream.Read(buffer));
    }

    [Theory]
    [InlineData(1, "B0FCQ+7z")]
    [InlineData(2, "CQAAAAUAAABdAAAQAAAgkISHJf6Bo///YWQAAA==")]
    public void StreamsOriginalLzsAndLzmaContainerPayloads(int flags, string encoded)
    {
        string path = Archive(0x10002, ("movies/test.cam", flags, Convert.FromBase64String(encoded)));
        JunctionArchiveEntry entry = new JunctionArchive(path).Entries.Single();
        using Stream stream = entry.OpenRead();
        using MemoryStream result = new();
        // One-byte reads exercise LZS matches across calls and the streaming LZMA decoder.
        int value;
        while ((value = stream.ReadByte()) >= 0)
        {
            result.WriteByte((byte)value);
        }
        Assert.Equal("ABCABCABC", Encoding.ASCII.GetString(result.ToArray()));
        Assert.Equal(flags == 2 ? 9L : null, entry.Length);
    }

    [Fact]
    public void FollowsDirectoryRedirectAndRejectsCycles()
    {
        string path = Archive(0x10002, ("movies/test.cam", 0, [1, 2, 3]));
        using (FileStream stream = new(path, FileMode.Open, FileAccess.ReadWrite))
        using (BinaryWriter writer = new(stream))
        {
            stream.Position = stream.Length;
            int redirect = checked((int)stream.Position);
            writer.Write(-1);
            writer.Write(16L);
            stream.Position = 12;
            writer.Write(redirect);
        }
        Assert.Single(new JunctionArchive(path).Entries);
        using (FileStream stream = new(path, FileMode.Open, FileAccess.ReadWrite))
        using (BinaryWriter writer = new(stream))
        {
            stream.Position = stream.Length - 8;
            writer.Write(stream.Length - 12);
        }
        Assert.Throws<InvalidDataException>(() => new JunctionArchive(path));
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("/absolute")]
    [InlineData("C:\\escape")]
    [InlineData("movies//double")]
    [InlineData("movies/alias.")]
    [InlineData("movies/alias ")]
    public void RejectsUnsafeArchivePaths(string name)
    {
        string path = Archive(0x10002, (name, 0, [1]));
        Assert.Throws<InvalidDataException>(() => new JunctionArchive(path));
    }

    [Fact]
    public void RejectsCaseInsensitiveDuplicatePaths()
    {
        string path = Archive(0x10002, ("movies/test.cam", 0, [1]), ("MOVIES/test.cam", 0, [2]));
        Assert.Throws<InvalidDataException>(() => new JunctionArchive(path));
    }

    [Fact]
    public void RejectsOutOfBoundsAndDirectoryOverlappingPayloads()
    {
        foreach (long offset in new[] { 16L, long.MaxValue })
        {
            string path = Archive(0x10002, ("x", 0, [1]));
            using (FileStream stream = new(path, FileMode.Open, FileAccess.ReadWrite))
            using (BinaryWriter writer = new(stream))
            {
                stream.Position = 20 + 4 + 2 + 4;
                writer.Write(offset);
            }
            Assert.Throws<InvalidDataException>(() => new JunctionArchive(path));
        }
    }

    [Theory]
    [InlineData(3)]
    [InlineData(16)]
    [InlineData(65536)]
    public void RejectsUnknownArchiveFlags(int flags)
    {
        string path = Archive(0x10002, ("movies/test.cam", flags, [1]));
        Assert.Throws<NotSupportedException>(() => new JunctionArchive(path));
    }

    [Fact]
    public void AppliesDefaultOptionsAndPreservesLocalizedLogicalPaths()
    {
        string path = Package("""
            <ModInfo>
              <Name>Actual title</Name>
              <ConfigOption><ID>Enabled</ID><Type>Bool</Type><Default>1</Default></ConfigOption>
              <ModFolder Folder="Inactive" ActiveWhen="Enabled = 0" />
              <ModFolder Folder="CRF" ActiveWhen="Enabled = 1" />
              <FFNxConfig><enable_ffmpeg_videos Enabled="1">1</enable_ffmpeg_videos></FFNxConfig>
            </ModInfo>
            """, ("CRF/movies/test.cam", [1]), ("CRF/lang-en/movies/ending.avi", [2]), ("Inactive/movies/test.cam", [3]), ("movies/root.cam", [4]));
        JunctionModPackage package = JunctionModImporter.Open(path);
        Assert.Equal("Actual title", package.Name);
        Assert.Equal(new[] { "movies/test.cam", "lang-en/movies/ending.avi" }, package.Files.Select(file => file.RelativePath));
        Assert.Equal("CRF/movies/test.cam", package.Files[0].SourcePath);
        Assert.Empty(package.Diagnostics);
        using MemoryStream bytes = new();
        package.Files[1].CopyTo(bytes);
        Assert.Equal(new byte[] { 2 }, bytes.ToArray());
    }

    [Fact]
    public void RootFallbackAndFolderPackagesUseTheSameStaticManifestContract()
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "mod.xml"), "<ModInfo><Name>Folder title</Name><PreviewFile>picture.png</PreviewFile></ModInfo>");
        File.WriteAllBytes(Path.Combine(directory, "picture.png"), [0]);
        Directory.CreateDirectory(Path.Combine(directory, "movies"));
        File.WriteAllBytes(Path.Combine(directory, "movies", "test.cam"), [1, 2]);
        JunctionModPackage package = JunctionModImporter.Open(directory);
        Assert.Equal("Folder title", package.Name);
        JunctionReplacement file = Assert.Single(package.Files);
        Assert.Equal("movies/test.cam", file.RelativePath);
        Assert.Equal("movies/test.cam", file.SourcePath);
    }

    [Theory]
    [InlineData("<LoadLibrary>bad.dll</LoadLibrary>")]
    [InlineData("<LoadPrograms />")]
    [InlineData("<Conditional Folder='Dynamic' />")]
    [InlineData("<Compatibility><Unknown /></Compatibility>")]
    [InlineData("<OrderConstraints><Unknown /></OrderConstraints>")]
    [InlineData("<Variable Name='Counter'>1</Variable>")]
    [InlineData("<UnknownBehavior />")]
    [InlineData("<FFNxConfig><enable_vsync>1</enable_vsync></FFNxConfig>")]
    public void RejectsUnsupportedManifestBehaviorRegardlessOfDisabledFolder(string behavior)
    {
        string path = Package($"<ModInfo><Name>Disabled</Name><ModFolder Folder='No Change' />{behavior}</ModInfo>");
        Assert.Throws<NotSupportedException>(() => JunctionModImporter.Open(path));
    }

    [Theory]
    [InlineData("hext/patch.txt")]
    [InlineData("Inactive/helper.exe")]
    [InlineData("library.dll")]
    public void RejectsExecutablePayloadsEvenWhenTheirFolderIsNotSelected(string name)
    {
        string path = Package("<ModInfo><ModFolder Folder='No Change' /></ModInfo>", (name, [1]));
        Assert.Throws<NotSupportedException>(() => JunctionModImporter.Open(path));
    }

    [Theory]
    [InlineData("EN")]
    [InlineData("FR, EN")]
    [InlineData("ANY")]
    [InlineData("FR")]
    public void PreservesDeclaredLanguagesWithoutRestrictingResources(string language)
    {
        string path = Package($"<ModInfo><GameLanguage>{language}</GameLanguage></ModInfo>", ("movies/test.cam", [1]));
        JunctionModPackage package = JunctionModImporter.Open(path);
        Assert.Single(package.Files);
        Assert.Equal(language.Split(", "), package.Manifest.GameLanguages);
    }

    [Theory]
    [InlineData(2, "fr")]
    [InlineData(6, "ja")]
    [InlineData(7, "en")]
    public void ReadsTextLanguageFromSelectedOptionIndependentlyOfInstallation(int option, string expected)
    {
        const string manifest = """
            <ModInfo>
              <ConfigOption><ID>Language</ID><Type>List</Type><Default>2</Default>
                <Option Value="2" Name="French"/><Option Value="6" Name="Japanese"/><Option Value="7" Name="Custom"/>
              </ConfigOption>
              <FFNxConfig>
                <game_language Language="2">2</game_language>
                <game_language Language="6">6</game_language>
                <game_language Language="7">1</game_language>
              </FFNxConfig>
            </ModInfo>
            """;
        JunctionModPackage package = JunctionModImporter.Open(Package(manifest), new Dictionary<string, int> { ["Language"] = option }, "it");
        Assert.Equal(expected, package.Manifest.TextLanguage);
    }

    [Fact]
    public void EvaluatesNestedDefaultConditionsAndDoesNotHideUnsupportedBranches()
    {
        string option = "<ConfigOption><ID>Enabled</ID><Type>Bool</Type><Default>1</Default></ConfigOption>";
        string condition = "<ActiveWhen><And><Option>Enabled &gt;= 1</Option><Not><Option>Enabled != 1</Option></Not><GameLanguage>EN</GameLanguage></And></ActiveWhen>";
        string path = Package($"<ModInfo>{option}<ModFolder Folder='CRF'>{condition}</ModFolder></ModInfo>", ("CRF/movies/test.cam", [1]));
        Assert.Equal("movies/test.cam", Assert.Single(JunctionModImporter.Open(path).Files).RelativePath);
        path = Package($"<ModInfo>{option}<ModFolder Folder='CRF'><ActiveWhen><Or><Option>Enabled = 1</Option><Unknown /></Or></ActiveWhen></ModFolder></ModInfo>");
        Assert.Throws<NotSupportedException>(() => JunctionModImporter.Open(path));
    }

    [Theory]
    [InlineData("=")]
    [InlineData("==")]
    [InlineData("!=")]
    [InlineData("&lt;&gt;")]
    [InlineData("&gt;")]
    [InlineData("&lt;")]
    [InlineData("&gt;=")]
    [InlineData("&lt;=")]
    public void UndeclaredStaticOptionComparisonsAreInactiveForEveryOperator(string comparison)
    {
        string path = Package($"<ModInfo><ModFolder Folder='base'/><ModFolder Folder='alternate' ActiveWhen='Missing {comparison} 1'/></ModInfo>", ("base/movies/base.cam", [1]), ("alternate/movies/alternate.cam", [2]));
        Assert.Equal("movies/base.cam", Assert.Single(JunctionModImporter.Open(path).Files).RelativePath);
    }

    [Fact]
    public void MissingStaticOptionCanBeNegatedWithoutInventingAZeroValue()
    {
        string path = Package("<ModInfo><ModFolder Folder='Assets'><ActiveWhen><Not><Option>Missing != 1</Option></Not></ActiveWhen></ModFolder></ModInfo>", ("Assets/movies/test.cam", [1]));
        Assert.Single(JunctionModImporter.Open(path).Files);
    }

    [Fact]
    public void DriverConfigurationSelectorsDoNotBecomeInactiveStaticOptions()
    {
        string path = Package("<ModInfo><ModFolder Folder='Assets' ActiveWhen='ffnx_game_language = 1'/></ModInfo>");
        Assert.Throws<NotSupportedException>(() => JunctionModImporter.Open(path));
    }

    [Theory]
    [InlineData("mods/textures")]
    [InlineData("textures")]
    [InlineData("movies")]
    [InlineData("music")]
    [InlineData("field")]
    [InlineData("battle")]
    public void SelectedResourceAlsoUsedAsAPreviewRemainsAReplacement(string subtree)
    {
        string manifest = $"""
            <ModInfo>
              <ConfigOption>
                <ID>Choice</ID><Type>List</Type><Default>1</Default>
                <Option Value="0" Name="Other" PreviewFile="Inactive/{subtree}/example.dds"/>
                <Option Value="1" Name="Selected" PreviewFile="Selected/{subtree}/example.dds"/>
                <Option Value="2" Name="Standalone preview" PreviewFile="Selected/cover.png"/>
              </ConfigOption>
              <ModFolder Folder="Selected" ActiveWhen="Choice = 1"/>
              <ModFolder Folder="Inactive" ActiveWhen="Choice = 0"/>
            </ModInfo>
            """;
        string path = Package(manifest, ($"Selected/{subtree}/example.dds", [1]), ($"Inactive/{subtree}/example.dds", [2]), ("Selected/cover.png", [3]));
        JunctionReplacement replacement = Assert.Single(JunctionModImporter.Open(path).Files);
        Assert.Equal($"{subtree}/example.dds", replacement.RelativePath);
        Assert.Equal($"Selected/{subtree}/example.dds", replacement.SourcePath);
        using Stream content = replacement.OpenRead();
        Assert.Equal(1, content.ReadByte());
    }

    [Theory]
    [InlineData("Variable")]
    [InlineData("GameState")]
    public void DynamicExpressionsStillFailInsideAnInactiveStaticBranch(string expression)
    {
        string path = Package($"<ModInfo><ModFolder Folder='Assets'><ActiveWhen><And><Option>Missing = 1</Option><{expression}>1</{expression}></And></ActiveWhen></ModFolder></ModInfo>");
        Assert.Throws<NotSupportedException>(() => JunctionModImporter.Open(path));
    }

    [Fact]
    public void ReadsDeclarativeMediaSettingsAndKeepsSelectedResourceRoot()
    {
        string path = Package("""
            <ModInfo xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
              <ContainsMovies>true</ContainsMovies><ContainsMusic>false</ContainsMusic>
              <FFNxConfig><ffmpeg_video_ext>mp4</ffmpeg_video_ext><use_external_music Enabled="1">true</use_external_music></FFNxConfig>
              <ConfigOption><ID>Enabled</ID><Type>Bool</Type><Default>1</Default></ConfigOption>
              <ModFolder Folder="data/movies" ActiveWhen="1" />
            </ModInfo>
            """, ("data/movies/opening.mp4", [1]));
        JunctionModPackage package = JunctionModImporter.Open(path);
        Assert.Equal("movies/opening.mp4", Assert.Single(package.Files).RelativePath);
        Assert.Equal("data/movies/opening.mp4", package.Files[0].SourcePath);
        Assert.True(package.Manifest.ContainsMovies);
        Assert.False(package.Manifest.ContainsMusic);
        Assert.True(package.Manifest.UseExternalMusic);
        Assert.Equal("mp4", package.Manifest.VideoExtension);
    }

    [Fact]
    public void InactiveResourceSettingsDoNotApplyAndUnknownOptionFails()
    {
        string option = "<ConfigOption><ID>Enabled</ID><Type>Bool</Type><Default>0</Default></ConfigOption>";
        string path = Package($"<ModInfo>{option}<FFNxConfig><use_external_music Enabled='1'>true</use_external_music></FFNxConfig><ModFolder Folder='Assets' ActiveWhen='0'/></ModInfo>", ("Assets/music/track.ogg", [1]));
        JunctionModPackage package = JunctionModImporter.Open(path);
        Assert.Null(package.Manifest.UseExternalMusic);
        Assert.Empty(package.Files);
        path = Package("<ModInfo><FFNxConfig><use_external_music Missing='1'>true</use_external_music></FFNxConfig></ModInfo>");
        Assert.Throws<NotSupportedException>(() => JunctionModImporter.Open(path));
    }

    [Fact]
    public void ImportsGuidRelationshipsAndRejectsUnknownCompatibility()
    {
        Guid own = Guid.NewGuid();
        Guid other = Guid.NewGuid();
        string path = Package($"<ModInfo><ID>{own}</ID><Compatibility><Require ModID='{other}'>Dependency</Require></Compatibility><OrderConstraints><Before>{other}</Before><After>{own}</After></OrderConstraints></ModInfo>");
        JunctionManifestMetadata manifest = JunctionModImporter.Open(path).Manifest;
        Assert.Equal(own, manifest.Id);
        Assert.Equal(other, Assert.Single(manifest.RequiredMods));
        Assert.Equal(other, Assert.Single(manifest.Before));
        Assert.Equal(own, Assert.Single(manifest.After));
    }

    [Theory]
    [InlineData("minipsf")]
    [InlineData("psf")]
    [InlineData("ogg")]
    public void MapsExternalMusicDriverPathsOntoSelectedPackageResources(string extension)
    {
        string manifest = $"<ModInfo><FFNxConfig><use_external_music>true</use_external_music><external_music_path>data/music/synth</external_music_path><external_music_ext>{extension}</external_music_ext><he_bios_path>data/music/synth/bios.bin</he_bios_path></FFNxConfig><ModFolder Folder='data/music/synth' ActiveWhen='1'/></ModInfo>";
        string path = Package(manifest, ($"data/music/synth/track.{extension}", [1]), ("data/music/synth/shared.psflib", [2]), ("data/music/synth/bios.bin", [3]), ("data/music/synth/config.toml", []));
        JunctionModPackage package = JunctionModImporter.Open(path);
        Assert.Equal("music/synth", package.Manifest.ExternalMusicPath);
        Assert.Equal(extension, package.Manifest.ExternalMusicExtension);
        Assert.Equal("music/synth/bios.bin", package.Manifest.PsfBiosPath);
        Assert.Equal(4, package.Files.Count);
        Assert.Contains(package.Files, file => file.RelativePath == $"music/synth/track.{extension}");
        Assert.Contains(package.Files, file => file.RelativePath == "music/synth/shared.psflib");
    }

    [Theory]
    [InlineData("external_music_path", "../music")]
    [InlineData("external_music_path", "/music")]
    [InlineData("he_bios_path", "C:/bios.bin")]
    [InlineData("external_music_ext", "../minipsf")]
    public void RejectsUnsafeExternalMusicResourceSettings(string key, string value)
    {
        string path = Package($"<ModInfo><FFNxConfig><{key}>{value}</{key}></FFNxConfig></ModInfo>");
        Assert.Throws<InvalidDataException>(() => JunctionModImporter.Open(path));
    }

    [Fact]
    public void RejectsUnsupportedExternalMusicFormatsAndConflictingPaths()
    {
        string path = Package("<ModInfo><FFNxConfig><external_music_ext>unknown</external_music_ext></FFNxConfig></ModInfo>");
        Assert.Throws<NotSupportedException>(() => JunctionModImporter.Open(path));
        path = Package("<ModInfo><FFNxConfig><external_music_path>music/a</external_music_path><external_music_path>music/b</external_music_path></FFNxConfig></ModInfo>");
        Assert.Throws<InvalidDataException>(() => JunctionModImporter.Open(path));
    }

    [Fact]
    public void ProfileDiscoveryExcludesUndeclaredLibrariesOnlyWhileTheirFolderIsInactive()
    {
        string path = Package("""
            <ModInfo>
                <LoadLibrary>Base\engine.dll</LoadLibrary>
                <ConfigOption><ID>extra</ID><Name>Extra</Name><Type>Bool</Type><Default>0</Default></ConfigOption>
                <ModFolder Folder="Base"/>
                <ModFolder Folder="Options\Extra"><ActiveWhen><Option>extra = 1</Option></ActiveWhen></ModFolder>
            </ModInfo>
            """, ("Base/engine.dll", [1]), ("Base/data/example.bin", [2]), ("options/extra/nested/unused.DLL", [3]));

        JunctionModPackage package = JunctionModImporter.OpenForDiscovery(path, null);

        Assert.True(package.Manifest.RequiresProfileAdmission);
        Assert.Equal("Base/engine.dll", Assert.Single(package.Manifest.DeclaredLibraries));
        Assert.Equal("Base/engine.dll", Assert.Single(package.Manifest.SelectedLibraries));
        Assert.Equal("example.bin", Assert.Single(package.Files).RelativePath);
        Assert.Throws<NotSupportedException>(() => JunctionModImporter.Open(path));
        NotSupportedException selected = Assert.Throws<NotSupportedException>(() => JunctionModImporter.OpenForDiscovery(path, new Dictionary<string, int> { ["extra"] = 1 }));
        Assert.Contains("options/extra/nested/unused.DLL", selected.Message);
    }

    [Theory]
    [InlineData("Extra/unused.dll")]
    [InlineData("Extra/unused.exe")]
    public void InactiveCodeStillFailsDiscoveryWithoutProfileAdmission(string source)
    {
        string path = Package("<ModInfo><ModFolder Folder='Extra' ActiveWhen='0'/></ModInfo>", (source, [1]));
        Assert.Throws<NotSupportedException>(() => JunctionModImporter.OpenForDiscovery(path, null));
    }

    [Theory]
    [InlineData("Base/Extra/helper.dll")]
    [InlineData("Extras/helper.dll")]
    [InlineData("Extra/helper.exe")]
    [InlineData("Extra/hext/ff8/en_nv/helper.dll")]
    [InlineData("Extra/patch.hext")]
    public void ProfileDiscoveryStillRejectsSelectedOrUnrelatedCode(string source)
    {
        string path = Package("""
            <ModInfo>
                <LoadLibrary>Base/engine.dll</LoadLibrary>
                <ModFolder Folder="Base"/>
                <ModFolder Folder="Base/Extra" ActiveWhen="0"/>
                <ModFolder Folder="Extra" ActiveWhen="0"/>
            </ModInfo>
            """, ("Base/engine.dll", [1]), (source, [2]));

        NotSupportedException error = Assert.Throws<NotSupportedException>(() => JunctionModImporter.OpenForDiscovery(path, null));
        Assert.Contains(source, error.Message);
    }

    private string Package(string manifest, params (string Name, byte[] Content)[] files)
    {
        return Archive(0x10002, new[] { ("mod.xml", 0, Encoding.UTF8.GetBytes(manifest)) }.Concat(files.Select(file => (file.Name, 0, file.Content))).ToArray());
    }

    private string Archive(int version, params (string Name, int Flags, byte[] Content)[] files)
    {
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".iroj");
        WriteArchive(path, version, files);
        return path;
    }

    internal static void WriteArchive(string path, int version, params (string Name, int Flags, byte[] Content)[] files)
    {
        IrosArchiveFixture.WriteArchive(path, version, files);
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, true);
        }
    }
}
