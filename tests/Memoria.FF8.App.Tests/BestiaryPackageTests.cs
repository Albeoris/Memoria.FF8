using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;

namespace Memoria.FF8.App.Tests;

/// <summary>The rules shipped in the bundled Bestiary package, copied next to the tests by the project file.</summary>
internal static class BestiaryTestRules
{
    internal static readonly string PackageDirectory = Path.Combine(AppContext.BaseDirectory, "BundledMods", "Memoria", "Bestiary");

    internal static BestiaryRules Bundled { get; } = BestiaryRules.Parse(File.ReadAllBytes(Path.Combine(PackageDirectory, "bestiary", "rules.json")));
}

[Trait("Category", "GameplayRegression")]
public sealed class BestiaryPackageTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "ff8-bestiary-package-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void TheBundledPackageIsOffByDefaultAndItsRulesApplyOnlyWhileItIsActive()
    {
        using ModRuntime runtime = CreateRuntime();
        ModPackage package = Assert.Single(runtime.Catalog.Packages);
        Assert.Equal(BestiaryRules.PackageId, package.Id);
        Assert.False(package.RequestedEnabled);
        Assert.Null(BestiaryRules.FromCatalog(runtime.Catalog));

        Assert.True(runtime.SetEnabled(BestiaryRules.PackageId, true).Success);
        Publish(runtime);
        BestiaryRules rules = BestiaryRules.FromCatalog(runtime.Catalog)!;
        Assert.Equal(BestiaryTestRules.Bundled.Regions.Select(region => region.Id), rules.Regions.Select(region => region.Id));
        Assert.Equal(4, rules.Regions.Single(region => region.Id == "ultimecia-castle").UnlockDisc);
        Assert.Contains(121, rules.NotDevourable);

        Assert.True(runtime.SetEnabled(BestiaryRules.PackageId, false).Success);
        Publish(runtime);
        Assert.Null(BestiaryRules.FromCatalog(runtime.Catalog));
    }

    [Fact]
    public void TheShippedDescriptorGivesThePackageTheIdTheGameLooksFor()
    {
        string descriptor = File.ReadAllText(Path.Combine(BestiaryTestRules.PackageDirectory, "mod.json"));
        Assert.Contains($"\"id\": \"{BestiaryRules.DescriptorId}\"", descriptor);
        Assert.Equal("Memoria/" + BestiaryRules.DescriptorId, BestiaryRules.PackageId);
    }

    [Fact]
    public void AnUnbundledLookalikeDoesNotTurnTheBestiaryOn()
    {
        ModPackage package = new(BestiaryRules.PackageId, "Bestiary", ModFormat.Memoria, true, true, ModEffectiveStatus.Active, string.Empty);
        Assert.Null(BestiaryRules.FromCatalog(new(1, [package], [])));
    }

    [Theory]
    [InlineData("""{ "schemaVersion": 2, "notDevourable": [], "regions": [] }""")]
    [InlineData("""{ "schemaVersion": 1, "notDevourable": [1000], "regions": [] }""")]
    [InlineData("""{ "schemaVersion": 1, "notDevourable": [], "regions": [{ "id": "all", "name": "All", "models": [1] }] }""")]
    [InlineData("""{ "schemaVersion": 1, "notDevourable": [], "regions": [{ "id": "Balamb", "name": "Balamb", "models": [1] }] }""")]
    [InlineData("""{ "schemaVersion": 1, "notDevourable": [], "regions": [{ "id": "a", "name": "A", "models": [1] }, { "id": "a", "name": "B", "models": [2] }] }""")]
    [InlineData("""{ "schemaVersion": 1, "notDevourable": [], "regions": [{ "id": "a", "name": "A", "models": [1, 1] }] }""")]
    [InlineData("""{ "schemaVersion": 1, "notDevourable": [], "regions": [{ "id": "a", "name": "A", "models": [] }] }""")]
    [InlineData("""{ "schemaVersion": 1, "notDevourable": [], "regions": [{ "id": "a", "name": "A", "models": [1], "unlockDisc": 5 }] }""")]
    [InlineData("""{ "schemaVersion": 1, "notDevourable": [], "regions": [{ "id": "a", "name": "A", "models": [1], "extra": true }] }""")]
    [InlineData("""{ "schemaVersion": 1, "regions": [] }""")]
    public void InvalidRulesAreRejected(string json)
    {
        Assert.ThrowsAny<Exception>(() => BestiaryRules.Parse(System.Text.Encoding.UTF8.GetBytes(json)));
    }

    [Fact]
    public void InvalidRulesKeepTheBestiaryOffInsteadOfBreakingTheMenu()
    {
        using ModRuntime runtime = CreateRuntime("""{ "schemaVersion": 1, "notDevourable": [], "regions": [{ "id": "a", "name": "A", "models": [] }] }""");
        Assert.True(runtime.SetEnabled(BestiaryRules.PackageId, true).Success);
        Publish(runtime);
        Assert.Null(BestiaryRules.FromCatalog(runtime.Catalog));
    }

    private ModRuntime CreateRuntime(string? rules = null)
    {
        string package = Path.Combine(root, "BundledMods", "Memoria", "Bestiary");
        Directory.CreateDirectory(Path.Combine(package, "bestiary"));
        // The shipped descriptor decides the package identity, so the test uses the real files.
        foreach (string name in new[] { "mod.ini", "mod.json", "README.md" })
        {
            File.Copy(Path.Combine(BestiaryTestRules.PackageDirectory, name), Path.Combine(package, name));
        }
        string source = Path.Combine(BestiaryTestRules.PackageDirectory, "bestiary", "rules.json");
        if (rules is null)
        {
            File.Copy(source, Path.Combine(package, "bestiary", "rules.json"));
        }
        else
        {
            File.WriteAllText(Path.Combine(package, "bestiary", "rules.json"), rules);
        }
        ModRuntime runtime = new(root, watch: false);
        Publish(runtime);
        return runtime;
    }

    private static void Publish(ModRuntime runtime)
    {
        Assert.True(runtime.PreparePending(force: true));
        Assert.True(runtime.CommitPending());
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, true);
        }
    }
}
