using System.Text;

namespace Memoria.FF8.Mods.Tests;

public sealed class SeventhHeavenManifestTests : IDisposable
{
    private readonly DirectoryInfo work = Directory.CreateTempSubdirectory();

    [Fact]
    public void RepeatedBlankSectionLabelsKeepOneFixedValue()
    {
        string path = Archive("""
            <ModInfo>
              <ConfigOption><Type>List</Type><Default>0</Default><ID>Section</ID><Name>Fonts</Name><Option Value="0" Name="" /></ConfigOption>
              <ConfigOption><Type>Bool</Type><Default>1</Default><ID>UseFont</ID></ConfigOption>
              <ConfigOption><Type>List</Type><Default>0</Default><ID>Section</ID><Name>Models</Name><Description>Choose models</Description><Option Value="0" Name="" /></ConfigOption>
              <ModFolder Folder="fonts" ActiveWhen="UseFont = 1" />
            </ModInfo>
            """, "fonts/menu/usfont_a_l_00.dds");
        JunctionModPackage package = SeventhHeavenModImporter.Open(path);
        Assert.Equal(0, package.Manifest.Options["Section"]);
        Assert.Equal("Section", Assert.Single(package.Manifest.OptionValues).Setting);
        Assert.Equal("menu/usfont_a_l_00.dds", Assert.Single(package.Files).RelativePath);
        Assert.Throws<InvalidDataException>(() => SeventhHeavenModImporter.Open(path, new Dictionary<string, int> { ["Section"] = 1 }));
    }

    [Theory]
    [InlineData("<Option Value='0' Name='Selectable'/>")]
    [InlineData("<Option Value='0' Name='' PreviewFile='../unsafe.png'/>")]
    public void RepeatedSettingsStillValidateEveryChoice(string choice)
    {
        string path = Archive($"""
            <ModInfo>
              <ConfigOption><Type>List</Type><Default>0</Default><ID>Section</ID><Option Value="0" Name="" /></ConfigOption>
              <ConfigOption><Type>List</Type><Default>0</Default><ID>Section</ID>{choice}</ConfigOption>
            </ModInfo>
            """, "kernel/window.bin");
        Assert.Throws<InvalidDataException>(() => SeventhHeavenModImporter.Open(path));
    }

    [Fact]
    public void AllVariantsMissingTheSameParentPreserveChoiceAndPhysicalPath()
    {
        string path = Archive(Variants, "blue/magic/flare_00.dds", "red/magic/flare_00.dds");
        JunctionReplacement first = Assert.Single(SeventhHeavenModImporter.Open(path).Files);
        JunctionReplacement second = Assert.Single(SeventhHeavenModImporter.Open(path, new Dictionary<string, int> { ["Blue"] = 0 }).Files);
        Assert.Equal("magic/flare_00.dds", first.RelativePath);
        Assert.Equal(first.RelativePath, second.RelativePath);
        Assert.Equal("blue/magic/flare_00.dds", first.SourcePath);
        Assert.Equal("red/magic/flare_00.dds", second.SourcePath);
    }

    [Theory]
    [InlineData("other/magic/flare_00.dds")]
    [InlineData("red/preview.png")]
    [InlineData("variants/red/magic/flare_00.dds")]
    public void IncompleteOrConflictingLayoutsDoNotChangeFolderSelection(string other)
    {
        string path = Archive(Variants, "blue/magic/flare_00.dds", other);
        Assert.Empty(SeventhHeavenModImporter.Open(path).Files);
    }

    [Fact]
    public void LanguageAndOptionSiblingsLoadTheFirstFontPageAndPreserveRequirements()
    {
        string path = Archive("""
            <ModInfo>
              <GameLanguage>EN</GameLanguage>
              <ConfigOption><Type>List</Type><ID>Fix</ID><Default>1</Default><Option Value="0" Name="Off"/><Option Value="1" Name="On"/></ConfigOption>
              <ModFolder Folder="font/base"><ActiveWhen><GameLanguage>EN</GameLanguage><Option>Fix=1</Option></ActiveWhen></ModFolder>
              <ModFolder Folder="font/english"><ActiveWhen><GameLanguage>EN</GameLanguage><Option>Fix=1</Option></ActiveWhen></ModFolder>
              <Compatibility><Require ModID="cca3a6cd-07b7-46ca-b632-f81fe55a55d1">Base font</Require></Compatibility>
            </ModInfo>
            """, "font/base/kernel/window.bin", "font/base/menu/usfont_a_l_00.dds", "font/english/menu/usfont_a_l_00.dds");
        JunctionModPackage package = SeventhHeavenModImporter.Open(path);
        Assert.Equal("EN", Assert.Single(package.Manifest.GameLanguages));
        Assert.Equal(Guid.Parse("cca3a6cd-07b7-46ca-b632-f81fe55a55d1"), Assert.Single(package.Manifest.RequiredMods));
        Assert.Equal(2, package.Files.Count);
        Assert.Contains(package.Files, file => file.RelativePath == "kernel/window.bin");
        Assert.Contains(package.Files, file => file.SourcePath == "font/base/menu/usfont_a_l_00.dds");
    }

    private const string Variants = """
        <ModInfo>
          <ConfigOption><Type>Bool</Type><ID>Blue</ID><Default>1</Default></ConfigOption>
          <ModFolder Folder="Variants\blue" ActiveWhen="Blue=1" />
          <ModFolder Folder="variants/red" ActiveWhen="Blue=0" />
        </ModInfo>
        """;

    private string Archive(string manifest, params string[] paths)
    {
        string path = Path.Combine(work.FullName, "test.iro");
        JunctionImporterTests.WriteArchive(path, 0x10002, [("mod.xml", 0, Encoding.UTF8.GetBytes(manifest)), .. paths.Select(file => (file, 0, new byte[] { 1 }))]);
        return path;
    }

    public void Dispose()
    {
        work.Delete(recursive: true);
    }
}
