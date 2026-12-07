using System.Text;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Mods.Tests;

public sealed class DrawPointDocumentTests
{
    [Theory]
    [InlineData("missing", "all 256")]
    [InlineData("duplicate", "more than once")]
    [InlineData("outside", "outside")]
    [InlineData("world-changed", "differ")]
    public void CompleteDrawPointDecoderRejectsMissingDuplicateForeignAndChangedPhaseWrites(string mutation, string reason)
    {
        JunctionHextDocument document = Parse(mutation);

        Assert.Contains(reason, Assert.Throws<InvalidDataException>(() => DrawPointMods.DecodeReviewedDocument(document)).Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void GroupedDecoderRequiresTheExactDocumentContainingItsAnchor()
    {
        JunctionHextDocument first = Parse("world-changed");
        JunctionHextDocument second = Parse("world-changed", "Other/DrawData.hext", pointValue: 3);
        JunctionHextSection anchor = first.Sections.Single();
        ModPackage package = new("draw-fixture", "Draw Fixture", ModFormat.Junction, null, true, ModEffectiveStatus.Active, ".")
        {
            JunctionHextDocuments = [first, second]
        };
        CompatibilityDecode request = new(DrawPointMods.DocumentContract, "anchor") { DocumentSha256 = first.SourceDigest };
        Assert.Same(first, CompatibilityPackages.RequireReviewedDocument(request, anchor, package));
        Assert.Throws<InvalidDataException>(() => CompatibilityPackages.RequireReviewedDocument(request with { DocumentSha256 = second.SourceDigest }, anchor, package));

        JunctionHextDocument mixed = first with { Sections = [second.Sections.Single()] };
        Assert.Throws<InvalidDataException>(() => DrawPointMods.DecodeReviewedDocument(mixed));
    }

    [Fact]
    public void CompleteDrawPointDecoderKeepsUnusedZerosInTheSelectedTable()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR") ?? Environment.GetEnvironmentVariable("FF8_GAME_DIRECTORY");
        Assert.SkipUnless(Directory.Exists(directory), "The authenticated Classic English resources are required.");
        using IResourceSource source = GameDataSourceFactory.Open(directory!);
        ResourceService resources = new(source);
        byte[] phases = GameDataResources.ReadNativeMemory(resources).Read(0xC76770, 20);
        JunctionHextDocument sourceDocument = Parse("valid", pointValue: 0, worldSelectors: phases);

        (string path, byte[] payload) = DrawPointMods.DecodeReviewedDocument(sourceDocument);
        JsonElement rows = JsonSerializer.Deserialize<JsonElement>(payload).GetProperty("points");
        Assert.Equal(256, rows.GetArrayLength());
        Assert.All(rows.EnumerateArray(), point => Assert.Equal(0, point.GetProperty("magicId").GetInt32()));

        NativeModDescriptor descriptor = NativeModDescriptor.Read("""{"id":"point-fixture","name":"Point fixture","package":"Test","description":{"en":"Point fixture."}}"""u8.ToArray());
        ModPackage package = new("draw-fixture", "Draw Fixture", ModFormat.Junction, null, true, ModEffectiveStatus.Active, ".");
        ModFile mounted = new(package.Id, ModFormat.Memoria, path, 1, () => payload) { CompatibilityContract = DrawPointMods.DocumentContract, CompatibilityDescriptor = descriptor };
        Assert.True(DrawPointMods.TryPrepare(new(1, [package], [mounted]), out DrawPointMods edits, out _));
        Assert.True(edits.TryBuildResource(resources, 1, out EncodedResource? table, out _));
        using Stream data = table!.Content.OpenRead();
        byte[] records = new byte[256];
        data.ReadExactly(records);
        Assert.All(records, record => Assert.Equal((byte)0, record));
        Assert.Equal(-1, data.ReadByte());
    }

    private static JunctionHextDocument Parse(string mutation, string source = "Fixture/DrawData.hext", byte pointValue = 2, byte[]? worldSelectors = null)
    {
        StringBuilder text = new();
        for (int point = 0; point < (mutation == "missing" ? 255 : 256); point++)
        {
            text.Append(FormattableString.Invariant($"{0xB92328 + point:X6} = {pointValue:X2}\n"));
        }
        worldSelectors ??= new byte[20];
        for (int index = 0; index < worldSelectors.Length; index++)
        {
            text.Append(FormattableString.Invariant($"{0xC76770 + index:X6} = {worldSelectors[index]:X2}\n"));
        }
        if (mutation == "duplicate")
        {
            text.AppendLine("B92328 = 02");
        }
        if (mutation == "outside")
        {
            text.AppendLine("B92428 = 02");
        }
        using MemoryStream stream = new(Encoding.UTF8.GetBytes(text.ToString()));
        return JunctionHext.Read(stream, source);
    }
}
