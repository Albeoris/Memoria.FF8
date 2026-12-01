using Albeoris.Games.FF8.Imaging;
using ImageMagick;
using Memoria.FF8.Mods;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class GameResourceHostTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "ff8-resource-host-" + Guid.NewGuid().ToString("N"));
    private static readonly Rgba32 BaseColor = new(24, 48, 72);

    [Fact]
    public void BundledExtendedRosterRequiresAnExplicitOptInAndPublishesTheToggle()
    {
        string bundled = Path.Combine("BundledMods", GameplayTuningPolicy.ExtendedRosterPackageId);
        string application = Path.Combine(root, "application");
        string package = Path.Combine(application, bundled);
        Directory.CreateDirectory(package);
        foreach (string file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, bundled)))
        {
            File.Copy(file, Path.Combine(package, Path.GetFileName(file)));
        }
        using GameResourceHost host = new(root, application, watch: false);
        string id = GameplayTuningPolicy.ExtendedRosterPackageId;
        Assert.True(host.Mods.AutoEnableNewMods);
        Assert.Equal(ModEffectiveStatus.Disabled, Assert.Single(host.Mods.Catalog.Packages).Status);
        Assert.False(host.GameplayPolicy.ExtendedRosterEnabled);

        Assert.True(host.Mods.SetEnabled(id, true).Success);
        Assert.True(host.Pump(true));
        Assert.Equal(ModEffectiveStatus.Active, Assert.Single(host.Mods.Catalog.Packages).Status);
        Assert.True(host.GameplayPolicy.ExtendedRosterEnabled);
        Assert.True(File.Exists(Path.Combine(application, "Mods", id, "mod.ini")));

        Assert.True(host.Mods.SetEnabled(id, false).Success);
        Assert.True(host.Pump(true));
        Assert.False(host.GameplayPolicy.ExtendedRosterEnabled);
    }

    [Fact]
    public void EncounterOnlyPublicationRetainsLastValidGenerationAndDisableClearsIt()
    {
        using GameResourceHost host = Host();
        int committed = 0;
        host.PrepareEncounterPublication = (mods, catalog, resources) => new(true, Commit: () => committed++);
        WriteText("Memoria/Encounter/mod.ini", "enabled=1\n");
        WriteText("Memoria/Encounter/gameplay/encounters/test.json", EncounterDocument);
        host.Mods.Refresh();
        Assert.True(host.Pump(true));
        Assert.Equal(ModEffectiveStatus.Active, Assert.Single(host.Mods.Catalog.Packages).Status);
        EncounterMods accepted = host.EncounterMods;
        long generation = host.Mods.Catalog.Generation;
        Assert.Single(accepted.Layers);
        Assert.Equal(1, committed);
        WriteText("Memoria/Encounter/gameplay/encounters/test.json", "{ incomplete");
        host.Mods.Refresh();
        Assert.False(host.Pump(true));
        Assert.Same(accepted, host.EncounterMods);
        Assert.Equal(generation, host.Mods.Catalog.Generation);
        Assert.Equal(1, committed);
        Assert.Contains(host.Mods.Diagnostics, diagnostic => diagnostic.Code == "Memoria.InvalidEncounterPatch");
        Assert.True(host.Mods.SetEnabled("Memoria/Encounter", false).Success);
        Assert.True(host.Pump(true));
        Assert.Empty(host.EncounterMods.Layers);
        Assert.Equal(2, committed);
    }

    [Fact]
    public void EncounterPayloadWithoutRuntimeProviderIsAnExplicitFailure()
    {
        using GameResourceHost host = Host();
        host.PrepareEncounterPublication = null;
        WriteText("Memoria/Encounter/mod.ini", "enabled=1\n");
        WriteText("Memoria/Encounter/gameplay/encounters/test.json", EncounterDocument);
        host.Mods.Refresh();
        Assert.False(host.Pump(true));
        Assert.Empty(host.EncounterMods.Layers);
        Assert.Contains(host.Mods.Diagnostics, diagnostic => diagnostic.Code == "Memoria.UnsupportedEncounterRuntime" && diagnostic.PackageId == "Memoria/Encounter");
        Assert.Contains("no valid prepared definition", Assert.Throws<InvalidDataException>(() => host.ApplyEncounterMods(new BattleDefinition { EncounterId = 136 }, new("Classic"))).Message);
    }

    private const string EncounterDocument = """
        {
          "schemaVersion": 1,
          "documentId": "fixture.encounter-edit",
          "encounter": "fixture.encounter",
          "atomic": true,
          "operations": [
            { "id": "hp", "kind": "SetActorProperty", "actor": "original", "property": "stats.maximumHpMultiplier", "expectedValue": 1.0, "value": 1.25 }
          ]
        }
        """;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InstalledGamePackagesTakePriorityOverApplicationCopies(bool explicitModsDirectory)
    {
        WriteImage("Demaster/installed/textures/world/dat/texl/texl_001_0.png", MagickColors.Red);
        string application = Path.Combine(root, "application");
        string mods = Path.Combine(application, explicitModsDirectory ? "Custom packs" : "Mods");
        Directory.CreateDirectory(Path.Combine(mods, "Demaster/installed"));
        Directory.CreateDirectory(Path.Combine(mods, "Demaster/portable"));
        using GameResourceHost host = new(root, application, watch: false, modsDirectory: explicitModsDirectory ? mods : null);
        Assert.Equal(new[] { Path.Combine(root, "Mods"), mods }, host.Mods.ModsDirectories);
        Assert.Equal(new[] { "Demaster/installed", "Demaster/portable" }, host.Mods.Catalog.Packages.Select(package => package.Id));
        Assert.Equal(new Rgba32(255, 0, 0), host.Resources.GetTexture(Context(host)).Value.Image[0, 0]);
        Assert.True(host.Mods.SetEnabled("Demaster/installed", false).Success);
        Assert.True(File.Exists(Path.Combine(root, "Mods/Demaster/installed/mod.ini")));
        Assert.False(File.Exists(Path.Combine(mods, "Demaster/installed/mod.ini")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ApplicationPackagesRemainAvailableWithoutAnInstalledModsDirectory(bool explicitModsDirectory)
    {
        WriteImage("Demaster/portable/textures/world/dat/texl/texl_001_0.png", MagickColors.Red);
        string mods = Path.Combine(root, "Mods");
        string customMods = Path.Combine(root, "Custom packs");
        if (explicitModsDirectory)
        {
            Directory.Move(mods, customMods);
        }
        using GameResourceHost host = new(Path.Combine(root, "empty-classic-game"), root, watch: false, modsDirectory: explicitModsDirectory ? customMods : null);
        Assert.Contains(explicitModsDirectory ? customMods : mods, host.Mods.ModsDirectories);
        Assert.Equal("Demaster/portable", Assert.Single(host.Mods.Catalog.Packages).Id);
        Assert.Equal(new Rgba32(255, 0, 0), host.Resources.GetTexture(Context(host)).Value.Image[0, 0]);
    }

    [Theory]
    [InlineData("menu/face_b00.tex", "textures/hires/face_b00.tex.png", 0)]
    [InlineData("menu/mag00.tex", "textures/mag00.tex.png", 0)]
    [InlineData("menu/mag10.tex", "textures/mag10.tex_en.png", 0)]
    [InlineData("menu/icon.tex", "textures/icon.tex/en/4.png", 4)]
    [InlineData("menu/icon.tex", "textures/hires/iconfl00.tex/en/4.png", 4)]
    public void InstalledDemasterPublishesRemasteredArtworkAndRemembersTheToggle(string owner, string path, int palette)
    {
        const string id = ModRuntime.InstalledDemasterPackageId;
        string game = Path.Combine(root, "game");
        string export = Path.Combine(game, "DEMASTER_EXP");
        string mods = Path.Combine(root, "Mods");
        WriteImageFile(Path.Combine(export, path), MagickColors.Red);
        WriteImageFile(Path.Combine(mods, "Demaster/pack", path), MagickColors.Blue);
        WriteText("Demaster/pack/mod.ini", "priority = -1\n");
        File.WriteAllText(Path.Combine(export, "mod.ini"), "enabled = 0\n");
        File.WriteAllText(Path.Combine(export, "ignored.dll"), "ignored");
        using (GameResourceHost classic = new(game, root, watch: false))
        {
            Assert.DoesNotContain(classic.Mods.InstalledPackages, package => package.Id == id);
        }

        File.WriteAllBytes(Path.Combine(game, "main.zzz"), new byte[4]);
        File.WriteAllBytes(Path.Combine(game, "other.zzz"), new byte[4]);
        using (GameResourceHost host = new(game, root, watch: false))
        {
            Assert.Equal(ModEffectiveStatus.Active, Assert.Single(host.Mods.View.Packages, view => view.Package.Id == id && view.CanToggle).Package.Status);
            Assert.Equal(path, Assert.Single(host.Mods.ReadInstalledFiles(ModFormat.Demaster), file => file.PackageId == id).RelativePath);
            PixelImage original = new(256, 256);
            original[0, 0] = BaseColor;
            TextureBuildContext context = new(new(new(owner), "atlas", palette), host.Resources.Source, 1, "native-artwork", 256, 256, () => original);
            var handle = host.Resources.GetTexture(context);
            Assert.Equal(new Rgba32(0, 0, 255), handle.Value.Image[0, 0]);

            Assert.True(host.Mods.SetEnabled("Demaster/pack", false).Success);
            Assert.True(SpinWait.SpinUntil(() => host.Pump(true), TimeSpan.FromSeconds(5)));
            Assert.Equal(new Rgba32(255, 0, 0), handle.Value.Image[0, 0]);

            Assert.True(host.Mods.SetEnabled(id, false).Success);
            Assert.True(SpinWait.SpinUntil(() => host.Pump(true), TimeSpan.FromSeconds(5)));
            Assert.Equal(BaseColor, handle.Value.Image[0, 0]);
        }

        Assert.Equal("enabled = 0\n", File.ReadAllText(Path.Combine(export, "mod.ini")));
        using GameResourceHost restarted = new(game, root, watch: false);
        Assert.Equal(ModEffectiveStatus.Disabled, Assert.Single(restarted.Mods.InstalledPackages, package => package.Id == id).Status);
        Assert.True(restarted.Mods.SetEnabled(id, true).Success);
        Assert.True(SpinWait.SpinUntil(() => restarted.Pump(true), TimeSpan.FromSeconds(5)));
        Assert.Equal(ModEffectiveStatus.Active, Assert.Single(restarted.Mods.Catalog.Packages, package => package.Id == id).Status);
    }

    [Fact]
    public void FirstInstallIsWatchedInTheGameDirectoryWhenBothLocationsAreEmpty()
    {
        string application = Path.Combine(root, "application");
        Directory.CreateDirectory(application);
        using GameResourceHost host = new(root, application);
        Assert.Equal(new[] { Path.Combine(root, "Mods"), Path.Combine(application, "Mods") }, host.Mods.ModsDirectories);
        Assert.Empty(host.Mods.Catalog.Packages);
        WriteImage("Demaster/first/textures/world/dat/texl/texl_001_0.png", MagickColors.Red);
        DateTime deadline = DateTime.UtcNow.AddSeconds(5);
        while (host.Mods.Catalog.Packages.Count == 0 && DateTime.UtcNow < deadline)
        {
            host.Pump();
            Thread.Sleep(20);
        }
        Assert.Equal("Demaster/first", Assert.Single(host.Mods.Catalog.Packages).Id);
        Assert.Equal(new Rgba32(255, 0, 0), host.Resources.GetTexture(Context(host)).Value.Image[0, 0]);
    }

    [Fact]
    public void InvalidLocalizationPayloadDoesNotPreventStartupWithHealthyMods()
    {
        WriteText("Memoria/Broken/Localization/localization.manifest.json", "{ invalid json");
        WriteImage("Demaster/high/textures/world/dat/texl/texl_001_0.png", MagickColors.Red);

        using GameResourceHost host = Host();

        Assert.Equal(ModEffectiveStatus.ReloadFailure, host.Mods.Catalog.Packages.Single(package => package.Id == "Memoria/Broken").Status);
        Assert.Equal(ModEffectiveStatus.Active, host.Mods.Catalog.Packages.Single(package => package.Id == "Demaster/high").Status);
        Assert.Contains(host.Mods.Diagnostics, diagnostic => diagnostic.Code == "localization-invalid" && diagnostic.PackageId == "Memoria/Broken");
        Assert.Equal(new Rgba32(255, 0, 0), host.Resources.GetTexture(Context(host)).Value.Image[0, 0]);
    }

    [Fact]
    public void DemasterThenTonberryThenBasePublishThroughTheSameStableHandle()
    {
        WriteImage("Demaster/high/textures/world/dat/texl/texl_001_0.png", MagickColors.Red);
        WriteTonberry();
        using GameResourceHost host = Host();
        TextureBuildContext context = Context(host);
        AssetHandle<TextureValue> handle = host.Resources.GetTexture(context);
        Assert.Equal(new Rgba32(255, 0, 0), handle.Value.Image[0, 0]);
        Assert.StartsWith("Demaster/high/", handle.Value.Provenance);
        long generation = host.Resources.Generation;
        Assert.True(host.Mods.SetEnabled("Demaster/high", false).Success);
        Assert.True(SpinWait.SpinUntil(() => host.Mods.PreparePending(force: true), TimeSpan.FromSeconds(5)));
        Assert.Equal(generation, host.Resources.Generation);
        Assert.StartsWith("Demaster/high/", handle.Value.Provenance);
        Assert.True(host.Mods.CommitPending());
        Assert.Equal(new Rgba32(0, 128, 0), handle.Value.Image[0, 0]);
        Assert.StartsWith("Tonberry/low/", handle.Value.Provenance);
        Assert.Same(handle, host.Resources.GetTexture(context));
        Assert.True(host.Mods.SetEnabled("Tonberry/low", false).Success);
        Assert.True(SpinWait.SpinUntil(() => host.Pump(true), TimeSpan.FromSeconds(5)));
        Assert.Equal(BaseColor, handle.Value.Image[0, 0]);
        Assert.Equal("classic", handle.Value.Provenance);
        Assert.Same(handle, host.Resources.GetTexture(context));
    }

    [Fact]
    public void InvalidResidentImageEditPublishesNativeFallbackUntilAValidRefresh()
    {
        WriteImage("Demaster/high/textures/world/dat/texl/texl_001_0.png", MagickColors.Red);
        using GameResourceHost host = Host();
        AssetHandle<TextureValue> handle = host.Resources.GetTexture(Context(host));
        ModCatalogSnapshot originalCatalog = host.Mods.Catalog;
        File.WriteAllText(Path.Combine(root, "Mods/Demaster/high/textures/world/dat/texl/texl_001_0.png"), "incomplete PNG");
        host.Mods.Refresh();
        Assert.True(SpinWait.SpinUntil(() => host.Pump(true), TimeSpan.FromSeconds(5)));
        Assert.NotSame(originalCatalog, host.Mods.Catalog);
        Assert.Equal(BaseColor, handle.Value.Image[0, 0]);
        Assert.Equal(ModEffectiveStatus.Active, Assert.Single(host.Mods.Catalog.Packages).Status);
        Assert.Contains(host.Mods.Diagnostics, diagnostic => diagnostic.Code == "resource-rejected" && diagnostic.PackageId == "Demaster/high" && diagnostic.RelativePath == "textures/world/dat/texl/texl_001_0.png");
        Assert.Equal(ModUpdateOutcome.PublishedWithWarnings, host.Mods.View.Outcome);
        Assert.False(host.Mods.IsReloadPending);
        WriteImage("Demaster/high/textures/world/dat/texl/texl_001_0.png", MagickColors.Blue);
        host.Mods.Refresh();
        Assert.True(SpinWait.SpinUntil(() => host.Pump(true), TimeSpan.FromSeconds(5)));
        Assert.Equal(new Rgba32(0, 0, 255), handle.Value.Image[0, 0]);
        Assert.DoesNotContain(host.Mods.Diagnostics, diagnostic => diagnostic.Code == "resource-rejected");
    }

    [Fact]
    public void InvalidUnresidentImageAtStartupDoesNotCrashFirstTextureAcquisition()
    {
        WriteImage("Demaster/broken/textures/world/dat/texl/texl_001_0.png", MagickColors.Red);
        string path = Path.Combine(root, "Mods/Demaster/broken/textures/world/dat/texl/texl_001_0.png");
        byte[] validBytes = File.ReadAllBytes(path);
        DateTime timestamp = File.GetLastWriteTimeUtc(path);
        File.WriteAllBytes(path, new byte[validBytes.Length]);
        File.SetLastWriteTimeUtc(path, timestamp);
        using GameResourceHost host = Host();
        AssetHandle<TextureValue>? handle = null;
        Exception? exception = Record.Exception(() => handle = host.Resources.GetTexture(Context(host)));
        Assert.Null(exception);
        Assert.NotNull(handle);
        Assert.Equal(BaseColor, handle.Value.Image[0, 0]);
        Assert.NotEmpty(host.Mods.Diagnostics);
        File.WriteAllBytes(path, validBytes);
        File.SetLastWriteTimeUtc(path, timestamp);
        host.Mods.Refresh();
        Assert.True(SpinWait.SpinUntil(() => host.Pump(true), TimeSpan.FromSeconds(5)));
        Assert.Equal(new Rgba32(255, 0, 0), handle.Value.Image[0, 0]);
    }

    [Fact]
    public void UnavailableDemasterLayoutDoesNotClaimPackageIsActive()
    {
        WriteImage("Demaster/unsupported/textures/battle.fs/hd_new/d0c000_0.png", MagickColors.Red);
        using GameResourceHost host = Host();
        ModPackage package = Assert.Single(host.Mods.Catalog.Packages);
        Assert.Equal(ModEffectiveStatus.NoUsableEntries, package.Status);
        Assert.Contains(host.Mods.Diagnostics, diagnostic => diagnostic.PackageId == package.Id);
    }

    [Fact]
    public void MalformedExistingTableKeepsPreviouslyPublishedTonberryTexture()
    {
        WriteTonberry();
        using GameResourceHost host = Host();
        AssetHandle<TextureValue> handle = host.Resources.GetTexture(Context(host));
        TextureValue original = handle.Value;
        ModCatalogSnapshot catalog = host.Mods.Catalog;
        WriteText("Tonberry/low/hashmap/test.csv", "unfinished CSV row");
        host.Mods.Refresh();
        Assert.False(host.Pump(true));
        Assert.Same(catalog, host.Mods.Catalog);
        Assert.Same(original, handle.Value);
        Assert.Contains(host.Mods.Diagnostics, diagnostic => diagnostic.Code == "Tonberry.MalformedRow");
    }

    [Fact]
    public void ResourceChangeNotificationObservesTheNewModCatalogAndTextureTogether()
    {
        WriteImage("Demaster/high/textures/world/dat/texl/texl_001_0.png", MagickColors.Red);
        using GameResourceHost host = Host();
        AssetHandle<TextureValue> handle = host.Resources.GetTexture(Context(host));
        long expectedCatalogGeneration = host.Mods.Catalog.Generation + 1;
        long observedCatalogGeneration = -1;
        Rgba32 observedColor = default;
        using IDisposable subscription = host.Resources.Subscribe(_ =>
        {
            observedCatalogGeneration = host.Mods.Catalog.Generation;
            observedColor = handle.Value.Image[0, 0];
        });
        Assert.True(host.Mods.SetEnabled("Demaster/high", false).Success);
        Assert.True(host.Pump(true));
        Assert.Equal(expectedCatalogGeneration, observedCatalogGeneration);
        Assert.Equal(BaseColor, observedColor);
    }

    [Fact]
    public void InvalidFirstUseImageWaitsForExplicitRefreshAndRecoversWithUnchangedFileMetadata()
    {
        WriteImage("Demaster/broken/textures/world/dat/texl/texl_001_0.png", MagickColors.Red);
        string path = Path.Combine(root, "Mods/Demaster/broken/textures/world/dat/texl/texl_001_0.png");
        byte[] validBytes = File.ReadAllBytes(path);
        DateTime timestamp = File.GetLastWriteTimeUtc(path);
        File.WriteAllBytes(path, new byte[validBytes.Length]);
        File.SetLastWriteTimeUtc(path, timestamp);
        using GameResourceHost host = Host();
        AssetHandle<TextureValue> handle = host.Resources.GetTexture(Context(host));
        Assert.Equal(BaseColor, handle.Value.Image[0, 0]);
        Assert.False(host.Mods.IsReloadPending);
        Assert.Equal(ModUpdateOutcome.PublishedWithWarnings, host.Mods.View.Outcome);
        File.WriteAllBytes(path, validBytes);
        File.SetLastWriteTimeUtc(path, timestamp);
        Assert.False(host.Pump());
        Assert.Equal(BaseColor, handle.Value.Image[0, 0]);
        host.Mods.Refresh();
        Assert.True(host.Pump(true), $"Pending: {host.Mods.IsReloadPending}. {string.Join(Environment.NewLine, host.Mods.Diagnostics)}");
        Assert.Equal(new Rgba32(255, 0, 0), handle.Value.Image[0, 0]);
        Assert.False(host.Mods.IsReloadPending);
        Assert.DoesNotContain(host.Mods.Diagnostics, diagnostic => diagnostic.Code == "resource-rejected");
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, true);
        }
    }

    private GameResourceHost Host()
    {
        return new(Path.Combine(root, "empty-classic-game"), root, watch: false);
    }

    private static TextureBuildContext Context(GameResourceHost host)
    {
        PixelImage pixels = new(256, 256, Enumerable.Repeat(BaseColor, 256 * 256).ToArray());
        return new(new(new("world/texl.obj"), "texl/0"), host.Resources.Source, 1, "classic-world-texl", 256, 256, () => pixels);
    }

    private void WriteTonberry()
    {
        PixelImage pixels = new(256, 256, Enumerable.Repeat(BaseColor, 256 * 256).ToArray());
        ulong primary = TonberrySignatures.Calculate(pixels).Primary;
        WriteText("Tonberry/low/hashmap/test.csv", $"example_13,{primary}\n");
        WriteImage("Tonberry/low/textures/ex/example/example_13.png", MagickColors.Green);
    }

    private void WriteText(string relative, string text)
    {
        string path = Path.Combine(root, "Mods", relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private void WriteImage(string relative, IMagickColor<byte> color)
    {
        WriteImageFile(Path.Combine(root, "Mods", relative), color);
    }

    private static void WriteImageFile(string path, IMagickColor<byte> color)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using MagickImage image = new(color, 256, 256);
        image.Write(path, MagickFormat.Png);
    }
}
