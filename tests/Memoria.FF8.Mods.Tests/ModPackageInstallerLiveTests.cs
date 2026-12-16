namespace Memoria.FF8.Mods.Tests;

public sealed partial class ModPackageInstallerTests
{
    [Fact]
    public void PollingPublicationAndTransactionMarkersHandlesAbsenceWithoutExceptions()
    {
        string path = Path.Combine(State, "marker");
        int thread = Environment.CurrentManagedThreadId;
        int missing = 0;
        void Observe(object? sender, System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs args)
        {
            if (Environment.CurrentManagedThreadId == thread && args.Exception is FileNotFoundException or DirectoryNotFoundException)
            {
                missing++;
            }
        }

        AppDomain.CurrentDomain.FirstChanceException += Observe;
        try
        {
            Assert.Null(ModRuntime.ReadPublicationMarkerFile(path));
            Directory.CreateDirectory(State);
            Assert.Null(ModRuntime.ReadTransactionMarkerFile(path));
            File.WriteAllText(path, "first\nsecond");
            Assert.Equal("first", ModRuntime.ReadPublicationMarkerFile(path));
            Assert.Equal("first\nsecond", ModRuntime.ReadTransactionMarkerFile(path));
            if (OperatingSystem.IsWindows())
            {
                using FileStream exclusive = new(path, FileMode.Open, FileAccess.Read, FileShare.None);
                Assert.ThrowsAny<IOException>(() => ModRuntime.ReadPublicationMarkerFile(path));
                Assert.ThrowsAny<IOException>(() => ModRuntime.ReadTransactionMarkerFile(path));
            }
            File.Delete(path);
            Assert.Null(ModRuntime.ReadPublicationMarkerFile(path));
            Assert.Null(ModRuntime.ReadTransactionMarkerFile(path));
        }
        finally
        {
            AppDomain.CurrentDomain.FirstChanceException -= Observe;
        }
        Assert.Equal(0, missing);
    }

    [Fact]
    public async Task WindowsStatusRetriesAFileTemporarilyHeldDuringPublication()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Exercises Windows metadata sharing violations.");
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        ModPackageInstaller installer = Installer();
        ModPackageInstallPlan plan = await installer.InspectAsync(Zip(("mod.xml", Manifest())), Entry(), cancellation);
        await installer.RequestInstallAsync(plan, cancellationToken: cancellation);
        string journal = Assert.Single(Directory.GetFiles(Path.Combine(State, "journals")));
        using FileStream publication = new(journal, FileMode.Open, FileAccess.Read, FileShare.None);
        TaskCompletionSource reading = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<ModPackageInstallResult?> status = Task.Run(() =>
        {
            reading.SetResult();
            return installer.GetStatus(Entry());
        }, cancellation);
        await reading.Task.WaitAsync(cancellation);
        await Task.Delay(20, cancellation);
        publication.Dispose();
        Assert.True((await status)?.RestartRequired);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LiveChangesKeepIndependentLazyReadersAndReclaimRetiredGenerations(bool archive)
    {
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        ModPackageInstaller installer = new(ModPackageInstaller.StateDirectoryFor(Mods), Mods, "Classic/EN");
        using ModDirectoryResourceLease firstRuntime = ModDirectoryResourceLease.Acquire(Mods, requestWriter: false, generationReader: true);
        using ModDirectoryResourceLease secondRuntime = ModDirectoryResourceLease.Acquire(Mods, requestWriter: false, generationReader: true);
        using ModPackageReadGenerations firstReader = new();
        using ModPackageReadGenerations secondReader = new();
        string Payload(string version) => archive ? Iroj(version) : Zip(("mod.xml", Manifest(version)), ("a.bin", version));
        string ReadPayload(string path) => archive ? JunctionModImporter.Open(path).Manifest.Version! : File.ReadAllText(Path.Combine(path, "a.bin"));

        ModPackageInstallPlan installed = await installer.InspectAsync(Payload("1.0"), Entry(), cancellation);
        ModPackageInstallResult first = await installer.RequestInstallAsync(installed, autoEnableNewMods: false, cancellation);
        string firstPath;
        string secondPath;
        Guid firstRevision;
        string journal = Assert.Single(Directory.GetFiles(Path.Combine(ModPackageInstaller.StateDirectoryFor(Mods), "journals")));
        using FileStream statusReader = new(journal, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using (IDisposable? capture = ModDirectoryResourceLease.TryAcquireGenerationCapture(Mods))
        {
            Assert.NotNull(capture);
            Assert.True(Assert.Single(installer.ApplyLiveChanges()).Installed);
            ModPackageLiveApplication firstApplication = Assert.Single(installer.ReadPendingLiveApplications());
            firstRevision = firstApplication.TransactionId;
            Assert.True(Assert.Single(installer.CompleteLiveApplications([firstApplication.TransactionId], [])).Installed);
            firstPath = firstReader.Resolve(Mods, installed.Destination);
            secondPath = secondReader.Resolve(Mods, installed.Destination);
            Assert.Equal(firstPath, secondPath);
        }
        statusReader.Dispose();

        string settings = archive ? installed.Destination + ".ini" : Path.Combine(installed.Destination, "mod.ini");
        File.WriteAllText(settings, "[Mod]\nenabled=0\npriority=17\n");
        string initialPublication = File.ReadAllText(ModPackageInstaller.PublicationMarkerFor(Mods));
        ModPackageInstallPlan update = await installer.InspectAsync(Payload("2"), Entry("2"), cancellation);
        ModPackageInstallResult replacement = await installer.RequestInstallAsync(update, cancellationToken: cancellation);
        Assert.Equal(first.InstallationId, replacement.InstallationId);
        using FileStream openReader = File.OpenRead(archive ? firstPath : Path.Combine(firstPath, "a.bin"));
        string updated;
        Guid updatedRevision;
        using (IDisposable? capture = ModDirectoryResourceLease.TryAcquireGenerationCapture(Mods))
        {
            Assert.NotNull(capture);
            Assert.True(Assert.Single(installer.ApplyLiveChanges()).Installed);
            Assert.NotEqual(initialPublication, File.ReadAllText(ModPackageInstaller.PublicationMarkerFor(Mods)));
            ModPackageLiveApplication application = Assert.Single(installer.ReadPendingLiveApplications());
            updatedRevision = application.TransactionId;
            Assert.Equal(update.Destination, application.Destination);
            Assert.True(Assert.Single(installer.CompleteLiveApplications([application.TransactionId], [])).Installed);
            updated = secondReader.Resolve(Mods, update.Destination);
        }
        Assert.Equal("1.0", ReadPayload(firstPath));
        Assert.Equal("2", ReadPayload(updated));
        Assert.Contains("priority=17", File.ReadAllText(settings));

        ModPackageInstallPlan reinstall = await installer.InspectAsync(Payload("2"), Entry("2"), cancellation);
        await Assert.ThrowsAsync<InvalidOperationException>(() => installer.RequestInstallAsync(reinstall, cancellationToken: cancellation, reinstall: true, expectedRevision: firstRevision));
        Assert.True((await installer.RequestInstallAsync(reinstall, cancellationToken: cancellation, reinstall: true, expectedRevision: updatedRevision)).RestartRequired);
        using (IDisposable? capture = ModDirectoryResourceLease.TryAcquireGenerationCapture(Mods))
        {
            Assert.NotNull(capture);
            Assert.True(Assert.Single(installer.ApplyLiveChanges()).Installed);
            string reinstalled = firstReader.Resolve(Mods, update.Destination);
            Assert.NotEqual(updated, reinstalled);
            Assert.Equal("2", ReadPayload(reinstalled));
            ModPackageLiveApplication application = Assert.Single(installer.ReadPendingLiveApplications());
            File.WriteAllText(settings, "[Mod]\nenabled=0\npriority=29\n");
            Assert.NotNull(Assert.Single(installer.CompleteLiveApplications([], [application.TransactionId])).Error);
            Assert.Equal(updated, secondReader.Resolve(Mods, update.Destination));
            Assert.Contains("priority=29", File.ReadAllText(settings));
            Assert.NotNull(installer.GetStatus(Entry("2"))?.LastChangeError);
        }

        using (ModDirectoryResourceLease legacyReader = ModDirectoryResourceLease.Acquire(Mods, requestWriter: false))
        {
            installer.RequestUninstall(Entry("2"));
            using IDisposable? capture = ModDirectoryResourceLease.TryAcquireGenerationCapture(Mods);
            Assert.NotNull(capture);
            Assert.Empty(installer.ApplyLiveChanges());
            Assert.True(installer.GetStatus(Entry("2"))?.PendingRemoval);
        }
        using (IDisposable? capture = ModDirectoryResourceLease.TryAcquireGenerationCapture(Mods))
        {
            Assert.NotNull(capture);
            ModPackageInstallResult removal = Assert.Single(installer.ApplyLiveChanges());
            Assert.False(removal.Installed);
            Assert.Null(removal.Error);
        }
        Assert.Null(installer.GetStatus(Entry("2")));
        Assert.Equal("1.0", ReadPayload(firstPath));
        Assert.Equal("2", ReadPayload(updated));
        Assert.NotEqual(-1, openReader.ReadByte());
        openReader.Dispose();
        firstReader.Dispose();
        Assert.True(archive ? File.Exists(firstPath) : Directory.Exists(firstPath));
        secondReader.Dispose();
        Assert.False(archive ? File.Exists(firstPath) : Directory.Exists(firstPath));
        Assert.False(archive ? File.Exists(updated) : Directory.Exists(updated));
    }

    [Fact]
    public void LocalDemasteredGenerationsSurviveInPlaceEditsAndCanonicalRemoval()
    {
        string path = Directory.CreateDirectory(Path.Combine(Mods, "Demastered", "Manual")).FullName;
        string asset = Path.Combine(path, "texture.png");
        File.WriteAllText(asset, "First");
        using ModPackageReadGenerations reader = new();
        string first;
        string second;
        using (IDisposable? capture = ModDirectoryResourceLease.TryAcquireGenerationCapture(Mods))
        {
            Assert.NotNull(capture);
            first = reader.Resolve(Mods, path);
        }
        using ModPackageReadGenerations reopened = new();
        using (IDisposable? capture = ModDirectoryResourceLease.TryAcquireGenerationCapture(Mods))
        {
            Assert.NotNull(capture);
            Assert.Equal(first, reopened.Resolve(Mods, path, allowCreate: false));
            Assert.Equal(first, reopened.Resolve(Mods, path, revalidate: true));
        }
        DateTime originalWriteTime = File.GetLastWriteTimeUtc(asset);
        File.WriteAllText(asset, "Other");
        File.SetLastWriteTimeUtc(asset, originalWriteTime);
        using (IDisposable? capture = ModDirectoryResourceLease.TryAcquireGenerationCapture(Mods))
        {
            Assert.NotNull(capture);
            Assert.Throws<ModPackageCaptureRequiredException>(() => reopened.Resolve(Mods, path, allowCreate: false, revalidate: true));
            second = reopened.Resolve(Mods, path, revalidate: true);
            Assert.NotEqual(first, second);
            Assert.Equal(second, reopened.Resolve(Mods, path, allowCreate: false));
        }
        Assert.Equal("First", File.ReadAllText(Path.Combine(first, "texture.png")));
        Assert.Equal("Other", File.ReadAllText(Path.Combine(second, "texture.png")));
        reopened.Dispose();
        // The reopened reader also pinned the original backing.
        using (ModPackageReadGenerations latest = new())
        using (IDisposable? capture = ModDirectoryResourceLease.TryAcquireGenerationCapture(Mods))
        {
            Assert.NotNull(capture);
            Assert.Equal(second, latest.Resolve(Mods, path));
            Assert.Equal("Other", File.ReadAllText(Path.Combine(second, "texture.png")));
        }
        Assert.Equal("Other", File.ReadAllText(asset));
        Directory.Delete(path, true);
        Assert.Equal("First", File.ReadAllText(Path.Combine(first, "texture.png")));
        reader.Dispose();
        Assert.Empty(Directory.GetFileSystemEntries(ModPackageReadGenerations.DirectoryFor(Mods)));
    }
    [Fact]
    public async Task LauncherObservesInstalledReplacementsWithoutCapturingPackagesUntilPreview()
    {
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        string profile = "Classic/EN";
        ModPackageInstaller installer = new(ModPackageInstaller.StateDirectoryFor(Mods), Mods, profile);
        using ModRuntime runtime = new(modsDirectory: Mods, watch: false, debounce: TimeSpan.Zero, observePackagePublications: true);
        using ModLibraryService library = new(Path.Combine(State, "cache"), installer, runtime, profile, targetSupported: true);
        string state = ModPackageReadGenerations.DirectoryFor(Mods);

        ModPackageInstallPlan first = await Install("1.0", "First");
        Reload();
        ModPackage installed = Assert.Single(runtime.InstalledPackages);
        Assert.Equal(first.Destination, installed.ResourceRoot);
        Assert.False(Directory.Exists(state));

        using (ModPreviewDocument preview = await library.OpenPreviewAsync(null, installed, cancellation))
        {
            ModPackage captured = Assert.Single(preview.PackageCatalog.Packages);
            Assert.NotEqual(first.Destination, captured.ResourceRoot);
            ModPackageInstallPlan replacement = await Install("2.0", "Other");
            Reload();
            Assert.Equal(replacement.Destination, Assert.Single(runtime.InstalledPackages).ResourceRoot);
            Assert.Equal("First", File.ReadAllText(Path.Combine(captured.ResourceRoot, "a.bin")));
            Assert.Equal("Other", File.ReadAllText(Path.Combine(replacement.Destination, "a.bin")));
        }
        Assert.Empty(Directory.GetFileSystemEntries(state));
        await Assert.ThrowsAsync<IOException>(() => library.OpenPreviewAsync(null, installed, cancellation));
        Assert.Empty(Directory.GetFileSystemEntries(state));

        async Task<ModPackageInstallPlan> Install(string version, string payload)
        {
            ModPackageInstallPlan plan = await installer.InspectAsync(Zip(("mod.xml", Manifest(version)), ("a.bin", payload)), Entry(version), cancellation);
            await installer.RequestInstallAsync(plan, autoEnableNewMods: false, cancellation);
            using IDisposable capture = Assert.IsAssignableFrom<IDisposable>(ModDirectoryResourceLease.TryAcquireGenerationCapture(Mods));
            Assert.True(Assert.Single(installer.ApplyLiveChanges()).Installed);
            ModPackageLiveApplication application = Assert.Single(installer.ReadPendingLiveApplications());
            Assert.True(Assert.Single(installer.CompleteLiveApplications([application.TransactionId], [])).Installed);
            return plan;
        }

        void Reload()
        {
            Assert.True(SpinWait.SpinUntil(() => runtime.PreparePending(), TimeSpan.FromSeconds(10)),
                string.Join("; ", runtime.Diagnostics.Select(item => item.Message)));
        }
    }

    [Fact]
    public void DiscoveryRetainsLocalPackageDiagnosticsAndPublishesANewBackingAfterWatcherOverflow()
    {
        string package = Directory.CreateDirectory(Path.Combine(Mods, "Memoria", "Manual")).FullName;
        File.WriteAllText(Path.Combine(package, NativeModDescriptor.FileName), """{"id":"manual-package","name":"Manual package","package":"General","description":{"en":"Test package."}}""");
        string payload = Path.Combine(package, "data.bin");
        File.WriteAllText(payload, "First");
        string escaped = Path.Combine(Path.GetDirectoryName(Mods)!, "outside.bin");
        File.WriteAllText(escaped, "outside package");
        bool hasLink = true;
        try
        {
            File.CreateSymbolicLink(Path.Combine(package, "escaping.bin"), escaped);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            hasLink = false;
        }
        using ModRuntime runtime = new(modsDirectory: Mods, watch: false, debounce: TimeSpan.Zero, useReadGenerations: true);

        runtime.Refresh();
        Complete();
        ModPackage original = Assert.Single(runtime.Catalog.Packages);
        if (hasLink)
        {
            Assert.Contains(runtime.Catalog.Diagnostics, diagnostic => diagnostic is { Code: "escaping-link-rejected", RelativePath: "escaping.bin" } && diagnostic.PackageId == "Memoria/Manual");
        }
        Assert.DoesNotContain(runtime.Catalog.Files, file => file.RelativePath == "escaping.bin");
        ModFile originalPayload = Assert.Single(runtime.Catalog.Files, file => file.RelativePath == "data.bin");

        DateTime stamp = File.GetLastWriteTimeUtc(payload);
        File.WriteAllText(payload, "Other");
        File.SetLastWriteTimeUtc(payload, stamp);
        runtime.NotifyWatcherOverflow();
        Complete();
        ModPackage current = Assert.Single(runtime.Catalog.Packages);
        ModFile currentPayload = Assert.Single(runtime.Catalog.Files, file => file.RelativePath == "data.bin");
        Assert.NotEqual(original.ResourceRoot, current.ResourceRoot);
        Assert.Equal("First", System.Text.Encoding.UTF8.GetString(originalPayload.ReadBytes()));
        Assert.Equal("Other", System.Text.Encoding.UTF8.GetString(currentPayload.ReadBytes()));

        void Complete()
        {
            Assert.True(SpinWait.SpinUntil(() => runtime.PreparePending() && runtime.CommitPending(), TimeSpan.FromSeconds(10)), string.Join("; ", runtime.Diagnostics.Select(item => item.Message)));
        }
    }
}
