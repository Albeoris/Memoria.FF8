using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Memoria.FF8.Platform;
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

    [Theory]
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

    private ModRuntime OpenRuntime(string edition)
    {
        return new(root, format => format != ModFormat.Junction || edition == "Classic", watch: false, modsDirectory: Mods, edition: edition, compatibilityCatalogDirectory: Index);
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

    private static (CompatibilityRelease Release, byte[] Archive) BuildArtifact(string version, bool requiresResource = false, int secondCost = 36, bool decodeDrawPoints = false, bool sharedEvidence = false, bool evidenceOnly = false, bool includeNotice = false, bool noticeOnly = false, bool noticeIsEquivalent = false, bool decodeAngelWing = false, bool conflictNotice = false)
    {
        OfficialModTarget target = new("FFVIII", ["Classic", "Remastered"], ["en"]);
        CompatibilityParent parent = new("junction", ParentId, "[2.13,2.13]");
        using MemoryStream patch = new(Encoding.UTF8.GetBytes(conflictNotice ? ConflictNoticePatch : decodeAngelWing ? AngelWingPatch : decodeDrawPoints ? DrawPatch : ParentPatch));
        JunctionHextDocument document = JunctionHext.Read(patch, "fixture.hext");
        CompatibilitySection[] sections = document.Sections.Take(conflictNotice ? 3 : 2).Select((section, index) => new CompatibilitySection("member-" + index, section.WriteFingerprint, section.DirectiveFingerprint, section.Context)).ToArray();
        string capability = decodeAngelWing ? "native-angel-wing-v1" : decodeDrawPoints ? "native-draw-point-definition-v1" : "native-gf-rules-v1";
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
            requiredCapabilities = new[] { capability },
            sections,
            features = new object[]
            {
                MakeFeature("first-feature", "First feature", "member-0", "rules/first.json", requiresResource),
                MakeFeature("second-feature", "Second feature", "member-1", "rules/second.json")
            }.Take(noticeOnly ? 0 : decodeAngelWing ? 1 : 2).Concat(includeNotice ? [new
            {
                id = "behavioral-difference",
                name = new { en = "Difference", fr = "Différence" },
                description = new { en = "Selected behavior differs.", fr = "Description locale." },
                requiresAll = sections.Select(section => section.Id).ToArray(),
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
        return (new(AdapterId, kind, target, parent, JunctionHext.ClassicEnglishNv, NativeFieldRuntimeProfile.FF8EnExecutableHash, Digest(manifest), fingerprintFormat, [capability], sections, release), archive);

        object MakeFeature(string id, string name, string section, string path, bool needsResource = false)
        {
            string[] required = decodeAngelWing || sharedEvidence && section == "member-0" ? [section, "member-1"] : [section];
            return new
            {
                id,
                name = new { en = name },
                description = new { en = "Synthetic feature." },
                requiresAll = required,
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

    private sealed class FixtureServer(byte[] catalog, byte[] archive, bool waitOnFirstArtifact = false) : HttpMessageHandler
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
            byte[]? body = request.RequestUri == OfficialModCatalog.CompatibilityFeed ? catalog : isArtifact ? archive : null;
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
