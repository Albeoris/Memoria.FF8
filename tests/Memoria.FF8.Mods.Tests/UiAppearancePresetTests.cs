using System.Text.Json.Nodes;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Mods.Tests;

public sealed class UiAppearancePresetTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "memoria-ui-presets-" + Guid.NewGuid().ToString("N"));
    private const string IndependentDescriptor = """{"id":"seaside","name":"Seaside","package":"Styles","description":{"en":"Coastal menu colors."}}""";
    private const string IndependentDocument = """
        {"schemaVersion":1,"presets":[{"id":"verdigris","displayName":"Coast","windowColor":"#142b3a","focusColor":"#ffdeb0","texture":"Smooth","borderThickness":1,"comfortableRows":false,"navigationLeft":false}]}
        """;
    private const string IndependentRoot = "Mods/Memoria/Coastal Colors";
    private const string PresetDocument = "ui/appearance-presets.json";

    [Theory]
    [InlineData(GameDataEdition.Classic)]
    [InlineData(GameDataEdition.Remastered)]
    public void BundledAndIndependentPresetsFollowPackageEnablementAndKeepStableIds(GameDataEdition edition)
    {
        InstallBundled();
        Write(IndependentRoot, "mod.json", IndependentDescriptor);
        Write(IndependentRoot, PresetDocument, IndependentDocument);
        using ModRuntime runtime = new(root, format => ModCompatibility.IsCompatible(edition, format), prepare: _ => new(true, []), watch: false, edition: edition.ToString());
        Publish(runtime);

        Assert.All(runtime.Catalog.Packages, package => Assert.Equal(ModEffectiveStatus.Active, package.Status));
        Assert.Equal(2, runtime.Catalog.UiAppearancePresets.Count);
        Assert.Contains(new UiAppearancePreset("memoria-menu-finishes/verdigris", "Verdigris", "#204340", "#F1C067", "Brushed", 2, true, true), runtime.Catalog.UiAppearancePresets);
        Assert.Contains(new UiAppearancePreset("seaside/verdigris", "Coast", "#142b3a", "#ffdeb0", "Smooth", 1, false, false), runtime.Catalog.UiAppearancePresets);

        Assert.True(runtime.SetEnabled("Memoria/seaside", false).Success);
        Publish(runtime);
        Assert.Equal("memoria-menu-finishes/verdigris", Assert.Single(runtime.Catalog.UiAppearancePresets).Id);
        Directory.Move(Path.Combine(root, IndependentRoot), Path.Combine(root, "Mods/Memoria/Renamed"));
        runtime.RequestRefresh();
        Publish(runtime);
        Assert.True(runtime.SetEnabled("Memoria/seaside", true).Success);
        Publish(runtime);
        Assert.Contains(runtime.Catalog.UiAppearancePresets, preset => preset.Id == "seaside/verdigris");
    }

    [Theory]
    [InlineData("schemaVersion")]
    [InlineData("id")]
    [InlineData("duplicate id")]
    [InlineData("windowColor")]
    [InlineData("focusColor")]
    [InlineData("texture")]
    [InlineData("borderThickness")]
    [InlineData("comfortableRows")]
    [InlineData("navigationLeft")]
    [InlineData("unknown")]
    public void InvalidEditKeepsTheLastPublishedPresets(string field)
    {
        Write(IndependentRoot, "mod.json", IndependentDescriptor);
        Write(IndependentRoot, PresetDocument, IndependentDocument);
        using ModRuntime runtime = new(root, watch: false);
        Publish(runtime);
        ModCatalogSnapshot previous = runtime.Catalog;

        JsonNode document = JsonNode.Parse(IndependentDocument)!;
        JsonObject preset = document["presets"]![0]!.AsObject();
        switch (field)
        {
            case "schemaVersion":
                document[field] = 2;
                break;
            case "duplicate id":
                document["presets"]!.AsArray().Add(preset.DeepClone());
                break;
            case "borderThickness":
                preset[field] = 4;
                break;
            case "navigationLeft":
                preset.Remove(field);
                break;
            default:
                preset[field] = "invalid value";
                break;
        }
        Write(IndependentRoot, PresetDocument, document.ToJsonString());
        runtime.RequestRefresh();
        Assert.False(runtime.PreparePending(force: true));
        Assert.False(runtime.CommitPending());
        Assert.Same(previous, runtime.Catalog);
        Assert.Contains(runtime.Diagnostics, diagnostic => diagnostic is { Code: "Memoria.InvalidUiAppearancePreset", PackageId: "Memoria/seaside", RelativePath: PresetDocument });
    }

    private void InstallBundled()
    {
        string fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures/MenuFinishes");
        foreach (string file in Directory.GetFiles(fixture, "*", SearchOption.AllDirectories))
        {
            Write("BundledMods/Memoria/Menu Finishes", Path.GetRelativePath(fixture, file), File.ReadAllText(file));
        }
    }

    private void Write(string package, string relative, string content)
    {
        string path = Path.Combine(root, package, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private static void Publish(ModRuntime runtime)
    {
        Assert.True(runtime.PreparePending(force: true), string.Join(Environment.NewLine, runtime.Diagnostics));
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
