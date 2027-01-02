using System.Text;
using System.Xml.Linq;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Mods.Tests;

public sealed class SeventhHeavenMarkerTests : IDisposable
{
    private readonly DirectoryInfo work = Directory.CreateTempSubdirectory();

    [Fact]
    public void FlagsBelongToTheirExactSelectedFolderOrTheRoot()
    {
        XElement manifest = XElement.Parse("""
            <ModInfo>
              <ModFolder Folder="Options"/>
              <ModFolder Folder="Options/Audio"/>
              <ModFolder Folder="Models"/>
            </ModInfo>
            """);
        Dictionary<string, SeventhHeavenMarker> payloads = new()
        {
            ["Hext/root.txt"] = SeventhHeavenMarker.NewThreat,
            ["Options/Audio/HEXT/option.txt"] = SeventhHeavenMarker.OpeningSoundtrack,
            ["Models/hext/other.txt"] = SeventhHeavenMarker.Hardcore
        };
        Assert.Equal([SeventhHeavenMarker.NewThreat], SeventhHeavenMarkers.Select(payloads, manifest, ["Options"]));
        Assert.Equal([SeventhHeavenMarker.NewThreat, SeventhHeavenMarker.OpeningSoundtrack], SeventhHeavenMarkers.Select(payloads, manifest, ["options/audio"]));
        Assert.Throws<NotSupportedException>(() => SeventhHeavenMarkers.Select(payloads, new XElement("ModInfo"), []));
    }

    [Theory]
    [InlineData("hext/conditional.txt")]
    [InlineData("hext/NTVC20.txt")]
    [InlineData("Opening/hext/1.txt")]
    [InlineData("Opening/hext/1.dll")]
    [InlineData("Opening/unknown.hext")]
    public void AnUnrecognizedFileBlocksThePackageEvenInAnInactiveOption(string file)
    {
        string path = Path.Combine(work.FullName, "data.iro");
        const string manifest = """<ModInfo><ModFolder Folder="Opening" ActiveWhen="0"/><ModFolder Folder="Assets"/></ModInfo>""";
        JunctionImporterTests.WriteArchive(path, 0x10002, ("mod.xml", 0, Encoding.UTF8.GetBytes(manifest)), ("Assets/char/aaaa.hrc", 0, [1]), (file, 0, "unreviewed"u8.ToArray()));
        Assert.Contains(file, Assert.Throws<NotSupportedException>(() => SeventhHeavenModImporter.Open(path)).Message);
    }

    [Fact]
    public void AnActiveMarkerRequiresTheVerifiedImageEvenWithoutAConsumer()
    {
        string field = Directory.CreateDirectory(Path.Combine(work.FullName, "data", "field")).FullName;
        File.WriteAllBytes(Path.Combine(field, "flevel.lgp"), []);
        File.WriteAllBytes(Path.Combine(field, "char.lgp"), []);
        Ff7Installation original = Ff7Installation.Discover(work.FullName, "en");
        using SeventhHeavenMount mount = new();
        ModPackage writer = Writer(SeventhHeavenMarker.OpeningSoundtrack);
        Assert.Same(original, mount.Apply(original, new(0, [writer with { Status = ModEffectiveStatus.Disabled }], [])));
        Assert.Throws<InvalidDataException>(() => mount.Apply(original, new(1, [writer], [])));
        File.WriteAllBytes(Path.Combine(work.FullName, "ff7_en.exe"), [0]);
        Ff7Installation altered = Ff7Installation.Discover(work.FullName, "en");
        Assert.Throws<InvalidDataException>(() => mount.Apply(altered, new(2, [writer], [])));
    }

    [Theory]
    [InlineData(SeventhHeavenMarker.OpeningSoundtrack, 0x914B20)]
    [InlineData(SeventhHeavenMarker.Hardcore, 0x914B1E)]
    [InlineData(SeventhHeavenMarker.NewThreat, 0x914B1A)]
    public void MountResolvesAllActiveWritersBeforeSelectingTheFirstResource(SeventhHeavenMarker marker, int address)
    {
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(game), "Select an installed FFVII game.");
        string mods = Path.Combine(work.FullName, "Mods");
        string path = Path.Combine(Directory.CreateDirectory(Path.Combine(mods, "SeventhHeaven")).FullName, "consumer.iro");
        string manifest = $"""
            <ModInfo>
              <Conditional Folder="on"><RuntimeVar Var="Byte:0x{address:X}" Values="01"/></Conditional>
              <Conditional Folder="off"><Not><RuntimeVar Var="Byte:0x{address:X}" Values="01"/></Not></Conditional>
              <Conditional Folder="field"><And><RuntimeVar Var="Byte:0x{address:X}" Values="1"/><RuntimeVar Var="FieldID" Values="507"/></And></Conditional>
            </ModInfo>
            """;
        JunctionImporterTests.WriteArchive(path, 0x10002, ("mod.xml", 0, Encoding.UTF8.GetBytes(manifest)), ("on/kernel/kernel2.bin", 0, [1]), ("off/kernel/kernel2.bin", 0, [2]), ("field/music_ogg/chu.ogg", 0, [3]));
        using ModRuntime runtime = new(work.FullName, watch: false, modsDirectory: mods);
        using SeventhHeavenMount mount = new();
        ModCatalogSnapshot catalog = runtime.ReadSeventhHeaven();
        ModPackage consumer = Assert.Single(catalog.Packages);
        ModPackage writer = Writer(marker);
        Ff7Installation original = Ff7Installation.Discover(game!, "en");
        Ff7Installation enabled = mount.Apply(original, new(1, [consumer, writer], catalog.Files));
        Ff7Installation disabled = mount.Apply(original, new(2, [writer with { Status = ModEffectiveStatus.Disabled }, consumer], catalog.Files));
        Ff7Installation otherGame = mount.Apply(original, new(3, [writer with { Format = ModFormat.Junction }, consumer], catalog.Files));
        Assert.Equal(2, ReadKernel(disabled));
        Assert.Equal(2, ReadKernel(otherGame));
        Assert.Equal(1, ReadKernel(enabled));
        Assert.Equal(0, enabled.ReadOriginalModMarker((uint)address));
        Ff7ResourceContext field = new(507, 0, 0, 0, 0, 0);
        Assert.Equal(3, File.ReadAllBytes(Ff7MusicResources.ResolvePath(enabled.ForContext(field), "chu")).Single());
        Assert.Equal(Ff7MusicResources.ResolvePath(original, "chu"), Ff7MusicResources.ResolvePath(disabled.ForContext(field), "chu"));

        static byte ReadKernel(Ff7Installation installation) => File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel2).Path).Single();
    }

    [Fact]
    public void ReviewedBytesAreNeverExposedAsResourcesAndOneExtraByteRequiresReview()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF7_MARKER_MOD");
        Assert.SkipUnless(File.Exists(path), "Select a FFVII IRO containing a reviewed compatibility marker.");
        JunctionModPackage package = SeventhHeavenModImporter.Open(path!);
        SeventhHeavenMarker marker = Assert.Single(package.Manifest.SeventhHeavenMarkers);
        Assert.DoesNotContain(package.Files, file => JunctionModImporter.IsExecutableContent(file.SourcePath));
        JunctionReplacement payload = Assert.Single(JunctionModImporter.ReadSource(path!).Files, file => JunctionModImporter.IsExecutableContent(file.SourcePath));
        using Stream input = payload.OpenRead();
        using MemoryStream data = new();
        input.CopyTo(data);
        string folder = Directory.CreateDirectory(Path.Combine(work.FullName, "option", "hext")).FullName;
        string file = Path.Combine(folder, "marker.txt");
        File.WriteAllBytes(file, data.ToArray());
        File.WriteAllText(Path.Combine(work.FullName, "mod.xml"), """
            <ModInfo>
              <ConfigOption><ID>Use</ID><Type>Bool</Type><Default>0</Default></ConfigOption>
              <ModFolder Folder="option" ActiveWhen="Use = 1"/>
            </ModInfo>
            """);
        Assert.Empty(SeventhHeavenModImporter.Open(work.FullName).Manifest.SeventhHeavenMarkers);
        Assert.Equal(marker, Assert.Single(SeventhHeavenModImporter.Open(work.FullName, new Dictionary<string, int> { ["Use"] = 1 }).Manifest.SeventhHeavenMarkers));
        File.AppendAllText(file, " ");
        Assert.Throws<NotSupportedException>(() => SeventhHeavenModImporter.Open(work.FullName));
    }

    private ModPackage Writer(SeventhHeavenMarker marker)
    {
        return new("writer", "Writer", ModFormat.SeventhHeaven, true, true, ModEffectiveStatus.Active, work.FullName)
        {
            JunctionMetadata = new() { SeventhHeavenMarkers = [marker] }
        };
    }

    public void Dispose()
    {
        work.Delete(recursive: true);
    }
}
