using System.Buffers.Binary;
using System.Text;

namespace Memoria.FF8.Mods.Tests;

public sealed class SeventhHeavenPreviewVariantsTests : IDisposable
{
    private readonly DirectoryInfo work = Directory.CreateTempSubdirectory();
    private ModPreviewResourcesProfile Profile => new(work.FullName) { Ff7GameDirectory = work.FullName, Ff7ResourceLanguage = "en" };

    [Fact]
    public async Task VariantsCompareAgainstTheSameOriginalInManifestOrder()
    {
        using ModPreviewDocument preview = Open("""
            <Conditional Folder="Zone"><RuntimeVar Var="FieldID" Values="1..3"/></Conditional>
            <Conditional Folder="Alternate"><RuntimeVar Var="FieldID" Values="4..8"/></Conditional>
            <ModFolder Folder="Base"/>
            """, ("Base/char/aaaa.hrc", "Default"), ("Alternate/CHAR/AAAA.HRC", "Second"), ("Zone/char/aaaa.hrc", "First"));
        string[] sources = ["Zone/char/aaaa.hrc", "Alternate/CHAR/AAAA.HRC", "Base/char/aaaa.hrc"];
        Assert.Equal(sources, preview.Entries.Select(entry => entry.Id));
        ModPreviewTreeNode models = Assert.Single(preview.CreateComparisonTree(Profile).Branches);
        Assert.Equal(sources, Assert.Single(models.Children).Children.Select(leaf => leaf.Label));
        IReadOnlyList<ModFile> files = preview.PackageCatalog.FindAll(ModFormat.SeventhHeaven, "char/aaaa.hrc");
        Assert.Collection(files, file => Assert.NotNull(file.Ff7Condition), file => Assert.NotNull(file.Ff7Condition), file => Assert.Null(file.Ff7Condition));
        await Check(preview, preview.Entries[0], "First");
        await Check(preview, preview.Entries[1], "Second");
        await Check(preview, preview.Entries[2], "Default");
    }

    [Fact]
    public async Task VariantSourceCannotShadowAnUnambiguousGamePath()
    {
        using ModPreviewDocument preview = Open("""
            <Conditional Folder="Direct"><RuntimeVar Var="PPV" Values="12..15"/></Conditional>
            <ModFolder Folder="Base"/>
            """, ("Direct/char/aaaa.hrc", "Variant"), ("Base/char/aaaa.hrc", "Default"), ("Base/direct/char/aaaa.hrc", "Other"));
        Assert.Equal(3, preview.Entries.Select(entry => entry.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        await Check(preview, Assert.Single(preview.Entries, entry => entry.Id == "direct/char/aaaa.hrc"), "Other");
        await Check(preview, Assert.Single(preview.Entries, entry => entry.Id == "Base/char/aaaa.hrc"), "Default");
        await Check(preview, Assert.Single(preview.Entries, entry => entry.Name.StartsWith("Direct/", StringComparison.Ordinal)), "Variant");
    }

    private async Task Check(ModPreviewDocument preview, ModPreviewEntry entry, string expected)
    {
        ModPreviewComparison comparison = await preview.CompareAsync(entry, Profile, TestContext.Current.CancellationToken);
        Assert.StartsWith("Original · ", comparison.Before.Text, StringComparison.Ordinal);
        Assert.StartsWith(expected + " · ", comparison.After.Text, StringComparison.Ordinal);
    }

    private ModPreviewDocument Open(string folders, params (string Path, string Name)[] variants)
    {
        string field = Directory.CreateDirectory(Path.Combine(work.FullName, "data", "field")).FullName;
        File.WriteAllBytes(Path.Combine(field, "flevel.lgp"), []);
        byte[] original = Model("Original");
        byte[] archive = new byte[3669 + original.Length];
        "SQUARESOFT"u8.CopyTo(archive.AsSpan(2));
        archive[12] = 1;
        "aaaa.hrc"u8.CopyTo(archive.AsSpan(16));
        BinaryPrimitives.WriteInt32LittleEndian(archive.AsSpan(36), 3645);
        "aaaa.hrc"u8.CopyTo(archive.AsSpan(3645));
        BinaryPrimitives.WriteInt32LittleEndian(archive.AsSpan(3665), original.Length);
        original.CopyTo(archive, 3669);
        File.WriteAllBytes(Path.Combine(field, "char.lgp"), archive);

        string path = Path.Combine(work.FullName, "Models.iro");
        string manifest = $"<ModInfo>{folders}</ModInfo>";
        JunctionImporterTests.WriteArchive(path, 0x10002, [("mod.xml", 0, Encoding.UTF8.GetBytes(manifest)), .. variants.Select(variant => (variant.Path, 0, Model(variant.Name)))]);
        ModPackage package = new("SeventhHeaven/Models", "Models", ModFormat.SeventhHeaven, true, true, ModEffectiveStatus.Active, path);
        return ModPreviewDocument.Open(package, TestContext.Current.CancellationToken);
    }

    private static byte[] Model(string name) => Encoding.ASCII.GetBytes($":HEADER_BLOCK 2\n:SKELETON {name}\n:BONES 1\nspine\nroot\n1\n0\n");

    public void Dispose()
    {
        work.Delete(true);
    }
}
