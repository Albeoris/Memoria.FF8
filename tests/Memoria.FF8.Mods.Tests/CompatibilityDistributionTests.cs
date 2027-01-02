using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods.Tests;

public sealed class CompatibilityDistributionTests : IDisposable
{
    private const string ParentPackageId = "Junction/fixture-parent";
    private const string AdapterId = "junction-fixture-adapter";
    private const string ArtifactUrl = "https://example.test/compatibility.zip";
    private const string ParentPatch = "# First fixture section\n400120 = AB\n# Second fixture section\n400140 = CD\n# Unreviewed fixture section\n400160 = EF\n";
    private const string DrawPatch = "# First fixture point\nB92332 = 9B\n# Second fixture point\nB92333 = 43\n";
    private const string ConflictNoticePatch = "# Dependent hook\n400120 = AB\n# First body\n400140 = A1 A2 A3\n# Second body\n400141 = B1 B2\n";
    private static readonly string AngelWingPatch = "# First weapon\nB76F8F = FE 02" + string.Concat(Enumerable.Repeat(" 00", 54)) +
        "\n# Second weapon\nB76FC7 = 00 04 FC" + string.Concat(Enumerable.Repeat(" 00", 53)) + "\n";
    private static readonly Guid ParentId = new("764bf4e6-34f0-477c-9a9f-a9165d6760fc");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly string root = Path.Combine(Path.GetTempPath(), "ff8-compatibility-" + Guid.NewGuid().ToString("N"));
    private string Mods => Path.Combine(root, "Mods");
    private string Index => Path.Combine(root, "Index");
    private string Compatibility => Path.Combine(Mods, "Compatibility", AdapterId);

    [Theory]
    [InlineData("Classic")]
    [InlineData("Remastered")]
    public async Task NormalLibraryAcquisitionHidesAdapterAndPublishesIndependentParentFeatures(string edition)
    {
        WriteParent();
        (CompatibilityRelease release, byte[] archive) = BuildArtifact("1.0.0");
        using FixtureServer server = new(IndexDocument(1, release), archive);
        using HttpClient client = new(server);
        using ModRuntime runtime = OpenRuntime(edition);
        Publish(runtime);
        Assert.Equal(CompatibilitySupport.Partial, Assert.Single(runtime.InstalledPackages).Compatibility!.Support);
        Assert.Empty(Rules(runtime).AbilityPointCosts);

        ModPackageInstaller installer = new(ModPackageInstaller.StateDirectoryFor(Mods), Mods, $"{edition}/en/fixture");
        await using (ModLibraryService library = new(Path.Combine(root, "Library"), installer, runtime, $"{edition}/en/fixture", true, client, officialCacheDirectory: Index, officialSupported: true))
        {
            string receipt = Path.Combine(Compatibility, release.Latest.Artifact.Sha256, "receipt.json");
            Assert.True(SpinWait.SpinUntil(() => File.Exists(receipt), TimeSpan.FromSeconds(15)), server.RequestLog + "\n" + runtime.View.Packages.Single().CompatibilityAcquisition);
            runtime.RequestRefresh();
            Publish(runtime);
            ModPackage package = Assert.Single(runtime.InstalledPackages);
            Assert.Equal(ParentPackageId, package.Id);
            Assert.Equal(ModEffectiveStatus.Active, package.Status);
            Assert.Equal("junction-fixture-adapter 1.0.0", package.Compatibility!.CompanionVersion);
            Assert.Equal(CompatibilitySupport.Partial, package.Compatibility.Support);
            Assert.DoesNotContain(library.View.Catalog.Entries, entry => entry.Official?.IsCompatibility == true);
            Assert.DoesNotContain(library.View.Jobs, job => job.Entry.Official?.IsCompatibility == true);
            Assert.Equal(27, Rules(runtime).AbilityPointCosts[72]);
            Assert.Equal(36, Rules(runtime).AbilityPointCosts[73]);

            Assert.True(runtime.SetBehaviorSetting(ParentPackageId, "compatibility", "first-feature", 0).Success);
            Publish(runtime);
            Assert.False(Rules(runtime).AbilityPointCosts.ContainsKey(72));
            Assert.Equal(36, Rules(runtime).AbilityPointCosts[73]);
            BehaviorModSetting unknown = Assert.Single(runtime.ReadBehaviorSettings(ParentPackageId), setting => setting.Label == "Unreviewed fixture section");
            Assert.Equal(0, unknown.Value);
            Assert.Contains("No verified", runtime.GetBehaviorSettingLockReason(ParentPackageId, unknown.Behavior, unknown.Parameter));
        }

        string parent = Path.Combine(Mods, "Junction", "fixture-parent");
        File.Move(Path.Combine(parent, "Content", "hext", "ff8", "en_nv", "fixture.hext"), Path.Combine(parent, "Content", "hext", "ff8", "en_nv", "renamed.txt"));
        using ModRuntime reopened = OpenRuntime(edition);
        Publish(reopened);
        Assert.Equal(0, Assert.Single(reopened.ReadBehaviorSettings(ParentPackageId), setting => setting.Parameter == "first-feature").Value);
        Assert.Equal(36, Rules(reopened).AbilityPointCosts[73]);
        Assert.True(reopened.SetEnabled(ParentPackageId, false).Success);
        Publish(reopened);
        Assert.Empty(Rules(reopened).AbilityPointCosts);
    }

    [Fact]
    public void SourceAttributionsFollowAllTheirManagedFeaturesAndKeepUnrelatedGaps()
    {
        string parent = Path.Combine(Mods, "Junction", "profile.iroj");
        Directory.CreateDirectory(Path.GetDirectoryName(parent)!);
        string details = $"""
            <ModInfo>
                <ID>{ParentId}</ID><Name>Profile fixture</Name><Version>2.13</Version>
                <LoadLibrary>Content\Fixture.dll</LoadLibrary>
                <FFNxConfig><ff8_fps_limiter>2</ff8_fps_limiter><use_external_sfx>true</use_external_sfx></FFNxConfig>
                <ModFolder Folder="Content"/>
            </ModInfo>
            """;
        const string extraPatch = "# Offset prelude\n+10\n# First unimplemented write\n401200 = 11\n# Second unimplemented write\n401201 = 22\n";
        JunctionImporterTests.WriteArchive(parent, 0x10002, ("mod.xml", 0, Encoding.UTF8.GetBytes(details)),
            ("Content/Fixture.dll", 0, [0x4d, 0x5a]), ("Content/example.bin", 0, [8]),
            ("Content/hext/ff8/en_nv/fixture.hext", 0, Encoding.UTF8.GetBytes(ParentPatch)),
            ("Content/hext/ff8/en_nv/gaps.hext", 0, Encoding.UTF8.GetBytes(extraPatch)));
        CompatibilityProfileAdmission admission = new(Digest(File.ReadAllBytes(parent)), []);
        CompatibilitySourceAttribution[] attributions =
        [
            new("LoadLibrary content/fixture.dll", ["first-feature", "second-feature"]),
            new("FFNx ff8_fps_limiter=2", ["first-feature"])
        ];
        (CompatibilityRelease release, byte[] archive) = BuildArtifact("1.0.0", admission: admission, sourceAttributions: attributions);
        Directory.CreateDirectory(Index);
        File.WriteAllBytes(Path.Combine(Index, "compatibility-v1.json"), IndexDocument(1, release));
        string archivePath = Path.Combine(root, "compatibility.zip");
        File.WriteAllBytes(archivePath, archive);
        ModPackageInstaller installer = new(ModPackageInstaller.StateDirectoryFor(Mods), Mods, "Classic/en/fixture");
        installer.InstallCompatibility(archivePath, release, CancellationToken.None);
        using ModRuntime runtime = OpenRuntime("Classic");
        Publish(runtime);

        ModPackage package = Assert.Single(runtime.InstalledPackages);
        Assert.Equal(ModEffectiveStatus.Active, package.Status);
        Assert.DoesNotContain(runtime.Catalog.Files, file => file.RelativePath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(package.Compatibility!.Features, HasAttributedSource);
        Assert.Contains(package.Compatibility.Features, entry => entry.Name["en"] == "FFNx use_external_sfx=true");
        CompatibilityFeatureState unsupported = Assert.Single(package.Compatibility.Features, entry => entry.Name["en"] == "gaps.hext");
        Assert.Equal(2, unsupported.Sources.Count);
        Assert.Equal(new[] { "First unimplemented write", "Second unimplemented write" }, unsupported.SourceHeadings);

        Assert.True(runtime.SetBehaviorSetting(package.Id, "compatibility", "second-feature", 0).Success);
        Publish(runtime);
        CompatibilityFeatureState inactive = Assert.Single(Assert.Single(runtime.InstalledPackages).Compatibility!.Features, HasAttributedSource);
        Assert.Contains("second-feature", inactive.UnavailableReason);
        Assert.StartsWith("LoadLibrary ", inactive.Name["en"], StringComparison.OrdinalIgnoreCase);

        static bool HasAttributedSource(CompatibilityFeatureState state) => state.Name["en"].StartsWith("LoadLibrary ", StringComparison.OrdinalIgnoreCase)
            || state.Name["en"] == "FFNx ff8_fps_limiter=2";
    }

    [Fact]
    public async Task ExactProfileCanAcquireWhileBlockedAndNeverMountsDeclaredLibraries()
    {
        Guid substituted = new("4622c469-cb18-475a-baae-a1ed4882812f");
        Guid mandatory = new("7f8ceb76-a746-42e5-ac2d-e4753b4c58cd");
        Guid forbidden = new("e3b24b16-9b38-42fd-8921-b8ecf031d1fd");
        string parent = Path.Combine(Mods, "Junction", "profile.iroj");
        Directory.CreateDirectory(Path.GetDirectoryName(parent)!);
        string details = $"""
            <ModInfo>
                <ID>{ParentId}</ID><Name>Profile fixture</Name><Version>2.13</Version>
                <LoadLibrary>Content\fixture.dll</LoadLibrary>
                <LoadLibrary>Content\Implemented.dll</LoadLibrary>
                <LoadLibrary>Optional\Hidden.dll</LoadLibrary>
                <FFNxConfig><ff8_fps_limiter>2</ff8_fps_limiter><use_external_sfx>true</use_external_sfx></FFNxConfig>
                <Compatibility><Require ModID="{substituted}" MinVersion="1.8"/><Require ModID="{mandatory}"/><Forbid ModID="{forbidden}"/></Compatibility>
                <ModFolder Folder="Content"/>
                <ModFolder Folder="Optional"><ActiveWhen><Mod>{forbidden}</Mod></ActiveWhen></ModFolder>
            </ModInfo>
            """;
        JunctionImporterTests.WriteArchive(parent, 0x10002, ("mod.xml", 0, Encoding.UTF8.GetBytes(details)),
            ("Content/fixture.dll", 0, [0x4d, 0x5a]), ("Content/Implemented.dll", 0, [1]), ("Optional/Hidden.dll", 0, [2]),
            ("Optional/Undeclared.dll", 0, [3]), ("Content/example.bin", 0, [8]), ("Content/hext/ff8/en_nv/fixture.hext", 0, Encoding.UTF8.GetBytes(ParentPatch)));
        Assert.Throws<NotSupportedException>(() => JunctionModImporter.Open(parent));
        CompatibilityProfileAdmission admission = new(Digest(File.ReadAllBytes(parent)), [substituted]);
        (CompatibilityRelease release, byte[] archive) = BuildArtifact("1.0.0", admission: admission);
        using FixtureServer server = new(IndexDocument(1, release), archive);
        using HttpClient client = new(server);
        bool rejectResources = false;
        using ModRuntime runtime = OpenRuntime("Classic", catalog => rejectResources && catalog.Files.Any(file => file.RelativePath == "example.bin")
            ? new(false, Diagnostics: [new("fixture-rejected-resource", "Fixture resource was rejected.", "Junction/profile.iroj", "example.bin")]) : ModPreparationResult.Accepted);
        ModPackageInstaller installer = new(ModPackageInstaller.StateDirectoryFor(Mods), Mods, "Classic/en/fixture");
        Publish(runtime);
        Assert.Equal(ModEffectiveStatus.JunctionCompatibilityBlocked, Assert.Single(runtime.InstalledPackages).Status);
        Assert.Contains("requires a verified compatibility adapter", Assert.Single(runtime.View.Packages).Problem);
        Assert.Empty(runtime.Catalog.Files);

        await using ModLibraryService library = new(Path.Combine(root, "Library"), installer, runtime, "Classic/en/fixture", true, client, officialCacheDirectory: Index, officialSupported: true);
        string receipt = Path.Combine(Compatibility, release.Latest.Artifact.Sha256, "receipt.json");
        Assert.True(SpinWait.SpinUntil(() => File.Exists(receipt), TimeSpan.FromSeconds(15)), server.RequestLog + "\n" + runtime.View.Packages.Single().CompatibilityAcquisition);
        runtime.RequestRefresh();
        Publish(runtime);
        Assert.Equal(ModEffectiveStatus.JunctionCompatibilityBlocked, Assert.Single(runtime.InstalledPackages).Status);
        Assert.Contains(runtime.Diagnostics, diagnostic => diagnostic.Code == "junction-dependency-missing" && diagnostic.Message.Contains(mandatory.ToString()));
        Assert.Empty(runtime.Catalog.Files);

        WriteDependency("mandatory", mandatory);
        rejectResources = true;
        runtime.RequestRefresh();
        Assert.False(runtime.PreparePending(force: true));
        Assert.False(runtime.CommitPending());
        Assert.Equal(ModEffectiveStatus.JunctionCompatibilityBlocked, Assert.Single(runtime.Catalog.Packages).Status);
        Assert.Empty(runtime.Catalog.Files);
        rejectResources = false;
        runtime.RequestRefresh();
        Publish(runtime);
        ModPackage admitted = Assert.Single(runtime.InstalledPackages, package => package.JunctionMetadata?.Id == ParentId);
        Assert.Equal(ModEffectiveStatus.Active, admitted.Status);
        Assert.Equal(CompatibilitySupport.Partial, admitted.Compatibility!.Support);
        Assert.Contains(admitted.Compatibility.Features, feature => feature.IsNotice && feature.Name["en"].Contains("fixture.dll"));
        Assert.DoesNotContain(admitted.Compatibility.Features, feature => feature.IsNotice && feature.Name["en"].Contains("Implemented.dll"));
        Assert.DoesNotContain(admitted.Compatibility.Features, feature => feature.Id == "second-feature" || feature.Name["en"].Contains("Hidden.dll"));
        Assert.False(Rules(runtime).AbilityPointCosts.ContainsKey(73));
        Assert.Contains(runtime.Catalog.Files, file => file.RelativePath == "example.bin");
        Assert.DoesNotContain(runtime.Catalog.Files, file => file.RelativePath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(27, Rules(runtime).AbilityPointCosts[72]);

        WriteDependency("forbidden", forbidden);
        runtime.RequestRefresh();
        Publish(runtime);
        Assert.Contains(runtime.Diagnostics, diagnostic => diagnostic.Code == "junction-package-conflict");
        Assert.Empty(Rules(runtime).AbilityPointCosts);
        Assert.True(runtime.SetEnabled("Junction/forbidden", false).Success);
        Publish(runtime);
        Assert.Equal(27, Rules(runtime).AbilityPointCosts[72]);

        WriteDependency("substituted", substituted);
        runtime.RequestRefresh();
        Publish(runtime);
        Assert.Contains(runtime.Diagnostics, diagnostic => diagnostic.Code == "junction-dependency-replacement-conflict");
        Assert.Empty(Rules(runtime).AbilityPointCosts);
        Assert.True(runtime.SetEnabled("Junction/substituted", false).Success);
        Publish(runtime);
        Assert.Equal(27, Rules(runtime).AbilityPointCosts[72]);

        using (ModRuntime remastered = OpenRuntime("Remastered"))
        {
            Publish(remastered);
            Assert.Equal(ModEffectiveStatus.IncompatibleEdition, Assert.Single(remastered.InstalledPackages, package => package.JunctionMetadata?.Id == ParentId).Status);
            Assert.Empty(remastered.Catalog.Files);
        }
        Assert.True(runtime.SetEnabled("Junction/profile.iroj", false).Success);
        Publish(runtime);
        Assert.Empty(Rules(runtime).AbilityPointCosts);
        Assert.True(runtime.SetEnabled("Junction/profile.iroj", true).Success);
        Publish(runtime);
        Assert.Equal(27, Rules(runtime).AbilityPointCosts[72]);

        using (FileStream changed = File.Open(parent, FileMode.Append))
        {
            changed.WriteByte(0);
        }
        runtime.RequestRefresh();
        Publish(runtime);
        Assert.Equal(ModEffectiveStatus.JunctionCompatibilityBlocked, Assert.Single(runtime.InstalledPackages, package => package.JunctionMetadata?.Id == ParentId).Status);
        Assert.Empty(Rules(runtime).AbilityPointCosts);

        void WriteDependency(string name, Guid id)
        {
            string directory = Path.Combine(Mods, "Junction", name);
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "mod.xml"), $"<ModInfo><ID>{id}</ID><Name>{name}</Name><Version>1.0</Version></ModInfo>");
            File.WriteAllBytes(Path.Combine(directory, "fixture.bin"), [1]);
        }
    }

    [Fact]
    public async Task OptionalInstalledClassicProfileUsesTheManagedOfflineInstallPath()
    {
        string? fixtureCatalog = Environment.GetEnvironmentVariable("MEMORIA_FF8_TEST_FIXTURE_CATALOG");
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR") ?? Environment.GetEnvironmentVariable("FF8_GAME_DIRECTORY");
        Assert.SkipUnless(File.Exists(fixtureCatalog) && Directory.Exists(game), "Configure a fixture catalog and the Classic English game directory.");
        Dictionary<string, string> fixtures = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(fixtureCatalog!))!;
        string fixtureRoot = Path.GetDirectoryName(Path.GetFullPath(fixtureCatalog!))!;
        const string prefix = "Mods.Tests.CompatibilityDistributionTests.ClassicProfile.";
        Assert.SkipUnless(new[] { "1", "2", "3" }.All(key => fixtures.TryGetValue(prefix + key, out string? path) && File.Exists(Path.GetFullPath(path, fixtureRoot))), "Configure the optional profile fixtures.");
        string parentArchive = Path.GetFullPath(fixtures[prefix + "1"], fixtureRoot);
        string companionArchive = Path.GetFullPath(fixtures[prefix + "2"], fixtureRoot);
        string companionRelease = Path.GetFullPath(fixtures[prefix + "3"], fixtureRoot);
        CompatibilityRelease release = JsonSerializer.Deserialize<CompatibilityRelease>(File.ReadAllBytes(companionRelease), OfficialModCatalog.CompatibilityJson)!;
        CancellationToken token = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(Index);
        string indexFile = Path.Combine(Index, "compatibility-v1.json");
        File.WriteAllBytes(indexFile, IndexDocument(1, release));
        CompatibilityRelease pinned = Assert.Single(OfficialModCatalog.ReadCachedCompatibility(Index).Components);
        Assert.True(CompatibilityPackages.TryParentRange(pinned.Parent.VersionRange, out string version, out _));
        RemoteModEntry parent = new(RemoteModCatalogAdapter.SourceId, pinned.Parent.Id, "Verified profile fixture", version);
        ModPackageInstaller installer = new(ModPackageInstaller.StateDirectoryFor(Mods), Mods, "Classic/en/fixture");
        ModPackageInstallPlan plan = await installer.InspectAsync(parentArchive, parent, token);
        await installer.RequestInstallAsync(plan, autoEnableNewMods: true, token);
        Assert.True(installer.ApplyNewInstallations());

        using ModRuntime runtime = OpenRuntime("Classic");
        Publish(runtime);
        Assert.Equal(ModEffectiveStatus.JunctionCompatibilityBlocked, Assert.Single(runtime.InstalledPackages).Status);
        Assert.Empty(runtime.Catalog.Files);
        installer.InstallCompatibility(companionArchive, pinned, token);
        runtime.RequestRefresh();
        Publish(runtime);
        ModPackage package = Assert.Single(runtime.InstalledPackages);
        Assert.Equal(ModEffectiveStatus.Active, package.Status);
        Assert.Equal(CompatibilitySupport.Partial, package.Compatibility!.Support);
        Assert.Equal(pinned.Latest.Version, package.PinnedCompatibilityReleases.Single().Latest.Version);
        Assert.DoesNotContain(runtime.Catalog.Files, file => file.RelativePath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase));

        if (pinned.RequiredCapabilities.Contains(CompatibilityPackages.SourceAttributionCapability))
        {
            Assert.DoesNotContain(package.Compatibility.Features, feature => feature.IsNotice && (
                feature.Name["en"] is "FFNx ff8_fps_limiter=2" or "FFNx use_external_sfx=true" ||
                feature.Name["en"].EndsWith("/FujinEffects.dll", StringComparison.OrdinalIgnoreCase)));
            CompatibilityFeatureState setAddress = Assert.Single(package.Compatibility.Features, feature => feature.IsNotice && feature.Name["en"] == "SetAddr.hext");
            Assert.Equal(41, setAddress.Sources.Count);
        }

        if (pinned.RequiredCapabilities.Contains(StartupArtworkSlides.Contract))
        {
            Assert.Contains(package.Compatibility.Features, feature => feature.Id == "startup-artwork" && feature.EffectiveEnabled);
            Assert.True(StartupArtworkSlides.TryPrepare(runtime.Catalog, out var slides, out var issues), string.Join("\n", issues.Select(issue => issue.Message)));
            StartupArtworkSlide artwork = Assert.Single(slides);
            Assert.Equal((1920, 1200), (artwork.Image.Width, artwork.Image.Height));
            Assert.Equal((500, 4500, 500), (artwork.FadeInMilliseconds, artwork.HoldMilliseconds, artwork.FadeOutMilliseconds));
            ModFile source = Assert.Single(runtime.Catalog.PreparedStartupSlideSources!);
            DemasterInspection inspection = FfnxTextureResolver.Inspect(new("classic", GameDataEdition.Classic, ["classic-ffnx"]), runtime.Catalog);
            Assert.DoesNotContain(inspection.Diagnostics, issue => issue.Code == "ffnx-unsupported-target" && issue.RelativePath == source.RelativePath);
        }
        using IResourceSource installed = GameDataSourceFactory.Open(game!);
        Assert.Equal(GameDataEdition.Classic, installed.Descriptor.Edition);
        ResourceKey kernelKey = new("main/kernel.bin");
        ResourceContent nativeKernel = Assert.IsType<ResourceContent>(installed.Find(kernelKey));
        using Stream originalKernel = nativeKernel.OpenRead();
        string originalHash = Convert.ToHexString(SHA256.HashData(originalKernel));
        byte[] executable = File.ReadAllBytes(Path.Combine(game!, "FF8_EN.exe"));
        Assert.Equal(pinned.ExecutableSha256, Digest(executable), ignoreCase: true);
        bool prepared = JunctionEncodedResources.TryPrepare(runtime.Catalog, installed, "en", out IReadOnlyList<EncodedResource> resources, out IReadOnlyList<ModDiagnostic> diagnostics);
        Assert.True(prepared, string.Join("\n", diagnostics.Select(issue => issue.Message)));
        EncodedResource kernel = Assert.Single(resources, resource => resource.Key == kernelKey);
        Assert.NotEqual(originalHash, kernel.Fingerprint);
        using Stream kernelStream = kernel.Content.OpenRead();
        using MemoryStream extractedKernel = new();
        kernelStream.CopyTo(extractedKernel);
        NativeDrawPointCatalog drawPoints = NativeDrawPointCatalogReader.Read(executable, extractedKernel.ToArray());
        Assert.True(BattleDrawMods.TryPrepare(runtime.Catalog, out BattleDrawMods battleDraw, out _));
        Assert.NotNull(battleDraw.Policy);
        if (pinned.Sections.Any(section => section.Id.StartsWith("battle-stage-pacing-", StringComparison.Ordinal)))
        {
            bool paced = pinned.RequiredCapabilities.Contains(NativeBattlePresentationRateResources.Contract);
            string featureId = paced ? "battle-stage-pacing" : "battle-stage-pacing-pending";
            CompatibilityFeatureState stage = Assert.Single(package.Compatibility.Features, feature => feature.Id == featureId);
            Assert.Equal(!paced, stage.IsNotice);
            Assert.True(stage.EffectiveEnabled == paced, stage.UnavailableReason);
            Assert.False(stage.IsReviewedEquivalent);
            Assert.Equal(40, stage.Sources.Count);
            Assert.All(stage.Sources, source => Assert.EndsWith("30FPSBattleStage.hext", source.Path, StringComparison.Ordinal));
            if (paced)
            {
                ModFile rate = Assert.Single(runtime.Catalog.Files, file => file.CompatibilityContract == NativeBattlePresentationRateResources.Contract);
                ModFile motion = Assert.Single(runtime.Catalog.Files, file => file.CompatibilityContract == NativeBattleStageMotionResources.Contract);
                Assert.Equal(NativeBattlePresentationRateResources.Key, NativeBattlePresentationRateResources.Validate(rate.ReadBytes()));
                Assert.Equal(NativeBattleStageMotionResources.Key, NativeBattleStageMotionResources.Validate(motion.ReadBytes()));
            }
            else
            {
                Assert.DoesNotContain(runtime.Catalog.Files, file => file.CompatibilityContract is NativeBattleStageMotionResources.Contract or NativeBattlePresentationRateResources.Contract);
            }
        }
        if (pinned.RequiredCapabilities.Contains("native-duel-sparse-links-v1"))
        {
            Assert.Contains(package.Compatibility.Features, feature => feature.Id == "duel-sparse-links" && feature.IsReviewedEquivalent && feature.IsNotice);
        }
        if (pinned.RequiredCapabilities.Contains(BattleStatusTimingMods.EnemyStatusProtectionCapability))
        {
            Assert.Contains(package.Compatibility.Features, feature => feature.Id == "enemy-double-triple-protection" && feature.EffectiveEnabled);
            Assert.True(BattleStatusTimingMods.TryPrepare(runtime.Catalog, out BattleStatusTimingMods protections, out var issues), string.Join("\n", issues.Select(issue => issue.Message)));
            Assert.NotNull(protections.Policy);
            foreach (uint mask in new uint[] { 0x20000, 0x40000 })
            {
                var rule = Assert.Single(protections.Policy.EnemyStatusProtections, rule => rule.BattleStatusMask == mask);
                Assert.Equal(new[] { 65, 71, 78, 116, 121, 122, 145 }, rule.ExceptModels);
            }
        }
        if (pinned.RequiredCapabilities.Contains(NativeGameplayRules.TargetlessActionFailureCapability))
        {
            Assert.Contains(package.Compatibility.Features, feature => feature.Id == "targetless-action-failure" && feature.EffectiveEnabled);
            Assert.True(NativeGameplayRules.TryPrepare(runtime.Catalog, out NativeGameplayRules rules, out _));
            Assert.Equal(1m, rules.Tuning[NativeGameplaySetting.PresentTargetlessActionFailure].Value);
        }
        if (pinned.RequiredCapabilities.Contains(NativeGameplayRules.LimitTurnPolicyCapability))
        {
            Assert.Contains(package.Compatibility.Features, feature => feature.Id == "limit-once-per-turn" && feature.EffectiveEnabled);
            Assert.True(NativeGameplayRules.TryPrepare(runtime.Catalog, out NativeGameplayRules rules, out _));
            Assert.Equal(1m, rules.Tuning[NativeGameplaySetting.ForceLimitOncePerTurn].Value);
        }
        if (pinned.RequiredCapabilities.Contains(NativeGameplayRules.HealingStatCapability))
        {
            Assert.Contains(package.Compatibility.Features, feature => feature.Id == "healing-stat" && feature.EffectiveEnabled);
            Assert.True(NativeGameplayRules.TryPrepare(runtime.Catalog, out NativeGameplayRules rules, out _));
            Assert.Equal(new NativeHealingStatRule(48, 55, 67, 10000, 15, true), rules.HealingStat);
        }
        if (pinned.RequiredCapabilities.Contains(NativeGameplayRules.CountedFieldItemsCapability))
        {
            Assert.Contains(package.Compatibility.Features, feature => feature.Id == "counted-field-item-transfers" && feature.EffectiveEnabled);
            Assert.True(NativeGameplayRules.TryPrepare(runtime.Catalog, out NativeGameplayRules rules, out _));
            Assert.Equal(1m, rules.Tuning[NativeGameplaySetting.CountFieldItemTransfers].Value);
            Assert.Throws<InvalidDataException>(() => NativeGameplayRules.Apply(new(), NativeGameplaySetting.CountFieldItemTransfers, 2));
        }
        if (pinned.RequiredCapabilities.Contains(NativeGameplayRules.ExperienceDistributionCapability))
        {
            Assert.True(NativeGameplayRules.TryPrepare(runtime.Catalog, out NativeGameplayRules experience, out _));
            Assert.Equal(1m, experience.Tuning[NativeGameplaySetting.IndividualBattleExperience].Value);
            Assert.Equal(3m, experience.Tuning[NativeGameplaySetting.ReserveExperienceDivisor].Value);
            Assert.Equal(1m, experience.Tuning[NativeGameplaySetting.GuardianExperienceBelowOwnerLevel].Value);
        }
        ResourceService selected = new(installed);
        selected.Prepare(null, encodedResources: resources).Commit();
        if (pinned.RequiredCapabilities.Contains(NativeEffectProgramAliases.Contract) || pinned.RequiredCapabilities.Contains(NativeCinematicProgramAliases.Contract) || pinned.RequiredCapabilities.Contains(NativeActionFormulaResources.TargetMissingHpPowerCapability) || pinned.RequiredCapabilities.Contains(NativeEffectPresentationPolicies.InnateStatusMissFeedbackCapability))
        {
            Assert.True(NativeTableMods.TryBuildResources(runtime.Catalog, selected, out IReadOnlyList<EncodedResource> tables, out _, out IReadOnlyList<ModDiagnostic> tableDiagnostics), string.Join("\n", tableDiagnostics.Select(issue => issue.Message)));
            EncodedResource[] aliases = tables.Where(resource => resource.Content.Format == NativeEffectProgramAliases.Contract).ToArray();
            if (pinned.RequiredCapabilities.Contains(NativeEffectProgramAliases.Contract))
            {
                Assert.NotEmpty(aliases);
            }
            ResourceService published = new(installed);
            published.Prepare(null, encodedResources: resources.Concat(tables)).Commit();
            using GameAssets assets = new(game!, resources: published);
            using BattleAssets battle = new(game!, published);
            if (pinned.RequiredCapabilities.Contains(NativeCinematicProgramAliases.Contract))
            {
                Assert.Contains(package.Compatibility.Features, feature => feature.Id == "bio-cinematic" && feature.EffectiveEnabled);
                BattleNativeAction bio = Assert.Single(battle.NativeActions, action => action.Command == 2 && action.KernelIndex == 57);
                Assert.Equal("Bio", bio.Name);
                Assert.Equal((ushort)349, bio.MagicId);
                NativeBattleEffectBinding binding = assets.ReadNativeEffectCatalogForEffects([bio.MagicId])[bio.MagicId - 1];
                Assert.Equal((ushort)231, binding.CinematicProgramEffect);
                var paired = NativeBattleEffectInitializerPolicy.Assets(binding);
                Assert.Equal(new[] { "mag348_b.00", "mag348_b.01" }, paired.Select(file => file.Name));
                foreach (NativeBattleEffectInitializerAsset file in paired)
                {
                    Assert.Equal(Assert.Single(resources, resource => resource.Key.Path == $"magic/{file.Name}").Fingerprint, Convert.ToHexString(SHA256.HashData(file.Data.AsSpan())), ignoreCase: true);
                }
            }
            if (pinned.RequiredCapabilities.Contains(NativeEffectProgramAliases.HealingContract))
            {
                Assert.Contains(package.Compatibility.Features, feature => feature.Id == "cura-curaga-presentation" && feature.EffectiveEnabled);
                foreach ((int row, ushort effect) in new (int, ushort)[] { (22, 357), (23, 358) })
                {
                    Assert.Equal(effect, Assert.Single(battle.NativeActions, action => action.Command == 2 && action.KernelIndex == row).MagicId);
                    Assert.Contains(aliases, alias => alias.Key.Path == $"tables/native-effect-presentation/{effect}/native-program-alias");
                }
            }
            if (package.Compatibility.Features.Any(feature => feature.Id == "cure-potion-presentation"))
            {
                Assert.Contains(package.Compatibility.Features, feature => feature.Id == "cure-potion-presentation" && feature.EffectiveEnabled);
                Assert.Equal((ushort)356, Assert.Single(battle.NativeActions, action => action.Command == 2 && action.KernelIndex == 21).MagicId);
                Assert.Equal((ushort)353, Assert.Single(battle.NativeActions, action => action.Command == 4 && action.KernelIndex == 1).MagicId);
                Assert.Contains(aliases, alias => alias.Key.Path == "tables/native-effect-presentation/356/native-program-alias");
                Assert.Contains(aliases, alias => alias.Key.Path == "tables/native-effect-presentation/353/native-program-alias");
            }
            if (package.Compatibility.Features.Any(feature => feature.Id == "greater-potion-presentation"))
            {
                Assert.Contains(package.Compatibility.Features, feature => feature.Id == "greater-potion-presentation" && feature.EffectiveEnabled);
                Assert.Equal((ushort)355, Assert.Single(battle.NativeActions, action => action.Command == 4 && action.KernelIndex == 3).MagicId);
                Assert.Contains(aliases, alias => alias.Key.Path == "tables/native-effect-presentation/355/native-program-alias");
            }
            if (pinned.RequiredCapabilities.Contains(NativeEffectProgramAliases.CannonSmokeContract))
            {
                Assert.Contains(package.Compatibility.Features, feature => feature.Id == "smoke-grenade-presentation" && feature.EffectiveEnabled);
                BattleNativeAction smoke = Assert.Single(battle.NativeActions, action => action.Command == 4 && action.KernelIndex == 34);
                Assert.Equal((ushort)360, smoke.MagicId);
                NativeBattleEffectBinding binding = assets.ReadNativeEffectCatalogForEffects([smoke.MagicId])[smoke.MagicId - 1];
                Assert.Equal(249, binding.CannonBlow151Resources!.Smoke!.Options.PaletteRow);
            }
            if (pinned.RequiredCapabilities.Contains(NativeEffectProgramAliases.IceWindContract))
            {
                Assert.Contains(package.Compatibility.Features, feature => feature.Id == "arctic-wind-presentation" && feature.EffectiveEnabled);
                BattleNativeAction arctic = Assert.Single(battle.NativeActions, action => action.Command == 4 && action.KernelIndex == 20);
                Assert.Equal((ushort)350, arctic.MagicId);
                NativeBattleEffectBinding binding = assets.ReadNativeEffectCatalogForEffects([arctic.MagicId])[arctic.MagicId - 1];
                Assert.Equal(23, binding.Effect173Resources!.IceWind!.ContactTick);
                Assert.Equal("DED29A1A579FDFAEAF3EFD743DA5DC42D525BD860F3DA9C43D974E9B2A74E3C2", Convert.ToHexString(SHA256.HashData(binding.Effect173Resources.Camera.Data.AsSpan())));
                Assert.Equal("78B124E461F0384B052590666BB317E594FE95F1B2E12CB179FC0770065FED5A", Convert.ToHexString(SHA256.HashData(binding.Effect173Resources.SelectedOgg.AsSpan())));
            }
            if (pinned.RequiredCapabilities.Contains(NativeEffectPresentationPolicies.InnateStatusMissFeedbackCapability))
            {
                Assert.Contains(package.Compatibility.Features, feature => feature.Id == "holy-water-miss-feedback" && feature.EffectiveEnabled);
                var item = Assert.Single(battle.NativeActions, action => action.KernelSection == 7 && action.KernelIndex == 15 && action.Command == 4);
                Assert.Equal((ushort)296, item.MagicId);
                Assert.Equal("Holy Water", item.Name);
                var effects = assets.ReadNativeEffectCatalogForEffects([296]);
                Assert.Equal((ushort)64, effects[295].SuppressedMissInnateStatuses);
                Assert.Null(effects[294].SuppressedMissInnateStatuses);
                var enemy = battle.ReadEnemyNativeStatusData(25);
                Assert.Equal(1, enemy.Information247 & 1);
                Assert.Equal(64, enemy.Saved & 64);
            }
            if (pinned.RequiredCapabilities.Contains(NativeActionFormulaResources.TargetMissingHpPowerCapability))
            {
                BattleNativeAction spell = Assert.Single(battle.NativeActions, action => action.Command == 2 && action.KernelIndex == 43);
                Assert.Equal((byte)30, spell.AttackType);
                Assert.Equal((byte)22, spell.Power);
                Assert.Equal(BattleActionStatusOperation.Apply, spell.Formula!.Statuses);
                Assert.Equal(new BattleTargetMissingHpPower(18, 90), spell.Formula.TargetMissingHpPower);
                Assert.Equal(40, spell.Power + spell.Formula.TargetMissingHpPower!.Bonus(10, 100));
            }
            var bindings = assets.ReadNativeEffectCatalog();
            foreach (EncodedResource alias in aliases)
            {
                using Stream rule = alias.Content.OpenRead();
                using JsonDocument document = JsonDocument.Parse(rule);
                ushort effect = document.RootElement.GetProperty("effect").GetUInt16();
                ushort original = document.RootElement.GetProperty("sourceEffect").GetUInt16();
                string texture = document.RootElement.GetProperty("texture").GetString()!;
                ushort[] spells = battle.NativeActions.Where(action => action.Command is 2 or 4 && action.MagicId == effect).Select(action => action.ActionId).ToArray();
                Assert.NotEmpty(spells);
                ResourceKey textureKey = new($"magic/{texture}");
                string selectedTextureHash = Convert.ToHexString(SHA256.HashData(published.Read(textureKey)));
                Assert.Equal(bindings[original - 1].Entry, bindings[effect - 1].Entry);
                Assert.Equal(bindings[original - 1].InitializerResource!.GlobalAddress, bindings[effect - 1].InitializerResource!.GlobalAddress);
                Assert.Equal(texture, bindings[effect - 1].InitializerAsset!.Name);
                Assert.Equal(selectedTextureHash, Convert.ToHexString(SHA256.HashData(bindings[effect - 1].InitializerAsset!.Data.AsSpan())), ignoreCase: true);
                var materialized = assets.ReadNativeEffectCatalogForEffects([original, effect]);
                (NativeBattleEffectMemory memory, NativeBattleOriginalEffectState initialized) = NativeBattleOriginalEffects.Initialize(NativeBattleEffectMemory.FromColdProcess(), NativeBattleOriginalEffects.Select(effect, materialized));
                NativeBattleEffectResourcePointer pointer = Assert.Single(initialized.ResourcePointers);
                Assert.Equal(bindings[original - 1].InitializerResource!.GlobalAddress, pointer.GlobalAddress);
                string originalTextureHash = Convert.ToHexString(SHA256.HashData(materialized[original - 1].InitializerAsset!.Data.AsSpan()));
                string aliasTextureHash = Convert.ToHexString(SHA256.HashData(memory.Arena!.Read(pointer.ArenaOffset, bindings[effect - 1].InitializerAsset!.Data.Length)));
                Assert.Equal(selectedTextureHash, aliasTextureHash, ignoreCase: true);
                Console.WriteLine($"spell-rows={string.Join(",", spells)} effect={effect} program={original} source-tim={materialized[original - 1].InitializerAsset!.Name} source-sha256={originalTextureHash} alias-tim={texture} alias-sha256={aliasTextureHash}");
            }
        }
        if (pinned.RequiredCapabilities.Contains(DrawPointMods.DocumentContract))
        {
            Assert.True(DrawPointMods.TryPrepare(runtime.Catalog, out DrawPointMods importedDrawPoints, out _));
            ModFile bulk = Assert.Single(runtime.Catalog.Files, file => file.CompatibilityContract == DrawPointMods.DocumentContract);
            Assert.Equal(256, JsonSerializer.Deserialize<JsonElement>(bulk.ReadBytes()).GetProperty("points").GetArrayLength());
            Assert.False(importedDrawPoints.TryBuildResource(new ResourceService(installed), 1, out _, out IReadOnlyList<ModDiagnostic> stockIssues));
            Assert.Contains(stockIssues, issue => issue.Message.Contains("spell 57", StringComparison.Ordinal));
            Assert.True(importedDrawPoints.TryBuildResource(selected, 1, out EncodedResource? imported, out _));
            byte[] baseline = NativeDrawPointCatalogReader.Read(new ResourceService(installed)).PointBytes.ToArray();
            byte[] changed = ReadDrawTable(imported!);
            Assert.Equal(23, baseline.Zip(changed).Count(pair => pair.First != pair.Second));
            Assert.Equal(57, changed[1] & 63);
            Assert.Equal(57, changed[25] & 63);

            NativeModDescriptor descriptor = NativeModDescriptor.Read("""{"id":"point-fixture","name":"Point fixture","package":"Test","description":{"en":"Point fixture."}}"""u8.ToArray());
            ModPackage high = new("higher-point-fixture", "Higher", ModFormat.Memoria, null, true, ModEffectiveStatus.Active, ".") { Descriptor = descriptor };
            ModPackage low = new("lower-point-fixture", "Lower", ModFormat.Memoria, null, true, ModEffectiveStatus.Active, ".") { Descriptor = descriptor };
            ModFile highPoint = new(high.Id, ModFormat.Memoria, "draw-points/higher.json", 1, () => """{"schemaVersion":1,"points":[{"point":0,"magicId":5,"largeStock":false,"regenerates":true}]}"""u8.ToArray());
            ModFile lowPoint = new(low.Id, ModFormat.Memoria, "draw-points/lower.json", 1, () => """{"schemaVersion":1,"points":[{"point":2,"magicId":5,"largeStock":false,"regenerates":true}]}"""u8.ToArray());
            ModCatalogSnapshot stack = new(1, [high, package, low], [highPoint, bulk, lowPoint]);
            Assert.True(DrawPointMods.TryPrepare(stack, out DrawPointMods stackedDrawPoints, out _));
            Assert.True(stackedDrawPoints.TryBuildResource(selected, 1, out EncodedResource? stacked, out _));
            byte[] withPriority = ReadDrawTable(stacked!);
            Assert.Equal((byte)0x45, withPriority[0]);
            Assert.Equal(changed[1..], withPriority[1..]);

            static byte[] ReadDrawTable(EncodedResource resource)
            {
                using Stream source = resource.Content.OpenRead();
                using MemoryStream bytes = new();
                source.CopyTo(bytes);
                return bytes.ToArray();
            }
        }
        if (pinned.RequiredCapabilities.Contains(NativeGameplayRules.MultiItemCapability))
        {
            Assert.True(NativeGameplayRules.TryPrepare(runtime.Catalog, out NativeGameplayRules gameplay, out _));
            Assert.Equal(13m, gameplay.Tuning[NativeGameplaySetting.MultiItemCommand].Value);
            using GameAssets assets = new(game!, resources: selected);
            NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals();
            NativeGuardianForceMenuDefinitions menu = vitals.MenuDefinitions;
            int multiItem = Assert.Single(Enumerable.Range(1, menu.AbilityCount - 1), ability => menu.IsAvailableAbility(ability) && menu.CommandForAbility(ability) == 13);
            Assert.DoesNotContain(menu.Learning.SelectMany(row => row), entry => entry.Ability == multiItem);
            Assert.DoesNotContain(vitals.GuardianForces, guardian => guardian.LearnedBank.Has(multiItem));
            byte[] teachingItems = selected.Read(new ResourceKey("menu/mitem.bin"));
            Assert.DoesNotContain(Enumerable.Range(0, teachingItems.Length / 4), item => teachingItems[item * 4] == 17 && teachingItems[item * 4 + 2] == multiItem);
        }
        using NativeDataResourceValidator validator = new(selected);
        EncodedResource[] modelChunks = resources.Where(resource => resource.Content.Provenance.Contains(".dat.chunk.", StringComparison.OrdinalIgnoreCase)).ToArray();
        List<string> rejectedModels = [];
        foreach (EncodedResource model in modelChunks)
        {
            ResourceContent stock = Assert.IsType<ResourceContent>(installed.Find(model.Key));
            try
            {
                if (NativeDataResourceFiles.Classify(model.Key) == NativeDataResourceKind.Enemy)
                {
                    EncodedResource candidate = NativeBattleTextureSelection.UseOriginalForIncompleteImage(model, stock, out _) ?? model;
                    validator.Validate(candidate.Content, stock);
                }
                else
                {
                    BattleAssets.ValidateBattleModelResource(model.Content, stock, selected);
                }
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException or NotSupportedException or OverflowException)
            {
                rejectedModels.Add($"{model.Key} ({model.Content.Provenance}): {exception.Message}");
            }
        }
        Console.WriteLine($"profile={pinned.Latest.Artifact.Sha256} resources={resources.Count} composed-models={modelChunks.Length} kernel={kernel.Fingerprint} spell-records={drawPoints.MagicNames.Length} enabled-features={string.Join(",", package.Compatibility.Features.Where(feature => feature.EffectiveEnabled).Select(feature => feature.Id))}");
        Console.WriteLine(string.Join("\n", diagnostics.Select(issue => $"{issue.Code}: {issue.Message}").Distinct()));
        Assert.True(rejectedModels.Count == 0, $"{rejectedModels.Count} composed models failed native validation.\n{string.Join("\n", rejectedModels.Take(10))}");
    }

    [Theory]
    [InlineData(true, CompatibilitySupport.Partial)]
    [InlineData(false, CompatibilitySupport.Full)]
    public void SharedEvidenceNeedsAnExplicitCoverageClaim(bool evidenceOnly, CompatibilitySupport support)
    {
        WriteParent(ParentPatch[..ParentPatch.IndexOf("# Unreviewed", StringComparison.Ordinal)]);
        (CompatibilityRelease release, byte[] archive) = BuildArtifact("1.0.0", sharedEvidence: true, evidenceOnly: evidenceOnly);
        Directory.CreateDirectory(Index);
        File.WriteAllBytes(Path.Combine(Index, "compatibility-v1.json"), IndexDocument(1, release));
        StageOffline(release, archive);
        using ModRuntime runtime = OpenRuntime("Classic");
        Publish(runtime);

        var summary = Assert.Single(runtime.InstalledPackages).Compatibility!;
        Assert.Equal(support, summary.Support);
        Assert.Equal(2, summary.Features.Count(feature => feature.EffectiveEnabled));
        Assert.Equal(2, Assert.Single(summary.Features, feature => feature.Id == "first-feature").Sources.Count);
        Assert.Equal(evidenceOnly, summary.Features.Any(feature => feature.UnavailableReason is not null && feature.SourceHeadings.Contains("Second fixture section")));
        Assert.Equal(27, Rules(runtime).AbilityPointCosts[72]);
        Assert.Equal(36, Rules(runtime).AbilityPointCosts[73]);
    }

    [Theory]
    [InlineData("Classic", false, false)]
    [InlineData("Remastered", true, false)]
    [InlineData("Remastered", true, true)]
    public void ReviewedNoticeHasLocalizedReadOnlyStatusAndNoActiveFeature(string edition, bool noticeOnly, bool equivalent)
    {
        WriteParent(ParentPatch[..ParentPatch.IndexOf("# Unreviewed", StringComparison.Ordinal)]);
        string resource = Path.Combine(Mods, "Junction", "fixture-parent", "Content", "main", "kernel.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(resource)!);
        File.WriteAllBytes(resource, [17]);
        (CompatibilityRelease release, byte[] archive) = BuildArtifact("1.0.0", includeNotice: true, noticeOnly: noticeOnly, noticeIsEquivalent: equivalent);
        Directory.CreateDirectory(Index);
        File.WriteAllBytes(Path.Combine(Index, "compatibility-v1.json"), IndexDocument(1, release));
        StageOffline(release, archive);
        using ModRuntime runtime = OpenRuntime(edition);
        Publish(runtime);

        ModPackage package = Assert.Single(runtime.InstalledPackages);
        ModCompatibilityState status = package.Compatibility!;
        Assert.Equal(ModEffectiveStatus.Active, package.Status);
        Assert.Equal(new byte[] { 17 }, Assert.Single(runtime.Catalog.Files, file => file.Format == ModFormat.Junction).ReadBytes());
        Assert.Equal(equivalent ? CompatibilitySupport.Full : CompatibilitySupport.Partial, status.Support);
        CompatibilityFeatureState notice = Assert.Single(status.Features, feature => feature.IsNotice);
        Assert.Equal(2, notice.Sources.Count);
        Assert.False(notice.EffectiveEnabled);
        Assert.Equal(equivalent, notice.IsReviewedEquivalent);
        Assert.Contains("read-only", runtime.GetBehaviorSettingLockReason(ParentPackageId, "compatibility", notice.Id));
        Assert.False(runtime.SetBehaviorSetting(ParentPackageId, "compatibility", notice.Id, 1).Success);
        BehaviorModSetting setting = Assert.Single(runtime.ReadBehaviorSettings(ParentPackageId), row => row.Parameter == notice.Id);
        Assert.Equal("notice", setting.Control);
        Assert.Contains("Notice locale", setting.DescriptionForLanguage("fr"));
        Assert.Equal(noticeOnly ? 0 : 2, status.Features.Count(feature => feature.EffectiveEnabled));
    }

    [Fact]
    public void ReadOnlyConflictNoticeNamesBlockedBodiesAndKeepsTheHookAsEvidence()
    {
        WriteParent(ConflictNoticePatch);
        (CompatibilityRelease release, byte[] archive) = BuildArtifact("1.0.0", includeNotice: true, noticeOnly: true, conflictNotice: true);
        Directory.CreateDirectory(Index);
        File.WriteAllBytes(Path.Combine(Index, "compatibility-v1.json"), IndexDocument(1, release));
        StageOffline(release, archive);
        using ModRuntime runtime = OpenRuntime("Classic");
        Publish(runtime);

        ModPackage package = Assert.Single(runtime.InstalledPackages);
        Assert.Equal(CompatibilitySupport.Partial, package.Compatibility!.Support);
        CompatibilityFeatureState notice = Assert.Single(package.Compatibility.Features, entry => entry.IsNotice);
        Assert.Equal(new[] { "Dependent hook", "First body", "Second body" }, notice.SourceHeadings);
        Assert.Contains("First body", notice.UnavailableReason);
        Assert.Contains("Second body", notice.UnavailableReason);
        Assert.Contains("0x141", notice.UnavailableReason);
        Assert.False(notice.EffectiveEnabled);
        Assert.DoesNotContain("Dependent hook", Assert.Single(runtime.Diagnostics, item => item.Code == "junction-hext-overlap").Message);

        Assert.True(runtime.SetEnabled(ParentPackageId, false).Success);
        Publish(runtime);
        package = Assert.Single(runtime.InstalledPackages);
        Assert.Equal(ModEffectiveStatus.Disabled, package.Status);
        Assert.Single(package.JunctionHextConflicts);
        Assert.Equal(notice.UnavailableReason, Assert.Single(package.Compatibility!.Features, entry => entry.IsNotice).UnavailableReason);
        Assert.DoesNotContain(runtime.Diagnostics, item => item.Code == "junction-hext-overlap");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RemasteredAdmissionRetainsIndependentDataWhenGameplaySectionsConflict(bool both)
    {
        string additional = "# Overlapping first\n400120 = 71\n" + (both ? "# Overlapping second\n400140 = 72\n" : "");
        WriteParent(ParentPatch + additional);
        string content = Path.Combine(Mods, "Junction", "fixture-parent", "Content");
        string resource = Path.Combine(content, "main", "kernel.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(resource)!);
        File.WriteAllBytes(resource, [17]);
        (CompatibilityRelease release, byte[] archive) = BuildArtifact("1.0.0");
        Directory.CreateDirectory(Index);
        File.WriteAllBytes(Path.Combine(Index, "compatibility-v1.json"), IndexDocument(1, release));
        using ModRuntime runtime = OpenRuntime("Remastered");
        Publish(runtime);
        Assert.Equal(ModEffectiveStatus.IncompatibleEdition, Assert.Single(runtime.InstalledPackages).Status);
        Assert.Empty(runtime.Catalog.Files);

        StageOffline(release, archive);
        runtime.RequestRefresh();
        Publish(runtime);
        ModPackage package = Assert.Single(runtime.InstalledPackages);
        Assert.Equal(ModEffectiveStatus.Active, package.Status);
        Assert.Equal(CompatibilitySupport.Partial, package.Compatibility!.Support);
        Assert.Equal(both ? 0 : 1, package.Compatibility.Features.Count(feature => feature.EffectiveEnabled));
        Assert.Contains(package.Compatibility.Features, feature => feature.UnavailableReason?.Contains("Overlapping writes", StringComparison.Ordinal) == true);
        Assert.Equal(new byte[] { 17 }, Assert.Single(runtime.Catalog.Files, file => file.Format == ModFormat.Junction).ReadBytes());
    }

    [Fact]
    public void UnpinnedOfflinePayloadCannotBeResealedByEditingManifestAndReceipt()
    {
        WriteParent();
        (CompatibilityRelease release, byte[] archive) = BuildArtifact("1.0.0");
        Directory.CreateDirectory(Index);
        File.WriteAllBytes(Path.Combine(Index, "compatibility-v1.json"), IndexDocument(1, release));
        string destination = StageOffline(release, archive);
        byte[] manifest = File.ReadAllBytes(Path.Combine(destination, "mod.manifest.json"));
        using ModRuntime verified = OpenRuntime("Classic");
        Publish(verified);
        Assert.Equal(27, Rules(verified).AbilityPointCosts[72]);

        string payload = Path.Combine(destination, "payload", "rules", "first.json");
        byte[] altered = Encoding.UTF8.GetBytes(File.ReadAllText(payload).Replace("27", "99", StringComparison.Ordinal));
        byte[] alteredManifest = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(manifest).Replace(Digest(File.ReadAllBytes(payload)), Digest(altered), StringComparison.Ordinal));
        File.WriteAllBytes(payload, altered);
        File.WriteAllBytes(Path.Combine(destination, "mod.manifest.json"), alteredManifest);
        JsonElement alteredFiles = JsonSerializer.Deserialize<JsonElement>(alteredManifest).GetProperty("files");
        File.WriteAllBytes(Path.Combine(destination, "receipt.json"), JsonSerializer.SerializeToUtf8Bytes(new { schemaVersion = 1, release, files = alteredFiles }, Json));

        verified.RequestRefresh();
        Assert.False(verified.PreparePending(force: true));
        Assert.False(verified.CommitPending());
        Assert.Equal(27, Rules(verified).AbilityPointCosts[72]);

        using ModRuntime cold = OpenRuntime("Classic");
        Publish(cold);
        Assert.Equal(CompatibilitySupport.FailedPreparation, Assert.Single(cold.InstalledPackages).Compatibility!.Support);
        Assert.Empty(Rules(cold).AbilityPointCosts);
    }

    [Fact]
    public async Task ParentDisableCancelsFetchAndEnableRetriesWithoutPublishingInactiveRules()
    {
        WriteParent();
        (CompatibilityRelease release, byte[] archive) = BuildArtifact("1.0.0");
        using FixtureServer server = new(IndexDocument(1, release), archive, waitOnFirstArtifact: true);
        using HttpClient client = new(server);
        using ModRuntime runtime = OpenRuntime("Classic");
        Publish(runtime);
        string receipt = Path.Combine(Compatibility, release.Latest.Artifact.Sha256, "receipt.json");
        await using ModLibraryService library = new(Path.Combine(root, "Library"), new ModPackageInstaller(ModPackageInstaller.StateDirectoryFor(Mods), Mods, "Classic/en/fixture"), runtime, "Classic/en/fixture", true, client, officialCacheDirectory: Index, officialSupported: true);

        Assert.True(server.FirstDownloadStarted.Wait(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken), server.RequestLog);
        Assert.True(runtime.SetEnabled(ParentPackageId, false).Success);
        Publish(runtime);
        Assert.True(server.FirstDownloadCancelled.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.False(File.Exists(receipt));
        Assert.Empty(Rules(runtime).AbilityPointCosts);

        Assert.True(runtime.SetEnabled(ParentPackageId, true).Success);
        Publish(runtime);
        Assert.True(SpinWait.SpinUntil(() => File.Exists(receipt), TimeSpan.FromSeconds(15)), server.RequestLog + "\n" + runtime.View.Packages.Single().CompatibilityAcquisition);
        runtime.RequestRefresh();
        Publish(runtime);
        Assert.Equal(27, Rules(runtime).AbilityPointCosts[72]);
    }

    [Fact]
    public void ReplacementKeepsLastAcceptedReleaseAndDormantPreferencesUntilNewPayloadIsVerified()
    {
        WriteParent();
        (CompatibilityRelease first, byte[] initial) = BuildArtifact("1.0.0");
        (CompatibilityRelease next, byte[] updated) = BuildArtifact("1.1.0", secondCost: 45);
        Directory.CreateDirectory(Index);
        string catalog = Path.Combine(Index, "compatibility-v1.json");
        File.WriteAllBytes(catalog, IndexDocument(1, first));
        StageOffline(first, initial);
        using ModRuntime runtime = OpenRuntime("Classic");
        Publish(runtime);
        Assert.True(runtime.SetBehaviorSetting(ParentPackageId, "compatibility", "first-feature", 0).Success);
        Publish(runtime);

        File.WriteAllBytes(catalog, IndexDocument(2, next));
        runtime.RequestRefresh();
        Assert.False(runtime.PreparePending(force: true));
        Assert.Equal(36, Rules(runtime).AbilityPointCosts[73]);

        StageOffline(next, updated);
        runtime.RequestRefresh();
        Publish(runtime);
        Assert.DoesNotContain(72, Rules(runtime).AbilityPointCosts.Keys);
        Assert.Equal(45, Rules(runtime).AbilityPointCosts[73]);

        string junction = Path.Combine(Mods, "Junction");
        Directory.Move(Path.Combine(junction, "fixture-parent"), Path.Combine(junction, "relocated-parent"));
        runtime.RequestRefresh();
        Publish(runtime);
        ModPackage relocated = Assert.Single(runtime.InstalledPackages);
        Assert.Equal("Junction/relocated-parent", relocated.Id);
        Assert.Equal(0, Assert.Single(runtime.ReadBehaviorSettings(relocated.Id), setting => setting.Parameter == "first-feature").Value);
        Assert.DoesNotContain(72, Rules(runtime).AbilityPointCosts.Keys);
        Assert.Equal(45, Rules(runtime).AbilityPointCosts[73]);
    }

    [Fact]
    public void ColdFallbackKeepsTheVerifiedPinAndHonorsAnOfficialDowngrade()
    {
        WriteParent();
        (CompatibilityRelease first, byte[] initial) = BuildArtifact("1.0.0");
        (CompatibilityRelease next, byte[] updated) = BuildArtifact("1.1.0", secondCost: 45);
        Directory.CreateDirectory(Index);
        string catalog = Path.Combine(Index, "compatibility-v1.json");
        File.WriteAllBytes(catalog, IndexDocument(1, first));
        string previous = StageOffline(first, initial);
        using (ModRuntime warm = OpenRuntime("Classic"))
        {
            Publish(warm);
            Assert.Equal(36, Rules(warm).AbilityPointCosts[73]);
        }

        string proposed = StageOffline(next, updated);
        string wrapperManifest = Path.Combine(proposed, "mod.manifest.json");
        byte[] genuineManifest = File.ReadAllBytes(wrapperManifest);
        File.WriteAllText(wrapperManifest, "{}");
        File.WriteAllBytes(catalog, IndexDocument(2, next));

        using ModRuntime cold = OpenRuntime("Classic");
        Publish(cold);
        Assert.Equal(36, Rules(cold).AbilityPointCosts[73]);
        Assert.True(Directory.Exists(previous));
        Assert.Contains("SHA-256", Assert.Single(cold.InstalledPackages).Compatibility!.Message);

        File.WriteAllBytes(wrapperManifest, genuineManifest);
        cold.RequestRefresh();
        using (ModDirectoryResourceLease siblingReader = ModDirectoryResourceLease.Acquire(Mods, requestWriter: false, generationReader: true))
        {
            Publish(cold);
            Assert.Equal(45, Rules(cold).AbilityPointCosts[73]);
            Assert.True(Directory.Exists(previous));
        }

        File.WriteAllBytes(catalog, IndexDocument(3, first));
        cold.RequestRefresh();
        Publish(cold);
        Assert.Equal(36, Rules(cold).AbilityPointCosts[73]);
        Assert.True(Directory.Exists(previous));
        Assert.False(Directory.Exists(proposed));

        File.WriteAllBytes(catalog, IndexDocument(4));
        cold.RequestRefresh();
        Publish(cold);
        Assert.Empty(Rules(cold).AbilityPointCosts);
        Assert.False(Directory.Exists(previous));
    }

    [Fact]
    public void SharedReceiptSurvivesFirstParentRemovalAndAReaderUntilLastReferenceRetires()
    {
        WriteParent();
        (CompatibilityRelease release, byte[] archive) = BuildArtifact("1.0.0");
        Directory.CreateDirectory(Index);
        string catalog = Path.Combine(Index, "compatibility-v1.json");
        File.WriteAllBytes(catalog, IndexDocument(1, release));
        string receipt = StageOffline(release, archive);
        string junction = Path.Combine(Mods, "Junction");
        string first = Path.Combine(junction, "fixture-parent");
        string second = Path.Combine(junction, "second-parent");
        Directory.CreateDirectory(second);
        foreach (string file in Directory.EnumerateFiles(first, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(second, Path.GetRelativePath(first, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
        File.WriteAllText(Path.Combine(second, "mod.ini"), "enabled = 0\n");

        using ModRuntime runtime = OpenRuntime("Classic");
        Publish(runtime);
        Assert.Equal(2, runtime.InstalledPackages.Count);
        Assert.True(Directory.Exists(receipt));

        runtime.DeleteLocalPackage(runtime.InstalledPackages.Single(parent => parent.Id == ParentPackageId));
        Publish(runtime);
        Assert.True(Directory.Exists(receipt));
        Assert.True(runtime.SetEnabled("Junction/second-parent", true).Success);
        Publish(runtime);
        Assert.Equal(36, Rules(runtime).AbilityPointCosts[73]);

        using (ModDirectoryResourceLease siblingReader = ModDirectoryResourceLease.Acquire(Mods, requestWriter: false, generationReader: true))
        {
            runtime.DeleteLocalPackage(Assert.Single(runtime.InstalledPackages));
            Publish(runtime);
            Assert.Empty(Rules(runtime).AbilityPointCosts);
            Assert.True(Directory.Exists(receipt));
        }
        runtime.RequestRefresh();
        Assert.False(runtime.PreparePending(force: true));
        Assert.False(Directory.Exists(receipt));
    }

    [Fact]
    public void ReviewedAngelWingTablesDecodeAsOneAtomicWeaponPolicy()
    {
        WriteParent(AngelWingPatch);
        (CompatibilityRelease release, byte[] archive) = BuildArtifact("1.0.0", decodeAngelWing: true);
        Directory.CreateDirectory(Index);
        File.WriteAllBytes(Path.Combine(Index, "compatibility-v1.json"), IndexDocument(1, release));
        StageOffline(release, archive);
        using ModRuntime runtime = OpenRuntime("Classic");
        Publish(runtime);

        Assert.True(AngelWingMods.TryPrepare(runtime.Catalog, out AngelWingMods prepared, out _));
        AngelWingWeaponPolicy policy = Assert.IsType<AngelWingWeaponPolicy>(prepared.WeaponPolicy);
        Assert.Equal(new[] { 19, 20 }, policy.Tables.Select(table => table.WeaponId));
        Assert.Equal(new[] { new AngelWingSpellWeight(1, 254), new AngelWingSpellWeight(2, 2) }, policy.Tables[0].Spells.ToArray());
        Assert.Equal(new[] { new AngelWingSpellWeight(2, 4), new AngelWingSpellWeight(3, 252) }, policy.Tables[1].Spells.ToArray());

        File.WriteAllText(Path.Combine(Mods, "Junction", "fixture-parent", "Content", "hext", "ff8", "en_nv", "fixture.hext"), AngelWingPatch[..AngelWingPatch.IndexOf("# Second", StringComparison.Ordinal)]);
        runtime.RequestRefresh();
        Publish(runtime);
        Assert.True(AngelWingMods.TryPrepare(runtime.Catalog, out AngelWingMods incomplete, out _));
        Assert.Null(incomplete.WeaponPolicy);
        Assert.Contains("member-1", runtime.GetBehaviorSettingLockReason(ParentPackageId, "compatibility", "first-feature"));
    }

    [Fact]
    public void ReviewedDrawPointDecoderConsumesOnlyTheMatchingLocalSingleByte()
    {
        WriteParent(DrawPatch);
        (CompatibilityRelease release, byte[] archive) = BuildArtifact("1.0.0", decodeDrawPoints: true);
        Directory.CreateDirectory(Index);
        File.WriteAllBytes(Path.Combine(Index, "compatibility-v1.json"), IndexDocument(1, release));
        StageOffline(release, archive);
        using ModRuntime runtime = OpenRuntime("Classic");
        Publish(runtime);
        CheckDrawMounts(runtime, "010", "011");
        Assert.True(runtime.SetBehaviorSetting(ParentPackageId, "compatibility", "first-feature", 0).Success);
        Publish(runtime);
        CheckDrawMounts(runtime, "011");

        string patch = Path.Combine(Mods, "Junction", "fixture-parent", "Content", "hext", "ff8", "en_nv", "fixture.hext");
        File.WriteAllText(patch, DrawPatch.Replace("B92332 = 9B", "B92332 = 9C", StringComparison.Ordinal));
        runtime.RequestRefresh();
        Publish(runtime);
        CheckDrawMounts(runtime, "011");
        Assert.Contains("member-0", runtime.GetBehaviorSettingLockReason(ParentPackageId, "compatibility", "first-feature"));
        static void CheckDrawMounts(ModRuntime runtime, params string[] indices)
        {
            Assert.True(DrawPointMods.TryPrepare(runtime.Catalog, out DrawPointMods mods, out _));
            Assert.Equal(ParentPackageId, Assert.Single(mods.PackageIds));
            ModFile[] files = runtime.Catalog.Files.Where(file => file.RelativePath.Contains("/draw-points/", StringComparison.Ordinal)).ToArray();
            Assert.Equal(indices, files.Select(file => Path.GetFileNameWithoutExtension(file.RelativePath)));
            if (indices.Contains("010", StringComparer.Ordinal))
            {
                JsonElement row = JsonSerializer.Deserialize<JsonElement>(files[0].ReadBytes()).GetProperty("points")[0];
                Assert.Equal(27, row.GetProperty("magicId").GetInt32());
                Assert.True(row.GetProperty("largeStock").GetBoolean());
                Assert.False(row.GetProperty("regenerates").GetBoolean());
            }
        }
    }

    [Fact]
    public void UnusedOpcodeNoticeFollowsEffectiveEnemyScriptsAndRestoresWarningsAcrossRestarts()
    {
        Guid substituted = Guid.NewGuid();
        string parent = Path.Combine(Mods, "Junction", "profile.iroj");
        Directory.CreateDirectory(Path.GetDirectoryName(parent)!);
        string manifest = $"""
            <ModInfo><ID>{ParentId}</ID><Version>2.13</Version>
                <Compatibility><Require ModID="{substituted}"/></Compatibility>
                <ModFolder Folder="Content"/>
            </ModInfo>
            """;
        JunctionImporterTests.WriteArchive(parent, 0x10002, ("mod.xml", 0, Encoding.UTF8.GetBytes(manifest)), ("Content/example.bin", 0, [8]),
            ("Content/hext/ff8/en_nv/fixture.hext", 0, Encoding.UTF8.GetBytes(ParentPatch)));
        string digest = Digest(Encoding.UTF8.GetBytes(ParentPatch));
        CompatibilityProfileAdmission admission = new(null, null)
        {
            SourceProfiles = [new("original", [digest], new Dictionary<string, string>(), [substituted])]
        };
        (CompatibilityRelease release, byte[] archive) = BuildArtifact("2.0.0", admission: admission, includeNotice: true, noticeOnly: true, noticeIsEquivalent: true, unusedEnemyOpcode: new(digest, 34));
        Directory.CreateDirectory(Index);
        File.WriteAllBytes(Path.Combine(Index, "compatibility-v2.json"), IndexDocument(2, release));
        string archivePath = Path.Combine(root, "compatibility.zip");
        File.WriteAllBytes(archivePath, archive);
        ModPackageInstaller installer = new(ModPackageInstaller.StateDirectoryFor(Mods), Mods, "Classic/en/fixture");
        installer.InstallCompatibility(archivePath, release, TestContext.Current.CancellationToken);

        EnemyOpcodeReviewTests.WriteBattleArchive(root);
        Check(reachable: false);
        string overlay = Path.Combine(Mods, "Junction", "overlay.iroj");
        JunctionImporterTests.WriteArchive(overlay, 0x10002, ("mod.xml", 0, Encoding.UTF8.GetBytes("<ModInfo><ModFolder Folder=\"Content\"/></ModInfo>")),
            ("Content/direct/battle/c0m042.dat.chunk.8", 0, EnemyOpcodeReviewTests.Script(34)));
        Check(reachable: true);
        Check(reachable: true);
        File.Delete(overlay);
        Check(reachable: false);

        void Check(bool reachable)
        {
            using ModRuntime runtime = new(root, watch: false, modsDirectory: Mods, compatibilityCatalogDirectory: Index, classicGameDirectory: root);
            Publish(runtime);
            ModPackage package = Assert.Single(runtime.Catalog.Packages, package => package.JunctionMetadata?.Id == ParentId);
            Assert.Equal(ModEffectiveStatus.Active, package.Status);
            ModCompatibilityState state = Assert.IsType<ModCompatibilityState>(package.Compatibility);
            CompatibilityFeatureState notice = Assert.Single(state.Features);
            Assert.True(notice.IsNotice);
            Assert.Equal(3, notice.Sources.Count);
            Assert.True(notice.IsReviewedEquivalent != reachable, state.Message);
            Assert.Equal(reachable ? CompatibilitySupport.Partial : CompatibilitySupport.Full, state.Support);
            if (reachable)
            {
                Assert.Contains("Probe (c0m042.dat)", state.Message);
                Assert.Contains("opcode 34 (0x22)", state.Message);
                Assert.Contains("callback 1 (turn), offset +0x2", state.Message);
                Assert.Contains("команда 34", notice.NoticeTranslations!["ru"]);
                Assert.Contains(runtime.Diagnostics, item => item.PackageId == package.Id && item.Message == state.Message);
            }
            else
            {
                Assert.Null(state.Message);
            }
        }
    }

    [Fact]
    public void OpenProfileAcceptsRepackedUpdatesAndIsolatesChangesToNativeSources()
    {
        Guid substituted = Guid.NewGuid();
        string parent = Path.Combine(Mods, "Junction", "profile.iroj");
        Directory.CreateDirectory(Path.GetDirectoryName(parent)!);
        const string extraPatch = "# New section\n400160 = CC\n";
        string digest = Digest(Encoding.UTF8.GetBytes(ParentPatch));
        string expanded = Digest(Encoding.UTF8.GetBytes(ParentPatch + extraPatch));
        Dictionary<string, string> libraries = new() { ["content/implemented.dll"] = Digest([12]), ["optional/hidden.dll"] = Digest([23]) };
        CompatibilityProfileAdmission admission = new(null, null)
        {
            SourceProfiles = [new("original", [digest], libraries, [substituted]), new("expanded", [expanded], libraries, [substituted])]
        };
        (CompatibilityRelease release, byte[] archive) = BuildArtifact("2.0.0", admission: admission);
        Directory.CreateDirectory(Index);
        File.WriteAllBytes(Path.Combine(Index, "compatibility-v2.json"), IndexDocument(2, release));
        string archivePath = Path.Combine(root, "compatibility.zip");
        File.WriteAllBytes(archivePath, archive);
        ModPackageInstaller installer = new(ModPackageInstaller.StateDirectoryFor(Mods), Mods, "Classic/en/fixture");
        installer.InstallCompatibility(archivePath, release, TestContext.Current.CancellationToken);
        using ModRuntime runtime = OpenRuntime("Classic");

        Check("2.12", ParentPatch, ModEffectiveStatus.JunctionCompatibilityBlocked);
        Check("2.13", ParentPatch, ModEffectiveStatus.Active, 72);
        Check("2.94", ParentPatch, ModEffectiveStatus.Active, 72, compress: true);
        Check("2.94", ParentPatch + extraPatch, ModEffectiveStatus.Active, 73);
        Check("3.0", ParentPatch + extraPatch, ModEffectiveStatus.Active, 73);
        Check("3.0", ParentPatch, ModEffectiveStatus.Active, library: 92);
        Assert.Contains(Assert.Single(runtime.Catalog.Packages).Compatibility!.Features, feature => feature.UnavailableReason?.Contains("does not match the reviewed input") == true);
        Check("2.13", ParentPatch, ModEffectiveStatus.Active, 72);
        // Once the last compatible parent is gone, the receipt is eligible for cleanup.
        Check("3.0", ParentPatch + extraPatch + "400180 = AB\n", ModEffectiveStatus.JunctionCompatibilityBlocked);

        void Check(string version, string hext, ModEffectiveStatus status, int? enabled = null, byte library = 12, bool compress = false)
        {
            string manifest = $"""
                <ModInfo><ID>{ParentId}</ID><Version>{version}</Version>
                    <Compatibility><Require ModID="{substituted}"/></Compatibility>
                    <LoadLibrary>Content/Implemented.dll</LoadLibrary>
                    <LoadLibrary>Optional/Hidden.dll</LoadLibrary>
                    <ModFolder Folder="Content"/><ModFolder Folder="Optional"/>
                </ModInfo>
                """;
            JunctionImporterTests.WriteArchive(parent, 0x10002, ("mod.xml", 0, Encoding.UTF8.GetBytes(manifest)), ("Content/Implemented.dll", compress ? 1 : 0, compress ? [1, library] : [library]),
                ("Optional/Hidden.dll", 0, [23]), ("Content/example.bin", 0, Encoding.UTF8.GetBytes(version)), ("Content/hext/ff8/en_nv/fixture.hext", 0, Encoding.UTF8.GetBytes(hext)));
            runtime.RequestRefresh();
            Publish(runtime);
            ModEffectiveStatus actual = Assert.Single(runtime.Catalog.Packages).Status;
            Assert.True(status == actual, $"Expected {status} for {version} with library {library}, got {actual}. {string.Join(" ", runtime.Diagnostics.Select(item => item.Message))}");
            Assert.DoesNotContain(runtime.Catalog.Files, file => file.RelativePath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(status == ModEffectiveStatus.Active, runtime.Catalog.Files.Any(file => file.RelativePath == "example.bin"));
            Assert.Equal(enabled == 72, Rules(runtime).AbilityPointCosts.ContainsKey(72));
            Assert.Equal(enabled == 73, Rules(runtime).AbilityPointCosts.ContainsKey(73));
        }
    }

    [Fact]
    public async Task LegacyIndexBootstrapsTheCompleteFeedWithoutLosingOrChangingAPin()
    {
        (CompatibilityRelease first, _) = BuildArtifact("1.0.0");
        (CompatibilityRelease next, _) = BuildArtifact("2.0.0");
        byte[] legacy = IndexDocument(1, first);
        using FixtureServer server = new(legacy, [], legacyOnly: true);
        using HttpClient client = new(server);
        CompatibilityCatalogSnapshot seeded = await OfficialModCatalog.RefreshCompatibilityAsync(Index, client, true, TestContext.Current.CancellationToken);
        Assert.Null(seeded.Error);
        Assert.Contains("compatibility-v2.json", server.RequestLog);
        Assert.Contains("compatibility-v1.json", server.RequestLog);
        string path = Path.Combine(Index, "compatibility-v2.json");
        Assert.Equal(legacy, File.ReadAllBytes(path));
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-1));
        using HttpClient changed = new(new FixtureServer(IndexDocument(2, first with { ManifestSha256 = Digest([99]) }), []));
        CompatibilityCatalogSnapshot rejected = await OfficialModCatalog.RefreshCompatibilityAsync(Index, changed, true, TestContext.Current.CancellationToken);
        Assert.NotNull(rejected.Error);
        Assert.Equal(legacy, File.ReadAllBytes(path));
        using HttpClient expanded = new(new FixtureServer(IndexDocument(2, first, next), []));
        CompatibilityCatalogSnapshot updated = await OfficialModCatalog.RefreshCompatibilityAsync(Index, expanded, true, TestContext.Current.CancellationToken);
        Assert.Null(updated.Error);
        Assert.Equal(2, updated.Components.Count);
        Assert.Equal(2, OfficialModCatalog.ReadCachedCompatibility(Index).Revision);
    }

    [Fact]
    public void SourceProfileAdmissionRejectsAmbiguousSetsAndMixedTrustModels()
    {
        CompatibilitySourceProfile profile = new("original", [Digest([1])], new Dictionary<string, string>(), []);
        CompatibilityProfileAdmission admission = new(null, null) { SourceProfiles = [profile] };
        (CompatibilityRelease release, _) = BuildArtifact("1.0.0", admission: admission);
        foreach (CompatibilityProfileAdmission invalid in new[]
        {
            admission with { SourceProfiles = [] },
            admission with { ParentArchiveSha256 = Digest([2]) },
            admission with { SourceProfiles = [profile, profile with { Id = "clone" }] },
            admission with { SourceProfiles = [profile with { HextSha256 = [] }] },
            admission with { SourceProfiles = [profile with { LibrarySha256 = new Dictionary<string, string> { ["../test.dll"] = Digest([1]) } }] },
            new CompatibilityProfileAdmission(Digest([1]), [])
        })
        {
            Assert.Throws<InvalidDataException>(() => OfficialModCatalog.ParseCompatibility(IndexDocument(1, release with { ProfileAdmission = invalid })));
        }
    }

    [Theory]
    [InlineData("[2.13,)", true)]
    [InlineData("[2.13,]", false)]
    [InlineData("[2.13,2.14)", false)]
    [InlineData("[2.13,2.9]", true)]
    [InlineData("[2.9,2.13]", false)]
    [InlineData("[2.10,2.1]", true)]
    [InlineData("[12345678901234567890,12345678901234567890]", false)]
    [InlineData("[2.1234567890,3]", false)]
    public void ParentVersionsUseBoundedJunctionDecimalConvention(string range, bool valid)
    {
        (CompatibilityRelease release, _) = BuildArtifact("1.0.0");
        byte[] index = IndexDocument(1, release with { Parent = release.Parent with { VersionRange = range } });
        if (valid)
        {
            Assert.Single(OfficialModCatalog.ParseCompatibility(index).Components);
        }
        else
        {
            Assert.Throws<InvalidDataException>(() => OfficialModCatalog.ParseCompatibility(index));
        }
    }

    [Fact]
    public void MissingMemberAndOverridingResourceOnlyDisableTheirDependentFeature()
    {
        WriteParent();
        string parent = Path.Combine(Mods, "Junction", "fixture-parent", "Content");
        string input = Path.Combine(parent, "main", "kernel.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(input)!);
        File.WriteAllBytes(input, [17]);
        (CompatibilityRelease release, byte[] archive) = BuildArtifact("1.0.0", requiresResource: true);
        Directory.CreateDirectory(Index);
        File.WriteAllBytes(Path.Combine(Index, "compatibility-v1.json"), IndexDocument(1, release));
        StageOffline(release, archive);
        using ModRuntime runtime = OpenRuntime("Classic");
        Publish(runtime);
        Assert.Equal(27, Rules(runtime).AbilityPointCosts[72]);
        Assert.Equal(36, Rules(runtime).AbilityPointCosts[73]);

        string competitor = Path.Combine(Mods, "Junction", "aaa-competing-fixture");
        string winning = Path.Combine(competitor, "Content", "direct", "main", "kernel.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(winning)!);
        File.WriteAllText(Path.Combine(competitor, "mod.xml"), "<ModInfo><Name>Competing fixture</Name><ModFolder Folder=\"Content\" /></ModInfo>");
        File.WriteAllBytes(winning, [42]);
        runtime.RequestRefresh();
        Publish(runtime);
        Assert.DoesNotContain(72, Rules(runtime).AbilityPointCosts.Keys);
        Assert.Equal(36, Rules(runtime).AbilityPointCosts[73]);
        Assert.Contains("kernel.bin", runtime.GetBehaviorSettingLockReason(ParentPackageId, "compatibility", "first-feature"));

        Directory.Delete(competitor, recursive: true);
        string patch = Path.Combine(parent, "hext", "ff8", "en_nv", "fixture.hext");
        File.WriteAllText(patch, ParentPatch.Replace("400120 = AB", "400120 = AC", StringComparison.Ordinal));
        runtime.RequestRefresh();
        Publish(runtime);
        Assert.DoesNotContain(72, Rules(runtime).AbilityPointCosts.Keys);
        Assert.Equal(36, Rules(runtime).AbilityPointCosts[73]);
        Assert.Contains("member-0", runtime.GetBehaviorSettingLockReason(ParentPackageId, "compatibility", "first-feature"));
    }

    private string StageOffline(CompatibilityRelease release, byte[] archive)
    {
        string destination = Path.Combine(Compatibility, release.Latest.Artifact.Sha256);
        Directory.CreateDirectory(destination);
        using ZipArchive source = new(new MemoryStream(archive));
        source.ExtractToDirectory(destination);
        JsonElement files = JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(Path.Combine(destination, "mod.manifest.json"))).GetProperty("files");
        File.WriteAllBytes(Path.Combine(destination, "receipt.json"), JsonSerializer.SerializeToUtf8Bytes(new { schemaVersion = 1, release, files }, Json));
        return destination;
    }

    private ModRuntime OpenRuntime(string edition, Func<ModCatalogSnapshot, ModPreparationResult>? prepare = null)
    {
        return new(root, format => format != ModFormat.Junction || edition == "Classic", prepare, watch: false, modsDirectory: Mods, edition: edition, compatibilityCatalogDirectory: Index);
    }

    private static void Publish(ModRuntime runtime)
    {
        Assert.True(runtime.PreparePending(force: true), string.Join("\n", runtime.Diagnostics.Select(diagnostic => diagnostic.Message)));
        Assert.True(runtime.CommitPending());
    }

    private static GuardianForceRules Rules(ModRuntime runtime)
    {
        Assert.True(GuardianForceRules.TryPrepare(runtime.Catalog, out GuardianForceRules rules, out _));
        return rules;
    }

    private void WriteParent(string patch = ParentPatch)
    {
        string directory = Path.Combine(Mods, "Junction", "fixture-parent", "Content", "hext", "ff8", "en_nv");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "fixture.hext"), patch);
        File.WriteAllText(Path.Combine(Mods, "Junction", "fixture-parent", "mod.xml"), $"<ModInfo><ID>{ParentId}</ID><Name>Fixture parent</Name><Version>2.13</Version><ModFolder Folder=\"Content\" /></ModInfo>");
    }

    private static (CompatibilityRelease Release, byte[] Archive) BuildArtifact(string version, bool requiresResource = false, int secondCost = 36, bool decodeDrawPoints = false, bool sharedEvidence = false, bool evidenceOnly = false, bool includeNotice = false, bool noticeOnly = false, bool noticeIsEquivalent = false, bool decodeAngelWing = false, bool conflictNotice = false, CompatibilityProfileAdmission? admission = null, CompatibilitySourceAttribution[]? sourceAttributions = null, UnusedEnemyOpcode? unusedEnemyOpcode = null)
    {
        OfficialModTarget target = new("FFVIII", admission is null ? ["Classic", "Remastered"] : ["Classic"], ["en"]);
        bool profiled = admission?.SourceProfiles is not null;
        CompatibilityParent parent = new("junction", ParentId, profiled ? "[2.13,)" : "[2.13,2.13]");
        using MemoryStream patch = new(Encoding.UTF8.GetBytes(conflictNotice ? ConflictNoticePatch : decodeAngelWing ? AngelWingPatch : decodeDrawPoints ? DrawPatch : ParentPatch));
        JunctionHextDocument document = JunctionHext.Read(patch, "fixture.hext");
        CompatibilitySection[] sections = document.Sections.Take(conflictNotice ? 3 : 2).Select((section, index) => new CompatibilitySection("member-" + index, section.WriteFingerprint, section.DirectiveFingerprint, section.Context)).ToArray();
        string capability = decodeAngelWing ? "native-angel-wing-v1" : decodeDrawPoints ? "native-draw-point-definition-v1" : "native-gf-rules-v1";
        string[] requiredCapabilities = admission is null ? [capability] : [capability, CompatibilityPackages.ProfileAdmissionContract, CompatibilityPackages.SourceLibrariesCapability];
        if (profiled)
        {
            requiredCapabilities = [.. requiredCapabilities, CompatibilityPackages.SourceProfilesCapability];
        }
        if (unusedEnemyOpcode is not null)
        {
            requiredCapabilities = [.. requiredCapabilities, CompatibilityPackages.UnusedEnemyOpcodeCapability];
        }
        if (sourceAttributions is not null)
        {
            requiredCapabilities = [.. requiredCapabilities, CompatibilityPackages.SourceAttributionCapability];
        }
        const string fingerprintFormat = "hext-rva-write-le-v1";
        const string kind = "compatibility";
        Dictionary<string, byte[]> payload = new(StringComparer.Ordinal)
        {
            ["mod.json"] = JsonSerializer.SerializeToUtf8Bytes(new { id = AdapterId, kind, name = "Fixture adapter", package = "Compatibility", description = new { en = "Synthetic compatibility fixture." } }, Json)
        };
        if (!decodeDrawPoints && !decodeAngelWing && !noticeOnly)
        {
            payload["rules/first.json"] = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"abilities":[{"id":72,"apCost":27}]}""");
            payload["rules/second.json"] = JsonSerializer.SerializeToUtf8Bytes(new { schemaVersion = 1, abilities = new[] { new { id = 73, apCost = secondCost } } }, Json);
        }
        payload.Add("compatibility.json", JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = 1,
            id = AdapterId,
            version,
            kind,
            parent,
            targetProfile = JunctionHext.ClassicEnglishNv,
            executableSha256 = NativeFieldRuntimeProfile.FF8EnExecutableHash,
            fingerprintFormat,
            requiredCapabilities,
            profileAdmission = admission,
            sourceAttributions,
            sections,
            features = new object[]
            {
                MakeFeature("first-feature", "First feature", "member-0", "rules/first.json", requiresResource),
                MakeFeature(profiled ? "first-feature" : "second-feature", "Second feature", "member-1", "rules/second.json")
            }.Take(noticeOnly ? 0 : decodeAngelWing ? 1 : 2).Concat(includeNotice ? [new
            {
                unusedEnemyOpcode,
                id = "behavioral-difference",
                name = new { en = "Difference", fr = "Différence" },
                description = new { en = "Selected behavior differs.", fr = "Description locale." },
                requiresAll = unusedEnemyOpcode is null ? sections.Select(section => section.Id).ToArray() : [],
                mount = Array.Empty<object>(),
                defaultEnabled = false,
                reviewedEquivalent = noticeIsEquivalent,
                notice = new { en = "The original source remains read-only.", fr = "Notice locale." }
            }] : [])
        }, Json));
        OfficialModFile[] files = payload.Select(file => new OfficialModFile(file.Key, file.Value.Length, Digest(file.Value), false)).ToArray();
        string engineVersionRange = $"[{EngineBuildMetadata.CompatibilityVersion},)";
        byte[] manifest = JsonSerializer.SerializeToUtf8Bytes(new { schemaVersion = 1, sourceId = OfficialModCatalog.SourceId, componentId = AdapterId, runtimePackageId = $"Memoria/{AdapterId}", version, engineVersionRange, target, files }, Json);
        using MemoryStream output = new();
        using (ZipArchive writer = new(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write(writer, "mod.manifest.json", manifest);
            foreach ((string path, byte[] content) in payload)
            {
                Write(writer, "payload/" + path, content);
            }
        }
        byte[] archive = output.ToArray();
        OfficialModArtifact artifact = new(ArtifactUrl, archive.Length, manifest.Length + payload.Values.Sum(bytes => bytes.Length), Digest(archive));
        OfficialModRelease release = new(version, engineVersionRange, AdapterId + "-v" + version, "Synthetic fixture.", artifact);
        return (new(AdapterId, kind, target, parent, JunctionHext.ClassicEnglishNv, NativeFieldRuntimeProfile.FF8EnExecutableHash, Digest(manifest), fingerprintFormat, requiredCapabilities, sections, release) { ProfileAdmission = admission }, archive);

        object MakeFeature(string id, string name, string section, string path, bool needsResource = false)
        {
            string[] required = admission is not null && section == "member-0" ? []
                : decodeAngelWing || sharedEvidence && section == "member-0" ? [section, "member-1"] : [section];
            return new
            {
                id,
                name = new { en = name },
                description = new { en = "Synthetic feature." },
                requiresAll = required,
                profiles = profiled ? new[] { section == "member-0" ? "original" : "expanded" } : null,
                sourceLibraries = admission is null || sourceAttributions is not null ? null : new[] { section == "member-0" ? "content/implemented.dll" : "optional/hidden.dll" },
                covers = sharedEvidence && section == "member-0" ? new[] { section } : evidenceOnly && section == "member-1" ? [] : null,
                mount = decodeDrawPoints || decodeAngelWing ? [] : new[] { new { contract = capability, path } },
                decode = decodeDrawPoints || decodeAngelWing ? required.Select(member => new { contract = capability, section = member }).ToArray() : [],
                requiresResources = needsResource ? new[] { new { path = "main/kernel.bin", sha256 = Digest([17]) } } : [],
                defaultEnabled = true
            };
        }
    }

    private static byte[] IndexDocument(long revision, params CompatibilityRelease[] components)
    {
        return JsonSerializer.SerializeToUtf8Bytes(new { schemaVersion = 1, sourceId = OfficialModCatalog.SourceId, revision, publishedAt = DateTimeOffset.UtcNow, components }, Json);
    }

    private static void Write(ZipArchive zip, string path, byte[] bytes)
    {
        using Stream output = zip.CreateEntry(path).Open();
        output.Write(bytes);
    }

    private static string Digest(byte[] bytes)
    {
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private sealed class FixtureServer(byte[] catalog, byte[] archive, bool waitOnFirstArtifact = false, bool legacyOnly = false) : HttpMessageHandler
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> requests = new();

        public string RequestLog => string.Join("\n", requests);
        public ManualResetEventSlim FirstDownloadStarted { get; } = new();
        public ManualResetEventSlim FirstDownloadCancelled { get; } = new();
        private int artifactGets;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            requests.Enqueue($"{request.Method} {request.RequestUri}");
            bool isArtifact = request.RequestUri?.AbsoluteUri == ArtifactUrl;
            if (waitOnFirstArtifact && isArtifact && request.Method == HttpMethod.Get && Interlocked.Increment(ref artifactGets) == 1)
            {
                FirstDownloadStarted.Set();
                try
                {
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    FirstDownloadCancelled.Set();
                    throw;
                }
            }
            Uri feed = legacyOnly ? new Uri(OfficialModCatalog.CompatibilityFeed, "compatibility-v1.json") : OfficialModCatalog.CompatibilityFeed;
            byte[]? body = request.RequestUri == feed ? catalog : isArtifact ? archive : null;
            return body is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request }
                : new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request, Content = new ByteArrayContent(body) };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                FirstDownloadStarted.Dispose();
                FirstDownloadCancelled.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
