using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace Memoria.FF8.Mods.Tests;

public sealed partial class ModPackageInstallerTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task DownloadPreviewReadsCatalogPackagesWithoutStaging(bool archive, bool seventhHeaven)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        ModPackageInstaller installer = Installer();
        RemoteModEntry entry = Entry() with { SourceId = seventhHeaven ? SeventhHeavenCatalog.SourceId : RemoteModCatalogAdapter.SourceId };
        string resource = seventhHeaven ? "battle/scene.bin" : "data/a.bin";
        string source = archive ? Iroj(resource: resource) : Zip(("component/mod.xml", Manifest()), ("component/" + resource, "fixture"), ("readme.txt", "notes"));
        ModPackageInstallPlan plan = await installer.ReviewDownloadAsync(source, entry, token);
        Assert.True(plan.CanPreview);
        using ModPreviewDocument preview = await installer.OpenPreviewAsync(plan, token);
        Assert.False(Directory.Exists(State));
        Assert.False(Directory.Exists(Mods));
        await installer.DiscardAsync(plan, token);
        Assert.True(File.Exists(source));
    }

    [Fact]
    public async Task NestedArchiveWaitsForInstallAndRejectsUnmappedPayloadsDuringReview()
    {
        ModPackageInstaller installer = Installer();
        CancellationToken token = TestContext.Current.CancellationToken;
        string source = Zip(("component/mod.iroj", "unopened"), ("readme.txt", "notes"));
        ModPackageInstallPlan plan = await installer.ReviewDownloadAsync(source, Entry(), token);
        Assert.False(plan.CanPreview);
        Assert.EndsWith(".iroj", plan.Destination);
        string extra = Zip(("component/mod.iroj", "unopened"), ("other/data.bin", "unmapped"));
        await Assert.ThrowsAsync<NotSupportedException>(() => installer.ReviewDownloadAsync(extra, Entry(), token));
        Assert.False(Directory.Exists(State));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InventoryChecksWriteTimesWithoutOpeningPayloadFiles(bool archive)
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        ModPackageInstaller installer = Installer();
        string source = archive ? Iroj() : Zip(("mod.xml", Manifest()), ("data/a.bin", "owned"), ("nested/mod.ini", "part of the mod"));
        ModPackageInstallPlan plan = await installer.InspectAsync(source, Entry(), cancellationToken);
        await installer.RequestInstallAsync(plan, cancellationToken: cancellationToken);
        Assert.Null(Assert.Single(installer.RecoverAndApply()).Error);
        Assert.Null(Assert.Single(installer.CompleteStartupApplications([plan.PackageId])).Error);

        string settings = archive ? plan.Destination + ".ini" : Path.Combine(plan.Destination, "mod.ini");
        File.AppendAllText(settings, "\n; user preference\n");
        string payload = archive ? plan.Destination : Path.Combine(plan.Destination, "nested", "mod.ini");
        DateTime original = File.GetLastWriteTimeUtc(payload);
        File.SetLastWriteTimeUtc(payload, original.AddMinutes(1));
        Assert.Throws<InvalidDataException>(() => installer.RequestUninstall(Entry()));
        File.SetLastWriteTimeUtc(payload, original);
        using (FileStream held = new(payload, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            installer.RequestUninstall(Entry());
        }
        Assert.True(installer.GetStatus(Entry())!.PendingRemoval);
    }

    [Fact]
    public async Task ExistingJournalAndReceiptKeepContentVerification()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        ModPackageInstaller installer = Installer();
        string archive = Iroj();
        ModPackageInstallPlan plan = await installer.InspectAsync(archive, Entry(), cancellationToken);
        await installer.RequestInstallAsync(plan, cancellationToken: cancellationToken);
        string path = Assert.Single(Directory.GetFiles(Path.Combine(State, "journals")));
        JsonObject journal = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        Assert.StartsWith("inventory-v1-", journal["Next"]!["PayloadHash"]!.GetValue<string>());
        byte[] bytes = File.ReadAllBytes(archive);
        using IncrementalHash fingerprint = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        fingerprint.AppendData("payload\0"u8);
        fingerprint.AppendData(SHA256.HashData(bytes));
        journal["Next"]!["PayloadHash"] = Convert.ToHexString(fingerprint.GetHashAndReset());
        File.WriteAllText(path, journal.ToJsonString());

        ModPackageInstaller resumed = Installer();
        Assert.Null(Assert.Single(resumed.RecoverAndApply()).Error);
        Assert.Null(Assert.Single(resumed.CompleteStartupApplications([plan.PackageId])).Error);
        DateTime original = File.GetLastWriteTimeUtc(plan.Destination);
        bytes[^1] ^= 1;
        File.WriteAllBytes(plan.Destination, bytes);
        File.SetLastWriteTimeUtc(plan.Destination, original);
        Assert.Throws<InvalidDataException>(() => resumed.RequestUninstall(Entry()));
    }

    [Fact]
    public async Task DifferentInventoryAtSameVersionRequiresExplicitReinstall()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        ModPackageInstaller installer = Installer();
        ModPackageInstallPlan first = await installer.InspectAsync(Zip(("mod.xml", Manifest()), ("a.bin", "first")), Entry(), cancellationToken);
        await installer.RequestInstallAsync(first, cancellationToken: cancellationToken);
        Assert.Null(Assert.Single(installer.RecoverAndApply()).Error);
        Assert.Null(Assert.Single(installer.CompleteStartupApplications([first.PackageId])).Error);
        ModPackageInstallPlan next = await installer.InspectAsync(Zip(("mod.xml", Manifest()), ("a.bin", "replacement")), Entry(), cancellationToken);
        await Assert.ThrowsAsync<InvalidOperationException>(() => installer.RequestInstallAsync(next, cancellationToken: cancellationToken));
        Assert.Equal("first", File.ReadAllText(Path.Combine(first.Destination, "a.bin")));
        await installer.RequestInstallAsync(next, cancellationToken: cancellationToken, reinstall: true);
        Assert.Null(Assert.Single(installer.RecoverAndApply()).Error);
        Assert.Null(Assert.Single(installer.CompleteStartupApplications([next.PackageId])).Error);
        Assert.Equal("replacement", File.ReadAllText(Path.Combine(next.Destination, "a.bin")));
    }
}
