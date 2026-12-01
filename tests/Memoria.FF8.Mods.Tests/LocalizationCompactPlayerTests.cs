using System.Text.Json;
using Memoria.FF8.Assets.Localization;
using Memoria.FF8.Mods.Localization;
using Memoria.FF8.Resources;
using Memoria.FF8.Resources.Localization;

namespace Memoria.FF8.Mods.Tests;

public sealed class LocalizationCompactPlayerTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "memoria-compact-player-" + Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData(GameDataEdition.Classic, "Classic text", "Classic only", "Native text", 40)]
    [InlineData(GameDataEdition.Remastered, "Shared text", "Native text", "Shared backup", 30)]
    public void FlatTargetsBindByKeyAndKeepNativeChoiceOperands(GameDataEdition edition, string main, string editionOnly, string suppressible, int fieldX)
    {
        const string fieldKey = "$en_bgroom_6_0000";
        WritePackage(
            ("Items", "items", """
                {
                  "$en_items_0000:classic": "Classic text",
                  "$en_items_0000": "Shared text",
                  "$en_items_0001:classic": "Classic only",
                  "$en_items_0002": "Shared backup",
                  "$en_items_0002:classic": "",
                  "$en_items_0003:classic": "Classic selection",
                  "$en_items_0003:remastered": "Remastered selection"
                }
                """),
            ("Fields", "bgroom_6", """
                {
                  "$en_bgroom_6_0000": "{X30Y50F2L3B2C255}Heading{Line}Prompt{Line}Yes{Line}No",
                  "$en_bgroom_6_0000:classic": "{X40Y50F2L3B2C255}Heading{Line}Prompt{Line}Yes{Line}No"
                }
                """));
        File.WriteAllText(Path.Combine(root, "Localization", "Items", "undeclared.json"), "not JSON");

        FieldCompatibilityContext call = new(new(0, 0, 0, 0, 9, 36), "ASK", [0, 0, 0, 1, 0, 255], 0, true, false, [], null);
        LocalizationSourceEntry field = new("Fields", "bgroom_6", fieldKey, "{F0L1B0C255}Yes{Line}No", "en", new Dictionary<string, string?> { ["Call Contexts"] = JsonSerializer.Serialize(new[] { call }) });
        var catalog = new LocalizationSourceCatalog([field, .. Enumerable.Range(0, 4).Select(index => new LocalizationSourceEntry("Items", "items", $"$en_items_{index:0000}", "Native text", "en", new Dictionary<string, string?>()))], [], []);
        ModPackage package = new("Memoria/test", "Test", ModFormat.Memoria, true, true, ModEffectiveStatus.Active, root) { HasLocalization = true };
        LocalizationProjectReadCache cache = new();
        LocalizationPreparation prepared = LocalizationRuntime.Prepare(new(1, [package], []), [package.Id], new("fixture", edition, [], "en"), TestContext.Current.CancellationToken, readCache: cache, nativeCatalog: () => throw new InvalidOperationException("Compact projects bind by key."), keyCatalog: () => catalog);
        using var inputs = prepared.InputRevision;

        Assert.Equal(main, prepared.Catalog.Resolve("$en_items_0000", "Native text"));
        Assert.Equal(editionOnly, prepared.Catalog.Resolve("$en_items_0001", "Native text"));
        Assert.Equal(suppressible, prepared.Catalog.Resolve("$en_items_0002", "Native text"));
        Assert.Equal(edition + " selection", prepared.Catalog.Resolve("$en_items_0003", "Native text"));
        LocalizationFieldText? translation = prepared.Catalog.ResolveField(fieldKey, 9, () => throw new InvalidOperationException("Compact projects bind to installed calls."), 0, 1, 0, 255);
        Assert.NotNull(translation);
        Assert.Equal(fieldX, translation.X);
        Assert.Equal(2, translation.FirstChoice);
        Assert.Equal(3, translation.LastChoice);
        Assert.Equal(2, translation.InitialChoice);
        Assert.Equal(255, translation.CancelChoice);
        Assert.Null(prepared.Catalog.ResolveField(fieldKey, 9, "", 0, 1, 1, 255));

        LocalizationProject parsed = LocalizationProjectIO.Read(root, cache: cache);
        Assert.Equal(2, cache.CacheHits);
        Assert.Equal(5, parsed.Entries.Count);
        Assert.False(parsed.Entries.Single(row => row.Key == "$en_items_0001").TargetPresent);
    }

    [Theory]
    [InlineData("""{"$en_items_0000":"A","$en_items_0000":"B"}""", "duplicate")]
    [InlineData("""{"$en_items_0000:classic":"A","$en_items_0000:classic":"B"}""", "duplicate")]
    [InlineData("""{"$en_items_0000:unknown":"A"}""", "edition suffix")]
    [InlineData("""{"$en_items_0000:Classic":"A"}""", "edition suffix")]
    [InlineData("""{"$en_other_0000:remastered":"A"}""", "Malformed canonical key")]
    [InlineData("""{"$en_items_0000":null}""", "must be a string")]
    [InlineData("""{"$en_items_0000":{"Target":"A"}}""", "must be a string")]
    [InlineData("""{"$en_items_0000":"\u0000"}""", "without NUL")]
    public void MalformedCompactPayloadsFailWithIdentity(string payload, string diagnostic)
    {
        WritePackage(("Items", "items", payload));

        InvalidDataException error = Assert.Throws<InvalidDataException>(() => LocalizationProjectIO.Read(root));
        Assert.Contains(diagnostic, error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("$en_", error.Message);
    }

    [Fact]
    public void CompactPayloadsAreReadOnlyInTheTranslationReviewWorkflow()
    {
        WritePackage(("Items", "items", """{"$en_items_0000":"A"}"""));
        CancellationToken cancellation = TestContext.Current.CancellationToken;

        InvalidDataException error = Assert.Throws<InvalidDataException>(() => LocalizationProjectIO.UpdateJsonTargets(root, project => project, cancellation));
        Assert.Contains("Edit compact player payloads directly.", error.Message);
        Assert.Equal("A", Assert.Single(LocalizationProjectIO.Read(root).Entries).Target);
    }

    private void WritePackage(params (string Category, string File, string Content)[] payloads)
    {
        LocalizationManifest manifest = new()
        {
            SchemaVersion = 3,
            PlayerExport = true,
            SourceEdition = "Remastered",
            TargetLanguage = "ru",
            MappingVersion = FieldCorrespondenceCatalog.Version,
            CompatibleVariants = ["Remastered:en", "Classic:en"],
            Layout = "split",
            Payloads = payloads.Select(payload => new LocalizationPayload { Category = payload.Category, File = payload.File, Path = $"Localization/{payload.Category}/{payload.File}.json" }).ToArray()
        };
        Directory.CreateDirectory(Path.Combine(root, "Localization"));
        File.WriteAllText(Path.Combine(root, LocalizationProjectIO.ManifestRelativePath), JsonSerializer.Serialize(manifest, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
        foreach (var (payload, declaration) in payloads.Zip(manifest.Payloads))
        {
            string path = Path.Combine(root, declaration.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, payload.Content);
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, true);
        }
    }
}
