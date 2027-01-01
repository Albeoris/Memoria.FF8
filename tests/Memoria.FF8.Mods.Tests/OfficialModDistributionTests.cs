using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods.Tests;

public sealed class OfficialModDistributionTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "official-mod-tests-" + Guid.NewGuid().ToString("N"));
    private string Mods => Path.Combine(root, "Mods");
    private ModPackageInstaller Installer(string profile = "Classic/fr/fixture") => new(ModPackageInstaller.StateDirectoryFor(Mods), Mods, profile, junctionSupported: false);
    private static string Range => $"[{EngineBuildMetadata.CompatibilityVersion},)";
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("Classic", "fr")]
    [InlineData("Remastered", "en")]
    [InlineData("Remastered", "ja")]
    public async Task Ff8ArtworkInstallsAndLoadsAcrossDeclaredEditionsAndLanguages(string edition, string language)
    {
        OfficialModTarget target = new("FFVIII", ["Classic"], ["en"]);
        OfficialModComponent component = new("fixture", "Memoria", "Memoria/fixture", "fixture", "Fixture", "Test artwork", "Items", "memoria-native", "download", true, target, null);
        var (archive, entry) = Package("1.0.0", component: component);
        string profile = $"{edition}/{language}/fixture";
        Assert.True(new ModCatalogScope(ModCatalogGame.Ff8, profile).Includes(entry));
        Assert.False(OfficialModCatalog.TargetMatches(component, ModLibraryProfile.Ff9Edition, language));
        ModPackageInstaller installer = Installer(profile);
        Assert.Null(installer.CompatibilityError(entry));
        ModPackageInstallPlan plan = await installer.InspectAsync(archive, entry, Token);
        await installer.RequestInstallAsync(plan, true, Token);
        Assert.True(Assert.Single(installer.RecoverAndApply()).Installed);
        using ModRuntime runtime = new(root, watch: false, modsDirectory: Mods, edition: edition, language: language);
        Assert.True(runtime.PreparePending(force: true));
        Assert.True(runtime.CommitPending());
        Assert.Contains(runtime.Catalog.Packages, package => package.Id == plan.PackageId && package.Status == ModEffectiveStatus.Active);
        Assert.True(Assert.Single(installer.CompleteStartupApplications([plan.PackageId])).Installed);
    }

    [Fact]
    public void Ff7TranslationUsesTheFf7LibraryWithBothHostEditions()
    {
        OfficialModTarget target = new("FFVIII", ["Classic", "Remastered"], ["*"]);
        OfficialModComponent component = new("translation", "Memoria", "Memoria/translation", "translation", "Translation", "Example", "FFVII", "memoria-native", "download", true, target, null) { RequiresExplicitEnable = true };
        Assert.True(new ModCatalogScope(ModCatalogGame.Ff7, "Classic/en").Includes(component));
        Assert.True(new ModCatalogScope(ModCatalogGame.CrossWorld, "Remastered/fr").Includes(component));
        Assert.False(new ModCatalogScope(ModCatalogGame.Ff8, "Classic/en").Includes(component));
        Assert.True(OfficialModCatalog.TargetMatches(target, "Classic", "en"));
        Assert.True(OfficialModCatalog.TargetMatches(target, "Remastered", "fr"));
    }

    [Fact]
    public void StandaloneFf7RecognizesSharedEnemyIntegrationWithoutAcceptingFf8Components()
    {
        OfficialModComponent integration = Assert.Single(OfficialModCatalog.SeedComponents, component => component.RuntimePackageId == ModRuntime.Ff7EnemyIntegrationPackageId);
        ModCatalogScope scope = new(ModCatalogGame.Ff7, "FFVII/ja/fixture");
        Assert.True(scope.Includes(integration));
        Assert.True(OfficialModCatalog.TargetMatches(integration with { Category = "Memoria" }, ModLibraryProfile.Ff7Edition, "ja"));
        Assert.True(OfficialModCatalog.TargetMatches(integration, "Classic", "en"));
        Assert.False(OfficialModCatalog.TargetMatches(integration, "Remastered", "en"));
        Assert.False(scope.Includes(OfficialModCatalog.GirlNextDoor));
        Assert.False(OfficialModCatalog.TargetMatches(OfficialModCatalog.GirlNextDoor, ModLibraryProfile.Ff7Edition, "en"));
    }

    [Fact]
    public async Task StandaloneFf7HonorsTheOfficialPackageLanguageThroughInstallationAndDiscovery()
    {
        OfficialModTarget target = new("FFVIII", ["Classic"], ["fr"]);
        OfficialModComponent component = new("fixture-seven", "Memoria", "Memoria/fixture-seven", "fixture-seven", "Seven", "Enemy adjustments", "FFVII", "memoria-native", "download", true, target, null);
        var (archive, entry) = Package("1.0.0", component: component);
        ModPackageInstaller installer = Installer("FFVII/fr/fixture");
        ModPackageInstaller otherLanguage = Installer("FFVII/en/fixture");
        Assert.True(new ModCatalogScope(ModCatalogGame.Ff7, "FFVII/fr/fixture").Includes(entry));
        Assert.False(new ModCatalogScope(ModCatalogGame.Ff7, "FFVII/en/fixture").Includes(entry));
        await Assert.ThrowsAsync<NotSupportedException>(() => otherLanguage.InspectAsync(archive, entry, Token));
        var (otherArchive, otherEntry) = Package("1.0.1");
        await Assert.ThrowsAsync<NotSupportedException>(() => installer.InspectAsync(otherArchive, otherEntry, Token));

        ModPackageInstallPlan plan = await installer.InspectAsync(archive, entry, Token);
        await installer.RequestInstallAsync(plan, cancellationToken: Token);
        Assert.Empty(otherLanguage.RecoverAndApply());
        Assert.True(Assert.Single(installer.RecoverAndApply()).Installed);
        Assert.True(Assert.Single(installer.CompleteStartupApplications([plan.PackageId])).Installed);
        using ModRuntime runtime = new(root, ModCompatibility.IsCompatibleWithFf7, watch: false, modsDirectory: Mods, edition: ModLibraryProfile.Ff7Edition, language: "fr");
        Assert.True(runtime.PreparePending(force: true));
        Assert.True(runtime.CommitPending());
        Assert.Equal(ModEffectiveStatus.Active, Assert.Single(runtime.InstalledPackages, package => package.Id == plan.PackageId).Status);
        using ModRuntime other = new(root, ModCompatibility.IsCompatibleWithFf7, watch: false, modsDirectory: Mods, edition: ModLibraryProfile.Ff7Edition, language: "en");
        Assert.True(other.PreparePending(force: true));
        Assert.True(other.CommitPending());
        Assert.Equal(ModEffectiveStatus.IncompatibleEdition, Assert.Single(other.InstalledPackages, package => package.Id == plan.PackageId).Status);
    }

    [Fact]
    public async Task OptInBattlePolicyInstallsDisabledAndRetainsExplicitEnableOnUpdate()
    {
        OfficialModTarget target = new("FFVIII", ["Classic"], ["*"]);
        OfficialModComponent component = new("fixture-tactics", "Memoria", "Memoria/fixture-tactics", "fixture-tactics", "Tactics fixture", "Test spell selection", "Memoria", "memoria-native", "download", true, target, null)
        {
            RequiresExplicitEnable = true
        };
        Dictionary<string, byte[]> files = new() { [AngelWingMods.PayloadPath] = Encoding.UTF8.GetBytes(AngelWingDocument) };
        (string archive, RemoteModEntry initial) = Package("1.0.0", extraFiles: files, component: component);
        OfficialModComponent catalogEntry = Assert.Single(OfficialModCatalog.Parse(Catalog(1, initial.Official!)).Components, candidate => candidate.Id == component.Id);
        Assert.True(catalogEntry.RequiresExplicitEnable);
        ModPackageInstaller installer = Installer();
        ModPackageInstallPlan plan = await installer.InspectAsync(archive, Entry(catalogEntry), Token);
        Assert.False((await installer.RequestInstallAsync(plan, enableOnAcceptance: true, cancellationToken: Token)).PendingEnable);
        Assert.True(Assert.Single(installer.RecoverAndApply()).Installed);
        Assert.True(Assert.Single(installer.CompleteStartupApplications([plan.PackageId])).Installed);
        using (ModRuntime runtime = new(root, watch: false, modsDirectory: Mods))
        {
            Assert.True(runtime.PreparePending(force: true));
            Assert.True(runtime.CommitPending());
            Assert.True(runtime.AutoEnableNewMods);
            Assert.Equal(ModEffectiveStatus.Disabled, Assert.Single(runtime.InstalledPackages, package => package.Id == plan.PackageId).Status);
            Assert.True(AngelWingMods.TryPrepare(runtime.Catalog, out AngelWingMods disabled, out _));
            Assert.Null(disabled.Policy);
            Assert.True(runtime.SetEnabled(plan.PackageId, true).Success);
            Assert.True(runtime.PreparePending(force: true));
            Assert.True(runtime.CommitPending());
            Assert.True(AngelWingMods.TryPrepare(runtime.Catalog, out AngelWingMods enabled, out _));
            Assert.Equal(plan.PackageId, enabled.PackageId);
            Assert.Equal(AngelWingElement.Wind, Assert.Single(enabled.Policy!.Elements));
            Assert.Equal(40, enabled.Policy.AllyMissingHpAbovePercent);
            Assert.Equal(1u << 6, enabled.Policy.BlockedBattleStatusMask);
            Assert.True(enabled.Policy.Sequences.Single(sequence => sequence.RequiredStatuses.Contains(NativeStatusId.Haste)).FillMissingUtility);
        }

        files[AngelWingMods.PayloadPath] = Encoding.UTF8.GetBytes(AngelWingDocument.Replace("\"allyMissingHpAbovePercent\": 40", "\"allyMissingHpAbovePercent\": 101", StringComparison.Ordinal));
        var (invalidArchive, invalid) = Package("1.1.0", extraFiles: files, component: component);
        InvalidDataException error = await Assert.ThrowsAsync<InvalidDataException>(() => installer.InspectAsync(invalidArchive, invalid, Token));
        Assert.Contains(AngelWingMods.PayloadPath, error.Message);
        Assert.Equal("1.0.0", installer.GetStatus(initial)!.Version);

        files[AngelWingMods.PayloadPath] = Encoding.UTF8.GetBytes(AngelWingDocument.Replace("\"allyMissingHpAbovePercent\": 40", "\"allyMissingHpAbovePercent\": 35", StringComparison.Ordinal));
        var (updateArchive, update) = Package("1.2.0", extraFiles: files, component: component);
        ModPackageInstallPlan updatePlan = await installer.InspectAsync(updateArchive, update, Token);
        await installer.RequestInstallAsync(updatePlan, cancellationToken: Token);
        Assert.True(Assert.Single(installer.RecoverAndApply()).Installed);
        using ModRuntime updated = new(root, watch: false, modsDirectory: Mods);
        Assert.True(updated.PreparePending(force: true));
        Assert.True(updated.CommitPending());
        Assert.Equal(ModEffectiveStatus.Active, Assert.Single(updated.InstalledPackages, package => package.Id == updatePlan.PackageId).Status);
        Assert.True(AngelWingMods.TryPrepare(updated.Catalog, out AngelWingMods refreshed, out _));
        Assert.Equal(35, refreshed.Policy!.AllyMissingHpAbovePercent);
        Assert.True(Assert.Single(installer.CompleteStartupApplications([updatePlan.PackageId])).Installed);
    }

    [Fact]
    public void AngelWingPolicyRejectsOverlappingOwnersAndKeepsPublishedGeneration()
    {
        void WritePackage(string id)
        {
            string package = Path.Combine(Mods, "Memoria", id);
            Directory.CreateDirectory(Path.Combine(package, "gameplay"));
            File.WriteAllText(Path.Combine(package, "mod.json"), JsonSerializer.Serialize(new { id, name = id, package = "Memoria", description = new { en = "Fixture." } }));
            File.WriteAllText(Path.Combine(package, AngelWingMods.PayloadPath), AngelWingDocument);
        }

        WritePackage("first");
        using ModRuntime runtime = new(root, watch: false, modsDirectory: Mods);
        Assert.True(runtime.PreparePending(force: true));
        Assert.True(runtime.CommitPending());
        ModCatalogSnapshot previous = runtime.Catalog;
        WritePackage("second");
        runtime.RequestRefresh();
        Assert.False(runtime.PreparePending(force: true));
        Assert.False(runtime.CommitPending());
        Assert.Same(previous, runtime.Catalog);
        Assert.Contains(runtime.Diagnostics, diagnostic => diagnostic.Code == "Memoria.ConflictingAngelWingRules" && diagnostic.Message.Contains("Memoria/first") && diagnostic.Message.Contains("Memoria/second"));
    }

    private const string AngelWingDocument = """
        {
          "schemaVersion": 1,
          "policy": {
            "sequences": [
              { "requiredStatuses": [], "slots": ["Attack"] },
              { "requiredStatuses": ["Haste"], "slots": ["AllyUtility", "Attack"], "fillMissingUtility": true }
            ],
            "elements": ["Wind"],
            "enemyStatusResistanceBelowPercent": 30,
            "allyMissingHpAbovePercent": 40,
            "preferDifferentEnemies": false,
            "blockedIncomingStatuses": ["Shell"]
          }
        }
        """;

    [Fact]
    public async Task StageEnableAndRollbackUseIndependentNativeReceiptAndKeepPreferences()
    {
        Directory.CreateDirectory(Mods);
        (string zip, RemoteModEntry initial) = Package("1.9.0");
        ModPackageInstaller installer = Installer();
        var plan = await installer.InspectAsync(zip, initial, Token);
        Assert.True((await installer.RequestInstallAsync(plan, false, Token)).RestartRequired);
        Assert.False(Directory.Exists(plan.Destination));
        Assert.True(Assert.Single(Installer("Classic/en/other-profile").RecoverAndApply()).Installed);
        Assert.True(Assert.Single(Installer().CompleteStartupApplications([plan.PackageId])).Installed);
        string playerIni = Path.Combine(plan.Destination, "mod.ini");
        Assert.False(File.Exists(playerIni));
        using (ModRuntime fresh = new(root, watch: false, modsDirectory: Mods))
        {
            Assert.True(fresh.PreparePending(force: true));
            Assert.True(fresh.CommitPending());
            Assert.True(Assert.Single(fresh.InstalledPackages).RequestedEnabled);
        }
        const string playerSettings = "enabled = 0\nkeep=example\n";
        File.WriteAllText(playerIni, playerSettings);

        string preferences = Path.Combine(Mods, "Memoria", "memoria-settings.json");
        File.WriteAllText(preferences, """{"components":{"fixture":false,"Other":false},"meltdown":{}}""");
        var (update, release) = Package("1.10.0");
        Assert.True(release.CompareVersion(initial.Version) > 0);
        ModPackageInstallPlan next = await installer.InspectAsync(update, release, Token);
        Assert.True((await installer.RequestInstallAsync(next, true, Token, enableOnAcceptance: true)).RestartRequired);
        Assert.True(Assert.Single(Installer().RecoverAndApply()).Installed);
        Assert.False(Assert.Single(Installer().CompleteStartupApplications([])).Installed);
        Assert.Equal("1.9.0", ModPackageInstaller.ReadOfficialInstallation(Mods, initial.Official!)!.Version);
        Assert.Contains("\"fixture\":false", File.ReadAllText(preferences));

        next = await installer.InspectAsync(update, release, Token);
        Assert.True((await installer.RequestInstallAsync(next, true, Token, enableOnAcceptance: true)).RestartRequired);
        Assert.True(Assert.Single(Installer().RecoverAndApply()).Installed);
        using ModRuntime runtime = new(root, watch: false, modsDirectory: Mods);
        Assert.True(runtime.PreparePending(force: true));
        Assert.True(runtime.CommitPending());
        Assert.True(Assert.Single(runtime.InstalledPackages).RequestedEnabled);
        Assert.True(Assert.Single(Installer().CompleteStartupApplications([next.PackageId])).Installed);
        Assert.Equal("1.10.0", ModPackageInstaller.ReadOfficialInstallation(Mods, release.Official!)!.Version);
        Assert.Contains("\"fixture\":true", File.ReadAllText(preferences));
        Assert.Contains("\"Other\":false", File.ReadAllText(preferences));
        Assert.Equal(playerSettings, File.ReadAllText(playerIni));

        var (_, incompatible) = Package("1.11.0", "[99.0.0,)");
        Assert.Contains("99.0.0", Installer().CompatibilityError(incompatible));
        Assert.Equal("1.10.0", Installer().GetStatus(incompatible)!.Version);
        Assert.Throws<InvalidDataException>(() => OfficialModCatalog.Parse(Catalog(1, Package("1.12.0", "[0.8.9,1.0.0)").Entry.Official!)));
    }

    [Fact]
    public async Task CatalogInstallsNewOfficialPackageWithAnActiveReaderAndRefreshesTheGame()
    {
        var (path, entry) = Package("1.0.0");
        byte[] archive = File.ReadAllBytes(path);
        byte[] catalog = Catalog(1, entry.Official!);
        using HttpClient client = new(new Response(request => new(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(request.RequestUri == OfficialModCatalog.Feed ? catalog : archive)
        }));
        using ModDirectoryResourceLease game = ModDirectoryResourceLease.Acquire(Mods, requestWriter: false);
        string preferences = Path.Combine(Mods, "Memoria", "memoria-settings.json");
        Directory.CreateDirectory(Path.GetDirectoryName(preferences)!);
        File.WriteAllText(preferences, """{"components":{"fixture":false,"other":false}}""");

        ModPackageInstaller installer = Installer();
        using ModRuntime launcher = new(root, watch: false, modsDirectory: Mods);
        using ModLibraryService library = new(Path.Combine(root, "library"), installer, launcher, "Classic/fr/fixture", false, client, officialCacheDirectory: Path.Combine(root, "catalog"), officialSupported: true, applyPendingChanges: _ =>
        {
            using ModDirectoryResourceLease publisher = ModDirectoryResourceLease.Acquire(Mods, requestWriter: true, retainStartupForReader: true);
            Assert.False(publisher.IsWriter);
            return Task.FromResult(installer.ApplyNewInstallations());
        });
        await WaitFor(() => library.View.Catalog.Entries.Any(item => item.Id == entry.Id));
        library.Queue(library.View.Catalog.Entries.Single(item => item.Id == entry.Id));
        await WaitFor(() => library.View.Jobs.Any(job => job.CanInstall));
        ModPackage package = await Task.Run(() =>
        {
            using ModRuntime runtime = new(root, modsDirectory: Mods);
            runtime.PreparePending(force: true);
            runtime.CommitPending();
            Assert.Empty(runtime.InstalledPackages);
            library.DownloadAndEnable(entry);
            Assert.True(SpinWait.SpinUntil(() =>
            {
                runtime.PreparePending();
                runtime.CommitPending();
                return runtime.Catalog.Packages.Any(package => package.Id == entry.Official!.RuntimePackageId && package.Status == ModEffectiveStatus.Active);
            }, TimeSpan.FromSeconds(5)), library.View.Error);

            ModPackage installed = Assert.Single(runtime.InstalledPackages);
            Assert.NotNull(installed.Official);
            using JsonDocument settings = JsonDocument.Parse(File.ReadAllText(preferences));
            Assert.False(settings.RootElement.GetProperty("components").GetProperty("other").GetBoolean());
            Toggle(false, ModEffectiveStatus.Disabled);
            Toggle(true, ModEffectiveStatus.Active);
            return installed;

            void Toggle(bool enabled, ModEffectiveStatus expected)
            {
                Assert.True(runtime.SetEnabled(installed.Id, enabled).Success);
                // A notification for the preference write can supersede an otherwise valid candidate.
                Assert.True(SpinWait.SpinUntil(() =>
                {
                    Assert.True(runtime.PreparePending(force: true));
                    if (runtime.CommitPending(out bool superseded))
                    {
                        return true;
                    }
                    Assert.True(superseded);
                    return false;
                }, TimeSpan.FromSeconds(5)));
                Assert.Equal(expected, Assert.Single(runtime.Catalog.Packages).Status);
                Assert.Equal(expected, Assert.Single(runtime.InstalledPackages).Status);
            }
        }, Token);
        await WaitFor(() => library.View.Jobs.Single().Phase == "Installed");

        var (upgradePath, upgrade) = Package("1.1.0");
        ModPackageInstallPlan next = await installer.InspectAsync(upgradePath, upgrade, Token);
        await installer.RequestInstallAsync(next, cancellationToken: Token);
        using (ModDirectoryResourceLease publisher = ModDirectoryResourceLease.Acquire(Mods, requestWriter: true, retainStartupForReader: true))
        {
            Assert.False(publisher.IsWriter);
            Assert.False(installer.ApplyNewInstallations());
        }
        Assert.True(installer.GetStatus(upgrade)!.RestartRequired);
        Assert.Equal("fixture 1.0.0", File.ReadAllText(Path.Combine(package.RootDirectory, "asset.txt")));
        await library.StopAsync();
    }

    [Fact]
    public async Task NativeUninstallRemovesOnlyManagedPayloadAndPreservesPreferences()
    {
        var (zip, entry) = Package("1.0.0");
        ModPackageInstaller installer = Installer();
        ModPackageInstallPlan plan = await installer.InspectAsync(zip, entry, Token);
        await installer.RequestInstallAsync(plan, cancellationToken: Token);
        installer.RecoverAndApply();
        installer.CompleteStartupApplications([plan.PackageId]);
        string preferences = Path.Combine(Mods, "Memoria", "memoria-settings.json");
        const string settings = "{\"components\":{\"fixture\":false,\"Other\":true}}";
        File.WriteAllText(preferences, settings);
        Assert.True(installer.GetStatus(entry)!.CanUninstall);
        installer.RequestUninstall(entry);
        Assert.True(Directory.Exists(plan.Destination));
        Assert.Null(Assert.Single(Installer("Classic/en/other-profile").RecoverAndApply()).Error);
        Assert.False(Directory.Exists(plan.Destination));
        Assert.Equal(settings, File.ReadAllText(preferences));
        Assert.Empty(ModPackageInstaller.ReadOfficialInventory(Mods));
        Assert.Null(installer.GetStatus(entry));
    }

    [Fact]
    public void NativeUninstallProtectsMigratedOriginals()
    {
        string directory = Path.GetFullPath(OfficialModCatalog.LegacyGirlNextDoorRuntimePackageId, Mods);
        Directory.CreateDirectory(directory);
        string artwork = Path.Combine(directory, "GirlNextDoor.png");
        File.WriteAllText(artwork, "retained original");
        Assert.True(ModPackageInstaller.RecordMigratedGirlNextDoor(Mods));
        OfficialModComponent component = OfficialModCatalog.GirlNextDoor;
        RemoteModEntry entry = new(OfficialModCatalog.SourceId, component.CatalogId, component.Name, "") { Official = component };
        ModPackageInstaller installer = Installer();
        Assert.False(installer.GetStatus(entry)!.CanUninstall);
        Assert.Throws<InvalidDataException>(() => installer.RequestUninstall(entry));
        Assert.Equal("retained original", File.ReadAllText(artwork));
    }

    [Fact]
    public async Task LegacyManagedFolderUpgradesWithoutDroppingItsSettings()
    {
        string directory = Path.GetFullPath(OfficialModCatalog.LegacyGirlNextDoorRuntimePackageId, Mods);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "GirlNextDoor.png"), "locally retained legacy artwork");
        const string previousIni = "enabled = 0\nkeep = value\n";
        File.WriteAllText(Path.Combine(directory, "mod.ini"), previousIni);
        Assert.True(ModPackageInstaller.RecordMigratedGirlNextDoor(Mods));
        string settings = Path.Combine(Mods, "Memoria", "memoria-settings.json");
        File.WriteAllText(settings, """{"components":{"Girl Next Door":false},"meltdown":{}}""");

        var (zip, entry) = Package("1.0.4", component: OfficialModCatalog.GirlNextDoor);
        ModPackageInstaller installer = Installer();
        var previous = installer.GetStatus(entry);
        Assert.True(previous is { Installed: true });
        ModPackageInstallPlan plan = await installer.InspectAsync(zip, entry, Token);
        Assert.Equal(directory, plan.Destination);
        Assert.Equal("Memoria/memoria-girl-next-door", plan.PackageId);
        Assert.True((await installer.RequestInstallAsync(plan, repair: true, cancellationToken: Token)).RestartRequired);
        Assert.True(Assert.Single(Installer().RecoverAndApply()).Installed);

        using ModRuntime runtime = new(root, watch: false, modsDirectory: Mods);
        Assert.True(runtime.PreparePending(force: true));
        Assert.True(runtime.CommitPending());
        ModPackage package = Assert.Single(runtime.InstalledPackages);
        Assert.Equal(plan.PackageId, package.Id);
        Assert.False(package.RequestedEnabled);
        Assert.True(Assert.Single(Installer().CompleteStartupApplications([plan.PackageId])).Installed);
        Assert.Equal(previous.InstallationId, installer.GetStatus(entry)?.InstallationId);
        Assert.Equal(previousIni, File.ReadAllText(Path.Combine(directory, "mod.ini")));
        Assert.Contains("\"Girl Next Door\":false", File.ReadAllText(settings));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NamespacedIdentityUpgradesPublishedDescriptorAndRetainsReceiptAndPreferences(bool legacyFolder)
    {
        if (legacyFolder)
        {
            string legacy = Path.GetFullPath(OfficialModCatalog.LegacyGirlNextDoorRuntimePackageId, Mods);
            Directory.CreateDirectory(legacy);
            File.WriteAllText(Path.Combine(legacy, "GirlNextDoor.png"), "retained artwork");
            Assert.True(ModPackageInstaller.RecordMigratedGirlNextDoor(Mods));
        }
        OfficialModComponent oldIdentity = OfficialModCatalog.GirlNextDoor with { Id = "girl-next-door", RuntimePackageId = "Memoria/girl-next-door", SettingsKey = "girl-next-door" };
        var (oldZip, oldEntry) = Package("1.0.3", component: oldIdentity);
        ModPackageInstaller installer = Installer();
        ModPackageInstallPlan original = await installer.InspectAsync(oldZip, oldEntry, Token);
        Assert.True((await installer.RequestInstallAsync(original, repair: legacyFolder, cancellationToken: Token)).RestartRequired);
        Assert.True(Assert.Single(Installer().RecoverAndApply()).Installed);
        Assert.True(Assert.Single(Installer().CompleteStartupApplications([original.PackageId])).Installed);
        string settings = Path.Combine(Mods, "Memoria", "memoria-settings.json");
        File.WriteAllText(settings, """{"components":{"girl-next-door":false,"Other":false},"meltdown":{}}""");
        File.WriteAllText(Path.Combine(original.Destination, "mod.ini"), "keep = player-value\n");

        var (zip, entry) = Package("1.0.4", component: OfficialModCatalog.GirlNextDoor);
        Assert.Equal(oldEntry.Id, entry.Id);
        Assert.Equal("1.0.3", Installer().GetStatus(entry)?.Version);
        ModPackageInstallPlan upgrade = await installer.InspectAsync(zip, entry, Token);
        Assert.Equal(original.Destination, upgrade.Destination);
        Assert.True((await installer.RequestInstallAsync(upgrade, repair: false, cancellationToken: Token)).RestartRequired);
        Assert.True(Assert.Single(Installer().RecoverAndApply()).Installed);
        using (ModRuntime runtime = new(root, watch: false, modsDirectory: Mods))
        {
            Assert.True(runtime.PreparePending(force: true));
            Assert.True(runtime.CommitPending());
            ModPackage installed = Assert.Single(runtime.InstalledPackages);
            Assert.Equal("Memoria/memoria-girl-next-door", installed.Id);
            Assert.False(installed.RequestedEnabled);
        }
        Assert.True(Assert.Single(Installer().CompleteStartupApplications([upgrade.PackageId])).Installed);
        Assert.Equal("1.0.4", Installer().GetStatus(entry)?.Version);
        Assert.Equal("memoria-girl-next-door", Assert.Single(ModPackageInstaller.ReadOfficialInventory(Mods)).Value.Official?.Id);
        Assert.Equal("keep = player-value\n", File.ReadAllText(Path.Combine(upgrade.Destination, "mod.ini")));
        Assert.Contains("\"Other\":false", File.ReadAllText(settings));
    }

    [Fact]
    public async Task CatalogIdentityCorrectionKeepsOneComponentAndAcceptsNewRelease()
    {
        string cache = Path.Combine(root, "cache");
        OfficialModComponent oldIdentity = OfficialModCatalog.GirlNextDoor with { Id = "girl-next-door", RuntimePackageId = "Memoria/girl-next-door", SettingsKey = "girl-next-door" };
        var (_, oldEntry) = Package("1.0.3", component: oldIdentity);
        using HttpClient old = new(new Response(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(Catalog(4, oldEntry.Official!)) }));
        OfficialCatalogSnapshot before = await OfficialModCatalog.RefreshAsync(cache, old, cancellationToken: Token);
        Assert.Null(before.Error);
        Assert.Equal("girl-next-door", Assert.Single(before.Components).Id);

        var (_, newEntry) = Package("1.0.4", component: OfficialModCatalog.GirlNextDoor);
        using HttpClient next = new(new Response(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(Catalog(5, newEntry.Official!)) }));
        OfficialCatalogSnapshot after = await OfficialModCatalog.RefreshAsync(cache, next, force: true, cancellationToken: Token, bypassDebounce: true);
        Assert.Null(after.Error);
        Assert.Equal("memoria-girl-next-door", Assert.Single(after.Components).Id);
        Assert.Equal(oldEntry.Id, newEntry.Id);
    }

    [Fact]
    public async Task CatalogCacheRejectsStaleOrInvalidRevisionsAndBootstrapsOffline()
    {
        string cache = Path.Combine(root, "cache");
        Assert.Contains(OfficialModCatalog.ReadCached(cache).Components, component => component.Id == "memoria-girl-next-door");
        var (_, entry) = Package("1.0.0");
        using HttpClient client = new(new Response(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(Catalog(2, entry.Official!)) }));
        OfficialCatalogSnapshot official = await OfficialModCatalog.RefreshAsync(cache, client, cancellationToken: Token);
        Assert.Equal(2, official.Revision);
        Assert.Null(official.Error);
        Assert.Contains(official.Components, component => component.Id == "fixture");
        using HttpClient old = new(new Response(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(Catalog(1, entry.Official!)) }));
        OfficialCatalogSnapshot rejected = await OfficialModCatalog.RefreshAsync(cache, old, force: true, cancellationToken: Token, bypassDebounce: true);
        Assert.Equal(2, rejected.Revision);
        Assert.NotNull(rejected.Error);
        Assert.Equal(2, OfficialModCatalog.ReadCached(cache).Revision);
    }

    [Fact]
    public async Task DownloadRequiresPublisherDigestAndStoresVerifiedArchiveAnonymously()
    {
        var (path, entry) = Package("1.10.0");
        byte[] archive = File.ReadAllBytes(path);
        using HttpClient client = new(new Response(request =>
        {
            Assert.Null(request.Headers.Authorization);
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(archive) };
        }));
        ModDownloadCoordinator downloads = new(Path.Combine(root, "downloads"), client);
        try
        {
            await downloads.InitializeAsync(Token);
            Guid valid = downloads.Enqueue(entry, "Classic/en");
            DownloadJobSnapshot verified = await Finish(downloads, valid);
            Assert.True(verified.Phase == ModDownloadPhase.ReadyToInstall, verified.Details);
            OfficialModComponent descriptor = entry.Official!;
            OfficialModRelease release = descriptor.Latest!;
            RemoteModEntry changedDigest = Entry(descriptor with { Latest = release with { Artifact = release.Artifact with { Sha256 = new('0', 64) } } });
            Guid invalid = downloads.Enqueue(changedDigest, "Classic/en");
            Assert.NotEqual(valid, invalid);
            DownloadJobSnapshot rejected = await Finish(downloads, invalid);
            Assert.Equal(ModDownloadPhase.Failed, rejected.Phase);
            Assert.Null(rejected.ArchivePath);
        }
        finally
        {
            await downloads.StopAsync();
        }
    }

    [Fact]
    public async Task DownloadCacheSurvivesSwitchingProfilesOnTheSamePhysicalRoot()
    {
        var (path, entry) = Package("1.0.0");
        byte[] archive = File.ReadAllBytes(path);
        byte[] catalog = Catalog(1, entry.Official!);
        int artifactRequests = 0;
        using HttpClient client = new(new Response(request =>
        {
            if (request.RequestUri == OfficialModCatalog.Feed)
            {
                return new(HttpStatusCode.OK) { Content = new ByteArrayContent(catalog) };
            }
            if (request.RequestUri == OfficialModCatalog.LanguageFeed)
            {
                return new(HttpStatusCode.NotFound);
            }
            Interlocked.Increment(ref artifactRequests);
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(archive) };
        }));
        using ModRuntime runtime = new(root, watch: false, modsDirectory: Mods);
        string cache = Path.Combine(root, "catalog");
        Guid id;
        using (ModLibraryService first = new(Path.Combine(root, "first"), Installer("Classic/fr/first"), runtime, "Classic/fr/first", false, client, officialCacheDirectory: cache, officialSupported: true))
        {
            await WaitFor(() => first.View.OfficialSupported && first.View.Catalog.Entries.Any(item => item.Id == entry.Id));
            first.Queue(first.View.Catalog.Entries.Single(item => item.Id == entry.Id));
            await WaitFor(() => first.View.Jobs.Any(job => job.CanInstall));
            id = Assert.Single(first.View.Jobs).Id;
        }

        string queueLock = Path.Combine(ModPackageInstaller.StateDirectoryFor(Mods), "official-downloads", "queue.lock");
        await WaitFor(() => QueueReleased(queueLock));
        using (ModLibraryService second = new(Path.Combine(root, "second"), Installer("Classic/en/second"), runtime, "Classic/en/second", false, client, officialCacheDirectory: cache, officialSupported: true))
        {
            await WaitFor(() => second.View.Jobs.Any(job => job.CanInstall));
            Assert.Equal(id, Assert.Single(second.View.Jobs).Id);
            Assert.Equal(1, artifactRequests);
            Assert.Empty(second.View.LanguageEntries);
        }
        await WaitFor(() => QueueReleased(queueLock));
    }

    private static bool QueueReleased(string path)
    {
        try
        {
            using FileStream file = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    private static async Task WaitFor(Func<bool> predicate)
    {
        for (int attempt = 0; attempt < 100; attempt++)
        {
            if (predicate())
            {
                return;
            }
            await Task.Delay(50, Token);
        }
        throw new TimeoutException("The mod library did not reach the expected state.");
    }

    [Fact]
    public async Task OfficialInstallerChecksItemOverridesBeforeStaging()
    {
        const string descriptor = "items/arbitrary.json";
        var (validPath, validEntry) = Package("1.1.0", extraFiles: new Dictionary<string, byte[]>
        {
            [descriptor] = """{"id":222,"use":{"action":"ShowImage","image":"/art/cover.png"}}"""u8.ToArray(),
            ["art/cover.png"] = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAIAAAADCAYAAAC56t6BAAAAFElEQVR4nGNgYGBgMEhY8B9EozIAR20GjgleNaUAAAAASUVORK5CYII=")
        });
        ModPackageInstaller installer = Installer();
        ModPackageInstallPlan valid = await installer.InspectAsync(validPath, validEntry, Token);
        await installer.DiscardAsync(valid, Token);

        var (missingPath, missingEntry) = Package("1.2.0", extraFiles: new Dictionary<string, byte[]>
        {
            [descriptor] = """{"id":222,"use":{"action":"ShowImage","image":"/art/cover.png"}}"""u8.ToArray()
        });
        await Assert.ThrowsAsync<InvalidDataException>(() => installer.InspectAsync(missingPath, missingEntry, Token));
        Assert.False(Directory.Exists(Mods));
    }

    [Fact]
    public async Task OfficialInstallerUsesTheSameStatusValidationAsDiscovery()
    {
        const string statusFile = "statuses/nested/arbitrary.json";
        var (validPath, validEntry) = Package("1.1.0", extraFiles: new Dictionary<string, byte[]>
        {
            [statusFile] = """{"id":"Poison","statModifiers":{"Strength":{"operation":"ReducePercent","value":20}}}"""u8.ToArray()
        });
        ModPackageInstaller installer = Installer();
        ModPackageInstallPlan valid = await installer.InspectAsync(validPath, validEntry, Token);
        await installer.DiscardAsync(valid, Token);

        var (invalidPath, invalidEntry) = Package("1.2.0", extraFiles: new Dictionary<string, byte[]>
        {
            [statusFile] = """{"id":"Poison","statModifiers":{"Strength":{"operation":"ReducePercent","value":200}}}"""u8.ToArray()
        });
        InvalidDataException error = await Assert.ThrowsAsync<InvalidDataException>(() => installer.InspectAsync(invalidPath, invalidEntry, Token));
        Assert.Contains("between 0 and 100", error.Message);
        Assert.False(Directory.Exists(Mods));
    }

    [Fact]
    public async Task OfficialInstallerValidatesGuardianForceRules()
    {
        const string range = "[0.8.15,)";
        var (validPath, validEntry) = Package("1.1.0", engineRange: range, extraFiles: new Dictionary<string, byte[]>
        {
            [GuardianForceRules.PayloadPath] = """{"schemaVersion":1,"abilities":[{"id":72,"apCost":200,"summonDamageLimit":"unlimited"}]}"""u8.ToArray()
        });
        ModPackageInstaller installer = Installer();
        Assert.NotNull(OfficialModCatalog.CompatibilityError(validEntry.Official!, "0.8.14", "Classic", "en"));
        Assert.Null(OfficialModCatalog.CompatibilityError(validEntry.Official!, "0.8.15", "Classic", "en"));
        ModPackageInstallPlan valid = await installer.InspectAsync(validPath, validEntry, Token);
        await installer.DiscardAsync(valid, Token);

        var (invalidPath, invalidEntry) = Package("1.2.0", extraFiles: new Dictionary<string, byte[]>
        {
            [GuardianForceRules.PayloadPath] = """{"schemaVersion":1,"abilities":[{"id":72,"apCost":256}]}"""u8.ToArray()
        });
        InvalidDataException error = await Assert.ThrowsAsync<InvalidDataException>(() => installer.InspectAsync(invalidPath, invalidEntry, Token));
        Assert.Contains(GuardianForceRules.PayloadPath, error.Message);
        Assert.Contains("apCost", error.Message);
        Assert.False(Directory.Exists(Mods));
    }

    [Fact]
    public async Task OfficialStatusPackageCanReplaceTheBundledDescriptorWithTheSameId()
    {
        const string id = "memoria-meltdown";
        const string packageId = "Memoria/memoria-meltdown";
        const string setting = "memoria-meltdown/Vit0/Vitality";
        const string relativePath = "statuses/vit0.json";
        string bundled = Path.Combine(root, "BundledMods", "Memoria", "Meltdown");
        Directory.CreateDirectory(Path.Combine(bundled, "statuses"));
        File.WriteAllText(Path.Combine(bundled, "mod.json"), """{"id":"memoria-meltdown","name":"Meltdown","package":"Memoria","description":{"en":"Bundled status rules."}}""");
        File.WriteAllText(Path.Combine(bundled, relativePath), """{"id":"Vit0","statModifiers":{"Vitality":{"operation":"ReducePercent","value":{"default":50}}}}""");

        OfficialModComponent component = new(id, "Memoria", packageId, id, "Meltdown", "Downloaded status rules.", "Battle", "memoria-native", "download", true, new("FFVIII", ["Classic"], ["*"]), null);
        var (path, entry) = Package("1.0.0", extraFiles: new Dictionary<string, byte[]>
        {
            [relativePath] = """{"id":"Vit0","statModifiers":{"Vitality":{"operation":"ReducePercent","value":{"default":55}}}}"""u8.ToArray()
        }, component: component);
        Assert.Equal(packageId, Assert.Single(OfficialModCatalog.Parse(Catalog(1, entry.Official!)).Components, candidate => candidate.Id == id).RuntimePackageId);
        ModPackageInstaller installer = Installer();
        ModPackageInstallPlan plan = await installer.InspectAsync(path, entry, Token);
        Assert.True((await installer.RequestInstallAsync(plan, false, Token)).RestartRequired);
        Assert.True(Assert.Single(installer.RecoverAndApply()).Installed);

        using ModRuntime runtime = new(root, watch: false, modsDirectory: Mods);
        Assert.True(runtime.PreparePending(force: true));
        Assert.True(runtime.CommitPending());
        ModPackage active = Assert.Single(runtime.Catalog.Packages);
        Assert.Equal(packageId, active.Id);
        Assert.Equal(id, active.Official?.Id);
        Assert.Equal(ModEffectiveStatus.Active, active.Status);
        Assert.Equal(55, Assert.Single(runtime.ReadBehaviorSettings(packageId), option => option.Parameter == setting).Value);
        Assert.True(Assert.Single(installer.CompleteStartupApplications([packageId])).Installed);
        Assert.DoesNotContain(runtime.Diagnostics, diagnostic => diagnostic.Code == "duplicate-package");
    }

    [Theory]
    [InlineData("mod.ini")]
    [InlineData("settings/MOD.INI")]
    public async Task OfficialPackageCannotSupplyPlayerSettings(string settingsPath)
    {
        var (path, entry) = Package("1.0.0", settingsPath: settingsPath);
        await Assert.ThrowsAsync<InvalidDataException>(() => Installer().InspectAsync(path, entry, Token));
        Assert.False(Directory.Exists(Mods));
    }

    [Fact]
    public async Task NativeInspectionRejectsModifiedArchiveAndUnownedDestination()
    {
        var (path, entry) = Package("1.0.0");
        ModPackageInstaller installer = Installer();
        ModPackageInstallPlan plan = await installer.InspectAsync(path, entry, Token);
        Directory.CreateDirectory(plan.Destination);
        File.WriteAllText(Path.Combine(plan.Destination, "local.txt"), "keep");
        await Assert.ThrowsAsync<InvalidDataException>(() => installer.RequestInstallAsync(plan, cancellationToken: Token));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(plan.Destination, "local.txt")));
        using (FileStream stream = new(path, FileMode.Append))
        {
            stream.WriteByte(1);
        }
        await Assert.ThrowsAsync<InvalidDataException>(() => installer.InspectAsync(path, entry, Token));
    }

    private static async Task<DownloadJobSnapshot> Finish(ModDownloadCoordinator downloads, Guid id)
    {
        for (int attempt = 0; attempt < 100; attempt++)
        {
            DownloadJobSnapshot job = downloads.Snapshot.Single(job => job.JobId == id);
            if (job.Phase is ModDownloadPhase.ReadyToInstall or ModDownloadPhase.Failed)
            {
                return job;
            }
            await Task.Delay(25, Token);
        }
        throw new TimeoutException("The download did not complete.");
    }

    private (string Path, RemoteModEntry Entry) Package(string version, string? engineRange = null, string? settingsPath = null, IReadOnlyDictionary<string, byte[]>? extraFiles = null, OfficialModComponent? component = null)
    {
        Directory.CreateDirectory(root);
        engineRange ??= Range;
        OfficialModTarget target = component?.Target ?? new("FFVIII", ["Classic"], ["*"]);
        byte[] payload = Encoding.UTF8.GetBytes("fixture " + version);
        byte[] ini = "enabled = 0\n"u8.ToArray();
        component ??= new("fixture", "Memoria", "Memoria/fixture", "fixture", "Fixture", "Test artwork", "Items", "memoria-native", "download", true, target, null);
        byte[] nativeDescriptor = JsonSerializer.SerializeToUtf8Bytes(new
        {
            id = component.Id,
            name = component.Name,
            package = component.GroupId,
            description = new { en = component.Description },
            requiresExplicitEnable = component.RequiresExplicitEnable
        });
        List<OfficialModFile> files = [new("asset.txt", payload.Length, Hash(payload), false), new("mod.json", nativeDescriptor.Length, Hash(nativeDescriptor), false)];
        if (settingsPath is not null)
        {
            files.Add(new(settingsPath, ini.Length, Hash(ini), false));
        }
        if (extraFiles is not null)
        {
            files.AddRange(extraFiles.Select(item => new OfficialModFile(item.Key, item.Value.Length, Hash(item.Value), false)));
        }
        var manifest = new
        {
            schemaVersion = 1,
            sourceId = OfficialModCatalog.SourceId,
            componentId = component.Id,
            runtimePackageId = component.RuntimePackageId,
            version,
            engineVersionRange = engineRange,
            target,
            files
        };
        byte[] metadata = JsonSerializer.SerializeToUtf8Bytes(manifest, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        string path = Path.Combine(root, version + ".zip");
        using (ZipArchive zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            Write(zip, "mod.manifest.json", metadata);
            Write(zip, "payload/asset.txt", payload);
            Write(zip, "payload/mod.json", nativeDescriptor);
            foreach ((string name, byte[] bytes) in extraFiles ?? new Dictionary<string, byte[]>())
            {
                Write(zip, "payload/" + name, bytes);
            }
            if (settingsPath is not null)
            {
                Write(zip, "payload/" + settingsPath, ini);
            }
        }
        OfficialModArtifact artifact = new("https://example.test/mod.zip", new FileInfo(path).Length, metadata.Length + files.Sum(file => file.Size), Hash(File.ReadAllBytes(path)));
        OfficialModComponent descriptor = component with { Latest = new(version, engineRange, component.Id + "-v" + version, "New", artifact) };
        return (path, Entry(descriptor));
    }

    private static RemoteModEntry Entry(OfficialModComponent descriptor) => new(OfficialModCatalog.SourceId, descriptor.CatalogId, descriptor.Name, descriptor.Latest!.Version)
    {
        Official = descriptor,
        Links = [descriptor.Latest.Artifact.Url]
    };

    private static byte[] Catalog(int revision, OfficialModComponent component)
    {
        return JsonSerializer.SerializeToUtf8Bytes(new { schemaVersion = 1, sourceId = OfficialModCatalog.SourceId, revision, publishedAt = DateTimeOffset.UnixEpoch, components = new[] { component } }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }

    private static void Write(ZipArchive zip, string path, byte[] bytes)
    {
        using Stream stream = zip.CreateEntry(path).Open();
        stream.Write(bytes);
    }

    private static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    private sealed class Response(Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(send(request));
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, true);
        }
    }
}
