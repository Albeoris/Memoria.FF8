using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;

namespace Memoria.FF8.Mods.Tests;

public sealed partial class ModPackageInstallerTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "mod-install-tests-" + Guid.NewGuid().ToString("N"));
    private readonly Guid id = Guid.NewGuid();
    private string State => Path.Combine(root, "state");
    private string Mods => Path.Combine(root, "Mods");
    private RemoteModEntry Entry(string version = "1.00") => new("synthetic", id, "Fixture", version);
    private ModPackageInstaller Installer(ModPackageInstallLimits? limits = null) => new(State, Mods, "Classic/EN", limits: limits);

    [Fact]
    public void CorruptJournalIsReportedWithoutDiscardingRecoveryData()
    {
        string journals = Path.Combine(State, "journals");
        Directory.CreateDirectory(journals);
        string path = Path.Combine(journals, "invalid.json");
        File.WriteAllText(path, "{\"Schema\":1,\"Next\":null}");
        ModPackageInstallResult result = Assert.Single(Installer().RecoverAndApply());
        Assert.False(result.Installed);
        Assert.Contains("Recovery needed", result.Error!);
        Assert.True(File.Exists(path));
        Assert.False(Directory.Exists(Mods));
    }

    [Fact]
    public async Task MaintenanceDistinguishesLivePreparedAndPendingStagingFromOrphans()
    {
        string state = ModPackageInstaller.StateDirectoryFor(Mods);
        ModPackageInstaller installer = new(state, Mods, "Classic/EN");
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        string orphan = Directory.CreateDirectory(Path.Combine(state, "transactions", Guid.NewGuid().ToString("N"), "previous")).Parent!.FullName;
        string retiredPayload = Path.Combine(orphan, "previous", "obsolete");
        File.WriteAllText(retiredPayload, "old payload");

        ModPackageInstallPlan plan = await installer.InspectAsync(Zip(("mod.xml", Manifest()), ("a.bin", "asset")), Entry(), cancellation);
        string preparing = Assert.Single(Directory.GetDirectories(Path.Combine(state, "prepared")));
        Assert.Equal(orphan, Assert.Single(ModPackageInstaller.InspectRetiredStaging(Mods)));
        Assert.Throws<InvalidOperationException>(() => ModPackageInstaller.WithRetiredStaging(Mods, preparing, () => throw new InvalidDataException("A live inspection was touched.")));

        await installer.RequestInstallAsync(plan, cancellationToken: cancellation);
        Assert.Equal(orphan, Assert.Single(ModPackageInstaller.InspectRetiredStaging(Mods)));
        Assert.True(Assert.Single(installer.RecoverAndApply()).Installed);
        Assert.Equal(orphan, Assert.Single(ModPackageInstaller.InspectRetiredStaging(Mods)));
        Assert.True(Assert.Single(installer.CompleteStartupApplications([plan.PackageId])).Installed);

        ModPackageInstaller.WithRetiredStaging(Mods, orphan, () => File.Delete(retiredPayload));
        Assert.False(File.Exists(retiredPayload));
        Assert.Equal(orphan, Assert.Single(Directory.GetDirectories(Path.Combine(state, "transactions"))));
        Assert.True(File.Exists(Path.Combine(plan.Destination, "a.bin")));
    }

    [Fact]
    public void MalformedRecoveryOwnershipBlocksRetiredStagingCleanup()
    {
        string state = ModPackageInstaller.StateDirectoryFor(Mods);
        string orphan = Directory.CreateDirectory(Path.Combine(state, "transactions", Guid.NewGuid().ToString("N"))).FullName;
        string recovery = Directory.CreateDirectory(Path.Combine(state, "journals")).FullName;
        File.WriteAllText(Path.Combine(recovery, "unknown.json"), "{\"Schema\":1,\"Next\":null}");

        Assert.Throws<InvalidDataException>(() => ModPackageInstaller.InspectRetiredStaging(Mods));
        Assert.Throws<InvalidDataException>(() => ModPackageInstaller.WithRetiredStaging(Mods, orphan, () => throw new IOException("Removal must never run.")));
        Assert.True(Directory.Exists(orphan));
    }

    [Fact]
    public async Task InstallDefersUntilStartupAndKeepsConditionalFolders()
    {
        ModPackageInstaller installer = Installer();
        string xml = Manifest("1.0", "<ConfigOption><ID>alternate</ID><Name>Alternate</Name><Type>Bool</Type><Default>0</Default></ConfigOption><ModFolder Folder=\"first\" /><ModFolder Folder=\"second\" ActiveWhen=\"alternate = 1\" />");
        string zip = Zip(("wrapper/mod.xml", xml), ("wrapper/first/data/a.bin", "old"), ("wrapper/second/data/a.bin", "alternate"));
        ModPackageInstallPlan plan = await installer.InspectAsync(zip, Entry(), cancellationToken: TestContext.Current.CancellationToken);
        ModPackageInstallResult pending = await installer.RequestInstallAsync(plan, false, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(pending.RestartRequired);
        Assert.False(Directory.Exists(plan.Destination));
        Assert.True(Assert.Single(Installer().RecoverAndApply()).Installed);
        Assert.True(Installer().GetStatus(Entry())!.Installed);
        Assert.False(Installer().GetStatus(Entry())!.RestartRequired);
        Assert.Single(Directory.GetFiles(Path.Combine(State, "journals"), "*.json"));
        Assert.Equal("alternate", File.ReadAllText(Path.Combine(plan.Destination, "second/data/a.bin")));
        Assert.Contains("enabled=0", File.ReadAllText(Path.Combine(plan.Destination, "mod.ini")));
        Assert.True(Assert.Single(Installer().CompleteStartupApplications([plan.PackageId])).Installed);
        Assert.True(Installer().GetStatus(Entry())!.Installed);
        Assert.Empty(Installer().RecoverAndApply());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NewJunctionPackagePublishesItsSettingsWithThePayloadWhileReadersAreActive(bool archive)
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        ModPackageInstaller installer = Installer();
        string source = archive ? Iroj() : Zip(("mod.xml", Manifest()), ("a.bin", "owned"));
        ModPackageInstallPlan plan = await installer.InspectAsync(source, Entry(), cancellationToken);
        using ModDirectoryResourceLease reader = ModDirectoryResourceLease.Acquire(Mods, requestWriter: false);
        await installer.RequestInstallAsync(plan, autoEnableNewMods: false, cancellationToken);
        using (ModDirectoryResourceLease publisher = ModDirectoryResourceLease.Acquire(Mods, requestWriter: true, retainStartupForReader: true))
        {
            Assert.False(publisher.IsWriter);
            Assert.True(installer.ApplyNewInstallations());
            Assert.False(installer.ApplyNewInstallations());
        }

        using ModRuntime runtime = new(root, watch: false, modsDirectory: Mods);
        Assert.True(runtime.PreparePending(force: true));
        Assert.True(runtime.CommitPending());
        ModPackage package = Assert.Single(runtime.InstalledPackages);
        Assert.Equal(ModEffectiveStatus.Disabled, package.Status);
        Assert.True(installer.GetStatus(Entry())!.CanUninstall);
        installer.RequestUninstall(Entry());
        using (ModDirectoryResourceLease publisher = ModDirectoryResourceLease.Acquire(Mods, requestWriter: true, retainStartupForReader: true))
        {
            Assert.False(publisher.IsWriter);
            Assert.False(installer.ApplyNewInstallations());
        }
        Assert.True(installer.GetStatus(Entry())!.PendingRemoval);
        Assert.True(archive ? File.Exists(plan.Destination) : Directory.Exists(plan.Destination));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LiveArchiveInstallationRecoversOnEitherSideOfPublication(bool moved)
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        ModPackageInstaller installer = Installer();
        ModPackageInstallPlan plan = await installer.InspectAsync(Iroj(), Entry(), cancellationToken);
        await installer.RequestInstallAsync(plan, autoEnableNewMods: false, cancellationToken);
        string journalPath = Directory.GetFiles(Path.Combine(State, "journals")).Single();
        JsonObject journal = JsonNode.Parse(File.ReadAllText(journalPath))!.AsObject();
        string transaction = Path.Combine(State, "transactions", Guid.Parse(journal["TransactionId"]!.GetValue<string>()).ToString("N"));
        journal["Phase"] = "OldMoved";
        journal["LiveAddition"] = true;
        File.WriteAllText(journalPath, journal.ToJsonString());
        Directory.CreateDirectory(Path.GetDirectoryName(plan.Destination)!);
        File.WriteAllText(plan.Destination + ".ini", journal["Settings"]!.GetValue<string>());
        if (moved)
        {
            string receipts = Path.Combine(State, "receipts");
            Directory.CreateDirectory(receipts);
            File.WriteAllText(Path.Combine(receipts, Path.GetFileName(journalPath)), journal["Next"]!.ToJsonString());
            File.Move(Path.Combine(transaction, "content.iroj"), plan.Destination);
        }

        using ModDirectoryResourceLease reader = ModDirectoryResourceLease.Acquire(Mods, requestWriter: false);
        using ModDirectoryResourceLease publisher = ModDirectoryResourceLease.Acquire(Mods, requestWriter: true, retainStartupForReader: true);
        Assert.False(publisher.IsWriter);
        Assert.True(installer.ApplyNewInstallations());
        Assert.False(installer.ApplyNewInstallations());
        Assert.True(installer.GetStatus(Entry())!.Installed);
        Assert.Contains("enabled=0", File.ReadAllText(plan.Destination + ".ini"));
        Assert.False(File.Exists(journalPath));
    }

    [Fact]
    public async Task UninstallWaitsForStartupAndAllowsReinstall()
    {
        ModPackageInstaller installer = Installer();
        string zip = Zip(("mod.xml", Manifest()), ("a.bin", "owned"));
        ModPackageInstallPlan plan = await installer.InspectAsync(zip, Entry(), TestContext.Current.CancellationToken);
        await installer.RequestInstallAsync(plan, cancellationToken: TestContext.Current.CancellationToken);
        installer.RecoverAndApply();
        installer.CompleteStartupApplications([plan.PackageId]);
        Assert.True(installer.GetStatus(Entry())!.CanUninstall);
        installer.RequestUninstall(Entry());
        Assert.True(Directory.Exists(plan.Destination));
        Assert.True(installer.GetStatus(Entry())!.PendingRemoval);
        ModPackageInstallPlan blocked = await installer.InspectAsync(zip, Entry(), TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<InvalidOperationException>(() => installer.RequestInstallAsync(blocked, cancellationToken: TestContext.Current.CancellationToken));
        await installer.DiscardAsync(blocked, TestContext.Current.CancellationToken);
        ModPackageInstallResult removed = Assert.Single(Installer().RecoverAndApply());
        Assert.Null(removed.Error);
        Assert.False(removed.Installed);
        Assert.False(Directory.Exists(plan.Destination));
        Assert.Null(Installer().GetStatus(Entry()));
        Assert.Empty(Installer().RecoverAndApply());
        ModPackageInstallPlan again = await installer.InspectAsync(zip, Entry(), TestContext.Current.CancellationToken);
        await installer.RequestInstallAsync(again, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(Assert.Single(installer.RecoverAndApply()).Installed);
        installer.CompleteStartupApplications([again.PackageId]);
        Assert.True(installer.GetStatus(Entry())!.Installed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UninstallPreservesLocallyChangedFiles(bool afterRequest)
    {
        ModPackageInstaller installer = Installer();
        ModPackageInstallPlan plan = await installer.InspectAsync(Zip(("mod.xml", Manifest()), ("a.bin", "owned")), Entry(), TestContext.Current.CancellationToken);
        await installer.RequestInstallAsync(plan, cancellationToken: TestContext.Current.CancellationToken);
        installer.RecoverAndApply();
        installer.CompleteStartupApplications([plan.PackageId]);
        if (afterRequest)
        {
            installer.RequestUninstall(Entry());
        }
        File.WriteAllText(Path.Combine(plan.Destination, "personal.txt"), "preserve");
        if (afterRequest)
        {
            Assert.Contains("Removal needs attention", Assert.Single(installer.RecoverAndApply()).Error!);
            Assert.True(installer.GetStatus(Entry())!.PendingRemoval);
        }
        else
        {
            Assert.Throws<InvalidDataException>(() => installer.RequestUninstall(Entry()));
        }
        Assert.Equal("preserve", File.ReadAllText(Path.Combine(plan.Destination, "personal.txt")));
        Assert.Equal("owned", File.ReadAllText(Path.Combine(plan.Destination, "a.bin")));
    }

    [Fact]
    public void UninstallDoesNotDeleteManualInstallations()
    {
        string manual = Path.Combine(Mods, "Junction", "manual");
        Directory.CreateDirectory(manual);
        File.WriteAllText(Path.Combine(manual, "mod.xml"), Manifest());
        Assert.Throws<InvalidOperationException>(() => Installer().RequestUninstall(Entry()));
        Assert.True(File.Exists(Path.Combine(manual, "mod.xml")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UninstallRecoversInterruptedMoveAndPartialCleanup(bool partialCleanup)
    {
        ModPackageInstaller installer = Installer();
        ModPackageInstallPlan plan = await installer.InspectAsync(Zip(("mod.xml", Manifest()), ("a.bin", "owned")), Entry(), TestContext.Current.CancellationToken);
        await installer.RequestInstallAsync(plan, cancellationToken: TestContext.Current.CancellationToken);
        installer.RecoverAndApply();
        installer.CompleteStartupApplications([plan.PackageId]);
        installer.RequestUninstall(Entry());
        string journalPath = Directory.GetFiles(Path.Combine(State, "removals")).Single();
        JsonObject journal = JsonNode.Parse(File.ReadAllText(journalPath))!.AsObject();
        string discarded = Path.Combine(State, "removed", Guid.Parse(journal["TransactionId"]!.GetValue<string>()).ToString("N"));
        Directory.CreateDirectory(Path.GetDirectoryName(discarded)!);
        Directory.Move(plan.Destination, discarded);
        if (partialCleanup)
        {
            journal["Phase"] = "Removed";
            File.WriteAllText(journalPath, journal.ToJsonString());
            File.Delete(Path.Combine(discarded, "a.bin"));
        }
        Assert.Null(Assert.Single(Installer().RecoverAndApply()).Error);
        Assert.False(Directory.Exists(discarded));
        Assert.Null(Installer().GetStatus(Entry()));
        Assert.Empty(Installer().RecoverAndApply());
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("/escape")]
    [InlineData("C:/escape")]
    [InlineData("CON.txt")]
    [InlineData("file:stream")]
    [InlineData("dir./a")]
    public async Task RejectsUnsafeWrapperPaths(string unsafePath)
    {
        string zip = Zip(("mod.xml", Manifest()), (unsafePath, "bad"));
        await Assert.ThrowsAsync<InvalidDataException>(() => Installer().InspectAsync(zip, Entry(), cancellationToken: TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(Mods));
    }

    [Theory]
    [InlineData("data/A.bin", "data/a.bin")]
    [InlineData("DATA/a.bin", "data/b.bin")]
    [InlineData("data/a.bin", "data/a.bin")]
    public async Task RejectsCaseAndDuplicateCollisions(string first, string second)
    {
        await Assert.ThrowsAsync<InvalidDataException>(() => Installer().InspectAsync(Zip(("mod.xml", Manifest()), (first, "a"), (second, "b")), Entry(), cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RejectsWrongPinnedIdentityAndRequiresApprovalForVersionMismatch()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        ModPackageInstaller installer = Installer();
        RemoteModEntry entry = Entry();
        Guid other = Guid.NewGuid();
        InvalidDataException mismatch = await Assert.ThrowsAsync<InvalidDataException>(() => installer.InspectAsync(Zip(("mod.xml", Manifest())), entry with { Id = other }, token));
        Assert.Equal($"Package GUID {entry.Id} does not match catalog GUID {other}.", mismatch.Message);
        ModPackageInstallPlan first = await installer.InspectAsync(Zip(("mod.xml", Manifest())), entry, token);
        Assert.Null(first.VersionWarning);
        await installer.RequestInstallAsync(first, cancellationToken: token);
        installer.RecoverAndApply();
        installer.CompleteStartupApplications([first.PackageId]);

        ModPackageInstallPlan plan = await installer.InspectAsync(Zip(("mod.xml", Manifest("2"))), entry, token);
        Assert.Equal($"The catalog lists version {entry.Version}, but the downloaded package contains version 2.", plan.VersionWarning);
        await Assert.ThrowsAsync<InvalidOperationException>(() => installer.RequestInstallAsync(plan, cancellationToken: token));
        await installer.RequestInstallAsync(plan, cancellationToken: token, allowVersionMismatch: true);
        Assert.Equal("2", Assert.Single(installer.RecoverAndApply()).Version);
        Assert.Equal("2", installer.GetStatus(entry)!.Version);
    }

    [Fact]
    public async Task InstallingWithVersionMismatchPreservesCompatibilityRules()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        ModPackageInstaller installer = Installer();
        RemoteModEntry entry = Entry();
        Guid conflictingMod = Guid.NewGuid();
        string compatibility = $"<Compatibility><Forbid ModID=\"{conflictingMod}\">Other mod</Forbid></Compatibility>";
        ModPackageInstallPlan plan = await installer.InspectAsync(Zip(("mod.xml", Manifest("2", compatibility))), entry, token);
        Assert.NotNull(plan.VersionWarning);
        await installer.RequestInstallAsync(plan, cancellationToken: token, allowVersionMismatch: true);
        Assert.True(Assert.Single(installer.RecoverAndApply()).Installed);
        Assert.Equal(conflictingMod, Assert.Single(JunctionModImporter.Open(plan.Destination).Manifest.ForbiddenMods));
    }

    [Fact]
    public async Task RejectsAmbiguousComponentsAndExpansion()
    {
        await Assert.ThrowsAsync<NotSupportedException>(() => Installer().InspectAsync(Zip(("one/mod.xml", Manifest()), ("two/mod.xml", Manifest())), Entry(), cancellationToken: TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<InvalidDataException>(() => Installer(new(ExpandedBytes: 64)).InspectAsync(Zip(("mod.xml", Manifest()), ("data/a.bin", new string('a', 256))), Entry(), cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ManualIdentityDoesNotAuthorizeOverwrite()
    {
        string manual = Path.Combine(Mods, "Junction", "manual");
        Directory.CreateDirectory(manual);
        File.WriteAllText(Path.Combine(manual, "mod.xml"), Manifest());
        File.WriteAllText(Path.Combine(manual, "a.bin"), "manual");
        ModPackageInstaller installer = Installer();
        ModPackageInstallPlan plan = await installer.InspectAsync(Zip(("mod.xml", Manifest()), ("a.bin", "new")), Entry(), cancellationToken: TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<InvalidDataException>(() => installer.RequestInstallAsync(plan, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal("manual", File.ReadAllText(Path.Combine(manual, "a.bin")));
    }

    [Fact]
    public async Task UpdatePreservesSettingsAndRejectedUpdateRestoresOldPayloadAndReceipt()
    {
        ModPackageInstaller installer = Installer();
        ModPackageInstallPlan first = await installer.InspectAsync(Zip(("mod.xml", Manifest()), ("a.bin", "old")), Entry(), cancellationToken: TestContext.Current.CancellationToken);
        await installer.RequestInstallAsync(first, cancellationToken: TestContext.Current.CancellationToken);
        installer.RecoverAndApply();
        installer.CompleteStartupApplications([first.PackageId]);
        File.WriteAllText(Path.Combine(first.Destination, "mod.ini"), "enabled=0\npriority=19\n");
        ModPackageInstallPlan next = await installer.InspectAsync(Zip(("mod.xml", Manifest("2")), ("a.bin", "new")), Entry("2"), cancellationToken: TestContext.Current.CancellationToken);
        await installer.RequestInstallAsync(next, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("old", File.ReadAllText(Path.Combine(first.Destination, "a.bin")));
        Installer().RecoverAndApply();
        Assert.Equal("new", File.ReadAllText(Path.Combine(first.Destination, "a.bin")));
        Assert.Contains("priority=19", File.ReadAllText(Path.Combine(first.Destination, "mod.ini")));
        Assert.False(Assert.Single(Installer().CompleteStartupApplications([])).Installed);
        Assert.Equal("old", File.ReadAllText(Path.Combine(first.Destination, "a.bin")));
        Assert.Equal("1.0", Installer().GetStatus(Entry())!.Version);
        Assert.Empty(Installer().RecoverAndApply());
    }

    [Fact]
    public async Task StartupStopsWhenManagedPayloadOrSettingsChanged()
    {
        ModPackageInstaller installer = Installer();
        ModPackageInstallPlan first = await installer.InspectAsync(Zip(("mod.xml", Manifest()), ("a.bin", "old")), Entry(), cancellationToken: TestContext.Current.CancellationToken);
        await installer.RequestInstallAsync(first, cancellationToken: TestContext.Current.CancellationToken);
        installer.RecoverAndApply();
        installer.CompleteStartupApplications([first.PackageId]);
        ModPackageInstallPlan next = await installer.InspectAsync(Zip(("mod.xml", Manifest("2")), ("a.bin", "new")), Entry("2"), cancellationToken: TestContext.Current.CancellationToken);
        await installer.RequestInstallAsync(next, cancellationToken: TestContext.Current.CancellationToken);
        File.WriteAllText(Path.Combine(first.Destination, "mod.ini"), "enabled=0\n");
        ModPackageInstallResult result = Assert.Single(Installer().RecoverAndApply());
        Assert.False(result.Installed);
        Assert.Contains("settings changed", result.Error!);
        Assert.Equal("old", File.ReadAllText(Path.Combine(first.Destination, "a.bin")));
    }

    [Theory]
    [InlineData("old-move")]
    [InlineData("new-move")]
    [InlineData("receipt")]
    public async Task StartupRecoveryIsIdempotentAcrossRenameAndReceiptBoundaries(string point)
    {
        ModPackageInstaller installer = Installer();
        ModPackageInstallPlan first = await installer.InspectAsync(Zip(("mod.xml", Manifest()), ("a.bin", "old")), Entry(), cancellationToken: TestContext.Current.CancellationToken);
        await installer.RequestInstallAsync(first, cancellationToken: TestContext.Current.CancellationToken);
        installer.RecoverAndApply();
        installer.CompleteStartupApplications([first.PackageId]);
        ModPackageInstallPlan next = await installer.InspectAsync(Zip(("mod.xml", Manifest("2")), ("a.bin", "new")), Entry("2"), cancellationToken: TestContext.Current.CancellationToken);
        await installer.RequestInstallAsync(next, cancellationToken: TestContext.Current.CancellationToken);
        string journalPath = Directory.GetFiles(Path.Combine(State, "journals")).Single();
        JsonObject journal = JsonNode.Parse(File.ReadAllText(journalPath))!.AsObject();
        string transaction = Path.Combine(State, "transactions", Guid.Parse(journal["TransactionId"]!.GetValue<string>()).ToString("N"));
        Directory.Move(first.Destination, Path.Combine(transaction, "previous"));
        if (point != "old-move")
        {
            Directory.Move(Path.Combine(transaction, "content"), first.Destination);
            File.WriteAllText(Path.Combine(first.Destination, "mod.ini"), journal["Settings"]!.GetValue<string>());
            journal["Phase"] = point == "receipt" ? "NewMoved" : "OldMoved";
            File.WriteAllText(journalPath, journal.ToJsonString());
        }
        if (point == "receipt")
        {
            File.WriteAllText(Directory.GetFiles(Path.Combine(State, "receipts")).Single(), journal["Next"]!.ToJsonString());
        }
        Assert.True(Assert.Single(Installer().RecoverAndApply()).Installed);
        Assert.True(Assert.Single(Installer().RecoverAndApply()).Installed);
        Installer().CompleteStartupApplications([next.PackageId]);
        Assert.Empty(Installer().RecoverAndApply());
        Assert.Equal("2", Installer().GetStatus(Entry())!.Version);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetainsDirectAndWrappedIrojWithoutFlattening(bool wrapped)
    {
        string path = Iroj();
        if (wrapped)
        {
            string outer = Zip(("readme.txt", "fixture"));
            using (ZipArchive zip = ZipFile.Open(outer, ZipArchiveMode.Update))
            {
                zip.CreateEntryFromFile(path, "nested/payload.iroj");
            }
            path = outer;
        }
        ModPackageInstaller installer = Installer();
        ModPackageInstallPlan plan = await installer.InspectAsync(path, Entry(), cancellationToken: TestContext.Current.CancellationToken);
        await installer.RequestInstallAsync(plan, false, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(File.Exists(plan.Destination));
        Assert.True(Assert.Single(Installer().RecoverAndApply()).Installed);
        Assert.True(File.Exists(plan.Destination));
        Assert.Equal(2, new JunctionArchive(plan.Destination).Entries.Count);
        Assert.Contains("enabled=0", File.ReadAllText(plan.Destination + ".ini"));
        Installer().CompleteStartupApplications([plan.PackageId]);
    }

    [Fact]
    public async Task RejectsLinkEntriesAndUnknownCodeEvenWhenUnselected()
    {
        string path = Zip(("mod.xml", Manifest()), ("link", "target"));
        using (ZipArchive zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            zip.GetEntry("link")!.ExternalAttributes = unchecked((int)0xa1ff0000);
        }
        await Assert.ThrowsAsync<InvalidDataException>(() => Installer().InspectAsync(path, Entry(), cancellationToken: TestContext.Current.CancellationToken));
        string manifest = Manifest(extra: "<ModFolder Folder=\"off\" ActiveWhen=\"0\" />");
        await Assert.ThrowsAsync<NotSupportedException>(() => Installer().InspectAsync(Zip(("mod.xml", manifest), ("off/a.hext", "unknown")), Entry(), cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ChangedManagedPayloadCannotBeUpdated()
    {
        ModPackageInstaller installer = Installer();
        ModPackageInstallPlan first = await installer.InspectAsync(Zip(("mod.xml", Manifest()), ("a.bin", "old")), Entry(), cancellationToken: TestContext.Current.CancellationToken);
        await installer.RequestInstallAsync(first, cancellationToken: TestContext.Current.CancellationToken);
        installer.RecoverAndApply();
        installer.CompleteStartupApplications([first.PackageId]);
        File.WriteAllText(Path.Combine(first.Destination, "a.bin"), "local changes");
        ModPackageInstallPlan next = await installer.InspectAsync(Zip(("mod.xml", Manifest("2")), ("a.bin", "new")), Entry("2"), cancellationToken: TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<InvalidDataException>(() => installer.RequestInstallAsync(next, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal("local changes", File.ReadAllText(Path.Combine(first.Destination, "a.bin")));
    }

    [Fact]
    public void NoManagedStateDoesNotCreateOperationalDirectories()
    {
        Assert.Empty(Installer().RecoverAndApply());
        Assert.Empty(Installer().CompleteStartupApplications([]));
        Assert.False(Directory.Exists(State));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task StartupForgetsADeletedManagedInstallationWithoutRestoringIt(bool validated, bool completeValidation)
    {
        ModPackageInstaller installer = Installer();
        ModPackageInstallPlan plan = await installer.InspectAsync(Zip(("mod.xml", Manifest()), ("a.bin", "old")), Entry(), cancellationToken: TestContext.Current.CancellationToken);
        await installer.RequestInstallAsync(plan, cancellationToken: TestContext.Current.CancellationToken);
        installer.RecoverAndApply();
        if (validated)
        {
            installer.CompleteStartupApplications([plan.PackageId]);
        }
        Directory.Delete(plan.Destination, true);
        Assert.Null(installer.GetStatus(Entry()));
        ModPackageInstallResult removed = Assert.Single(completeValidation ? Installer().CompleteStartupApplications([plan.PackageId]) : Installer().RecoverAndApply());
        Assert.False(removed.Installed);
        Assert.Null(removed.Error);
        Assert.Empty(Directory.GetFiles(Path.Combine(State, "receipts")));
        Assert.Empty(Directory.GetFiles(Path.Combine(State, "journals")));
        Assert.Empty(Installer().RecoverAndApply());
        Assert.False(Directory.Exists(plan.Destination));
    }

    [Fact]
    public async Task RejectsUnexpectedWrapperPayloadAndBadCrc()
    {
        await Assert.ThrowsAsync<NotSupportedException>(() => Installer().InspectAsync(Zip(("wrapper/mod.xml", Manifest()), ("wrapper/a.bin", "a"), ("helper.exe", "code")), Entry(), cancellationToken: TestContext.Current.CancellationToken));
        string path = Zip(("mod.xml", Manifest()), ("a.bin", "payload"));
        byte[] bytes = File.ReadAllBytes(path);
        for (int index = 0; index + 46 < bytes.Length; index++)
        {
            if (bytes.AsSpan(index, 4).SequenceEqual(new byte[] { 0x50, 0x4b, 0x01, 0x02 }))
            {
                bytes[index + 16] ^= 1;
            }
        }
        for (int index = 0; index + 30 < bytes.Length; index++)
        {
            if (bytes.AsSpan(index, 4).SequenceEqual(new byte[] { 0x50, 0x4b, 0x03, 0x04 }))
            {
                bytes[index + 14] ^= 1;
            }
        }
        File.WriteAllBytes(path, bytes);
        await Assert.ThrowsAsync<InvalidDataException>(() => Installer().InspectAsync(path, Entry(), cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task DiscardDeletesOnlyItsUncommittedInspection()
    {
        ModPackageInstaller installer = Installer();
        ModPackageInstallPlan first = await installer.InspectAsync(Zip(("mod.xml", Manifest()), ("a.bin", "first")), Entry(), cancellationToken: TestContext.Current.CancellationToken);
        ModPackageInstallPlan second = await installer.InspectAsync(Zip(("mod.xml", Manifest()), ("a.bin", "second")), Entry(), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(2, Directory.GetDirectories(Path.Combine(State, "prepared")).Length);
        await installer.DiscardAsync(first, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Single(Directory.GetDirectories(Path.Combine(State, "prepared")));
        await installer.RequestInstallAsync(second, cancellationToken: TestContext.Current.CancellationToken);
        await installer.DiscardAsync(second, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Single(Directory.GetFiles(Path.Combine(State, "journals")));
        Assert.True(Assert.Single(Installer().RecoverAndApply()).Installed);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ReinstallationAfterManualDeletionStartsFresh(bool archive, bool accept)
    {
        ModPackageInstaller installer = Installer();
        string source = archive ? Iroj() : Zip(("mod.xml", Manifest()), ("a.bin", "old"));
        ModPackageInstallPlan first = await installer.InspectAsync(source, Entry(), cancellationToken: TestContext.Current.CancellationToken);
        ModPackageInstallResult firstPending = await installer.RequestInstallAsync(first, false, cancellationToken: TestContext.Current.CancellationToken);
        installer.RecoverAndApply();
        installer.CompleteStartupApplications([first.PackageId]);
        string settingsPath = archive ? first.Destination + ".ini" : Path.Combine(first.Destination, "mod.ini");
        File.WriteAllText(settingsPath, "enabled=0\npriority=17\n");
        if (archive)
        {
            File.Delete(first.Destination);
        }
        else
        {
            Directory.Delete(first.Destination, true);
        }
        Assert.Null(installer.GetStatus(Entry()));
        ModPackageInstallPlan reinstall = await installer.InspectAsync(source, Entry(), cancellationToken: TestContext.Current.CancellationToken);
        ModPackageInstallResult pending = await installer.RequestInstallAsync(reinstall, false, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(firstPending.InstallationId, pending.InstallationId);
        Assert.True(pending.RestartRequired);
        Assert.True(Assert.Single(Installer().RecoverAndApply()).Installed);
        ModPackageInstallResult completion = Assert.Single(Installer().CompleteStartupApplications(accept ? [first.PackageId] : []));
        Assert.Equal(accept, completion.Installed);
        ModPackageInstallResult? status = Installer().GetStatus(Entry());
        if (accept)
        {
            Assert.True(status?.Installed);
            Assert.Equal(pending.InstallationId, status?.InstallationId);
            Assert.DoesNotContain("priority=17", File.ReadAllText(settingsPath));
        }
        else
        {
            Assert.False(status?.Installed);
            Assert.NotNull(status?.LastChangeError);
            Assert.False(File.Exists(settingsPath));
        }
        Assert.Empty(Installer().RecoverAndApply());
    }

    private string Iroj(string version = "1.0", string resource = "data/a.bin")
    {
        Directory.CreateDirectory(root);
        string path = Path.Combine(root, Guid.NewGuid().ToString("N") + ".download");
        (string Name, byte[] Content)[] files = [("mod.xml", Encoding.UTF8.GetBytes(Manifest(version))), (resource, "fixture"u8.ToArray())];
        using FileStream stream = File.Create(path);
        using BinaryWriter writer = new(stream, Encoding.Unicode);
        writer.Write(0x534f5249);
        writer.Write(0x10002);
        writer.Write(0);
        writer.Write(16);
        writer.Write(files.Length);
        long offset = 20 + files.Sum(file => 20 + Encoding.Unicode.GetByteCount(file.Name));
        foreach ((string name, byte[] content) in files)
        {
            byte[] encoded = Encoding.Unicode.GetBytes(name);
            writer.Write((ushort)(20 + encoded.Length));
            writer.Write((ushort)encoded.Length);
            writer.Write(encoded);
            writer.Write(0);
            writer.Write(offset);
            writer.Write(content.Length);
            offset += content.Length;
        }
        foreach ((string _, byte[] content) in files)
        {
            writer.Write(content);
        }
        return path;
    }

    private string Manifest(string version = "1.0", string extra = "") => $"<ModInfo><ID>{id}</ID><Name>Fixture</Name><Version>{version}</Version>{extra}</ModInfo>";

    private string Zip(params (string Path, string Content)[] files)
    {
        Directory.CreateDirectory(root);
        string path = Path.Combine(root, Guid.NewGuid().ToString("N") + ".download");
        using ZipArchive zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach ((string name, string content) in files)
        {
            using StreamWriter writer = new(zip.CreateEntry(name).Open(), Encoding.UTF8);
            writer.Write(content);
        }
        return path;
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, true);
        }
    }
}
