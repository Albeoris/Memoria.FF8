using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Memoria.FF8.Mods.Tests;

public sealed class ModLibraryServiceTests
{
    [Fact]
    public async Task SharedCatalogAndInstalledStateConvergeWithoutSharingTransfers()
    {
        string root = Path.Combine(Path.GetTempPath(), "mod-library-concurrent-" + Guid.NewGuid().ToString("N"));
        string modsRoot = Path.Combine(root, "Mods");
        string cache = Path.Combine(root, "cache");
        Directory.CreateDirectory(root);
        Guid packageId = Guid.NewGuid();
        const string profile = "Classic/en/test";
        RemoteModEntry first = new(RemoteModCatalogAdapter.SourceId, packageId, "Shared fixture", "1")
        {
            Links = ["iroj://Url/https$example.test/live.zip"]
        };
        try
        {
            string archive = Path.Combine(root, "first.zip");
            WritePackage(archive, first);
            byte[] package = await File.ReadAllBytesAsync(archive, TestContext.Current.CancellationToken);
            int transfers = 0;
            using HttpClient client = new(new Handler(request =>
            {
                if (request.RequestUri!.Host == "codeload.github.com")
                {
                    string xml = $"<Catalog><Mods><Mod><ID>{packageId}</ID><Name>{first.Name}</Name><LatestVersion><Version>{first.Version}</Version><Link>{first.Links[0]}</Link></LatestVersion></Mod></Mods></Catalog>";
                    return new(HttpStatusCode.OK) { Content = new ByteArrayContent(Encoding.UTF8.GetBytes(xml)) };
                }
                Interlocked.Increment(ref transfers);
                return new(HttpStatusCode.OK) { Content = new ByteArrayContent(package) };
            }));
            Guid previousJob;
            using (ModDownloadCoordinator oldQueue = new(Path.Combine(cache, "downloads"), client))
            {
                await oldQueue.InitializeAsync(TestContext.Current.CancellationToken);
                previousJob = oldQueue.Enqueue(first, profile);
                await Until(() => oldQueue.Snapshot.Single().Phase == ModDownloadPhase.ReadyToInstall);
                await oldQueue.StopAsync();
            }

            using ModRuntime gameRuntime = new(root, watch: false, modsDirectory: modsRoot);
            using ModRuntime launcherRuntime = new(root, watch: false, modsDirectory: modsRoot);
            ModPackageInstaller gameInstaller = new(ModPackageInstaller.StateDirectoryFor(modsRoot), modsRoot, profile);
            ModPackageInstaller launcherInstaller = new(ModPackageInstaller.StateDirectoryFor(modsRoot), modsRoot, profile);
            await using ModLibraryService game = new(cache, gameInstaller, gameRuntime, profile, true, client);
            await using ModLibraryService launcher = new(cache, launcherInstaller, launcherRuntime, profile, true, client, downloadsDirectory: Path.Combine(root, "launcher-transfers"));
            game.RefreshCatalog();
            await Until(() => launcher.View.Catalog.Entries.Count == 1 && game.View.Jobs.SingleOrDefault()?.CanResume == true);
            Assert.Empty(launcher.View.Jobs);
            game.Resume(previousJob);
            await Until(() => game.View.Jobs.Single().CanInstall);
            Assert.Equal(1, transfers);
            Assert.True(launcherRuntime.SetAutoEnableNewMods(false).Success);
            game.Install(previousJob);
            await Until(() => launcher.View.Installations.SingleOrDefault()?.Pending == true);
            Publish();
            await Until(() => launcher.View.Installations.SingleOrDefault()?.AwaitingValidation == true);
            Validate(accept: true);
            await Until(() => launcher.View.Installations.SingleOrDefault()?.CanUninstall == true && game.View.Jobs.Single().Phase == "Installed");
            string installedPath = Path.Combine(modsRoot, launcher.View.Installations.Single().PackageId);
            Assert.Contains("enabled=0", File.ReadAllText(Path.Combine(installedPath, "mod.ini")));
            Assert.Empty(launcher.View.Jobs);

            RemoteModEntry next = first with { Version = "2" };
            string update = Path.Combine(root, "update.zip");
            WritePackage(update, next);
            await launcherInstaller.RequestInstallAsync(await launcherInstaller.InspectAsync(update, next, TestContext.Current.CancellationToken), cancellationToken: TestContext.Current.CancellationToken);
            await Until(() => game.View.Installations.SingleOrDefault() is { Version: "2", Pending: true });
            Publish();
            await Until(() => game.View.Installations.SingleOrDefault() is { Version: "2", AwaitingValidation: true });
            Validate(accept: false);
            await Until(() => launcher.View.Installations.SingleOrDefault() is { Version: "1", LastChangeError: not null, CanUninstall: true });
            Assert.Empty(launcher.View.Jobs);
            Assert.Contains("failed resource validation", launcher.View.Installations.Single().LastChangeError);

            launcher.Uninstall(launcher.View.Catalog.Entries.Single());
            await Until(() => game.View.Installations.SingleOrDefault()?.PendingRemoval == true);
            Publish();
            await Until(() => game.View.Installations.Count == 0 && game.View.Jobs.Single().Phase == "Download cached");
            Assert.Empty(launcher.View.Jobs);
            Assert.Null(gameInstaller.GetStatus(first));
            Assert.Equal(1, transfers);

            void Publish()
            {
                using ModDirectoryResourceLease startup = ModDirectoryResourceLease.Acquire(modsRoot, false, retainStartupForReader: true, generationReader: true);
                Assert.Null(Assert.Single(launcherInstaller.ApplyLiveChanges()).Error);
            }

            void Validate(bool accept)
            {
                using ModDirectoryResourceLease startup = ModDirectoryResourceLease.Acquire(modsRoot, false, retainStartupForReader: true, generationReader: true);
                Guid transaction = Assert.Single(launcherInstaller.ReadPendingLiveApplications()).TransactionId;
                ModPackageInstallResult result = Assert.Single(launcherInstaller.CompleteLiveApplications(accept ? [transaction] : [], accept ? [] : [transaction]));
                Assert.Equal(accept, result.Error is null);
            }
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task StoppingReleasesQueueOwnershipBeforeAnotherLibraryStarts()
    {
        string root = Path.Combine(Path.GetTempPath(), "mod-library-stop-" + Guid.NewGuid().ToString("N"));
        try
        {
            using ModRuntime mods = new(root, watch: false);
            ModPackageInstaller installer = new(Path.Combine(root, "state"), Path.Combine(root, "Mods"), "Classic/en/test");
            using ModLibraryService first = new(Path.Combine(root, "cache"), installer, mods, "Classic/en/test", false);
            first.Queue(new("test", Guid.NewGuid(), "Example", "1"));
            await Until(() => first.View.Error is not null);
            await first.StopAsync();
            await first.StopAsync();
            using ModLibraryService second = new(Path.Combine(root, "cache"), installer, mods, "Classic/en/test", false);
            second.Queue(new("test", Guid.NewGuid(), "Example", "1"));
            await Until(() => second.View.Error is not null);
            Assert.Contains("Downloads cannot be installed", second.View.Error);
            await second.StopAsync();
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [Fact]
    public async Task DownloadCheckAndInstallAreSeparateAndDoNotPublishDuringGameplay()
    {
        string root = TestResources.ArtifactFile("mod-library-install");
        Guid id = Guid.NewGuid();
        using MemoryStream bytes = new();
        using (ZipArchive archive = new(bytes, ZipArchiveMode.Create, true))
        {
            using StreamWriter writer = new(archive.CreateEntry("mod.xml").Open());
            writer.Write($"<ModInfo><ID>{id}</ID><Name>Example</Name><Version>1</Version></ModInfo>");
        }
        byte[] package = bytes.ToArray();
        int requests = 0;
        using HttpClient client = new(new Handler(request =>
        {
            Interlocked.Increment(ref requests);
            byte[] body = request.RequestUri!.Host == "codeload.github.com"
                ? Encoding.UTF8.GetBytes($"<Catalog><Mods><Mod><ID>{id}</ID><Name>Example</Name><LatestVersion><Version>1</Version><Link>iroj://Url/https$example.test/package</Link></LatestVersion></Mod></Mods></Catalog>")
                : package;
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
        }));
        using ModRuntime mods = new(root, watch: false);
        ModPackageInstaller installer = new(Path.Combine(root, "state"), Path.Combine(root, "Mods"), "test");
        using ModLibraryService library = new(Path.Combine(root, "cache"), installer, mods, "test", true, client);
        Assert.Equal(0, requests);
        library.RefreshCatalog();
        await Until(() => library.View.Catalog.Entries.Count == 1);
        library.Queue(Assert.Single(library.View.Catalog.Entries));
        await Until(() => library.View.Jobs.Any(job => job.CanInstall));
        ModLibraryJob job = Assert.Single(library.View.Jobs);
        Assert.Equal("Ready to install", job.Phase);
        Assert.Null(job.Error);
        Assert.False(Directory.Exists(Path.Combine(root, "Mods", "Junction")));
        Assert.False(Directory.Exists(Path.Combine(root, "state", "prepared")));
        string blockedTransactions = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "state")).FullName, "transactions");
        await File.WriteAllTextAsync(blockedTransactions, "blocked", TestContext.Current.CancellationToken);
        library.Install(job.Id);
        await Until(() => library.View.Jobs.Single().CanRetry);
        library.Retry(job.Id);
        await Until(() => library.View.Jobs.Single().CanInstall);
        Assert.Empty(Directory.GetDirectories(Path.Combine(root, "state", "prepared")));
        File.Delete(blockedTransactions);
        library.Install(job.Id);
        await Until(() => library.View.Jobs.Single().Phase == "Waiting to apply");
        Assert.Null(library.View.Jobs.Single().Error);
        Assert.False(Directory.Exists(Path.Combine(root, "Mods", "Junction")));
        Assert.Empty(mods.Catalog.Packages);
        Assert.True(installer.GetStatus(job.Entry)!.RestartRequired);
        Assert.Equal(3, requests);
        Assert.Null(Assert.Single(installer.RecoverAndApply()).Error);
        ModPackageInstallResult installed = installer.GetStatus(job.Entry)!;
        Assert.Null(Assert.Single(installer.CompleteStartupApplications([installed.PackageId])).Error);
        string destination = Path.Combine(root, "Mods", installed.PackageId.Replace('/', Path.DirectorySeparatorChar));
        Directory.Delete(destination, true);
        Assert.Null(installer.GetStatus(job.Entry));
        library.Queue(job.Entry);
        await Until(() => library.View.Jobs.Single().CanInstall);
        Assert.Null(library.View.Jobs.Single().Error);
        library.Install(job.Id);
        await Until(() => library.View.Jobs.Single().Phase == "Waiting to apply");
        Assert.Equal(3, requests);
        await library.StopAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StartupRefreshesCatalogAndRetryRechecksAgainstRefreshedRelease(bool hasCompatibilityRules)
    {
        string root = Path.Combine(Path.GetTempPath(), "mod-library-version-" + Guid.NewGuid().ToString("N"));
        Guid id = Guid.NewGuid();
        using MemoryStream bytes = new();
        using (ZipArchive archive = new(bytes, ZipArchiveMode.Create, true))
        {
            using StreamWriter writer = new(archive.CreateEntry("mod.xml").Open());
            string compatibility = hasCompatibilityRules ? $"<Compatibility><Forbid ModID=\"{Guid.NewGuid()}\">Other mod</Forbid></Compatibility>" : "";
            writer.Write($"<ModInfo><ID>{id}</ID><Name>Example</Name><Version>2.11</Version>{compatibility}</ModInfo>");
        }
        byte[] package = bytes.ToArray();
        int catalogRequests = 0;
        int downloads = 0;
        using HttpClient client = new(new Handler(request =>
        {
            if (request.RequestUri!.Host == "codeload.github.com")
            {
                string version = Interlocked.Increment(ref catalogRequests) == 1 ? "2.10" : "2.11";
                byte[] catalog = Encoding.UTF8.GetBytes($"<Catalog><Mods><Mod><ID>{id}</ID><Name>Example</Name><LatestVersion><Version>{version}</Version><Link>iroj://Url/https$example.test/package</Link></LatestVersion></Mod></Mods></Catalog>");
                return new(HttpStatusCode.OK) { Content = new ByteArrayContent(catalog) };
            }
            Interlocked.Increment(ref downloads);
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(package) };
        }));
        try
        {
            using ModRuntime mods = new(root, watch: false);
            ModPackageInstaller installer = new(Path.Combine(root, "state"), Path.Combine(root, "Mods"), "test");
            using ModLibraryService library = new(Path.Combine(root, "cache"), installer, mods, "test", true, client, refreshCatalogOnStartup: true);
            await Until(() => library.View.Catalog.Entries.Count == 1);
            RemoteModEntry entry = Assert.Single(library.View.Catalog.Entries);
            library.DownloadAndEnable(entry);
            await Until(() => library.View.Jobs.Any(job => job.CanPreview && job.VersionWarning is not null));
            ModLibraryJob warning = Assert.Single(library.View.Jobs);
            Assert.True(warning.CanRetry);
            Assert.True(warning.CanPreview);
            Assert.True(warning.CanInstall);
            Assert.Null(warning.Error);
            Assert.Null(installer.GetStatus(entry));
            ModPreviewDocument preview = await library.OpenPreviewAsync(entry, null, TestContext.Current.CancellationToken);
            Assert.Equal("Example", preview.Name);

            library.Retry(warning.Id);
            await Until(() => library.View.Jobs.Any(job => job.Entry.Version == "2.11" && job.Phase == "Waiting to apply"));
            ModLibraryJob updated = Assert.Single(library.View.Jobs);
            Assert.Equal(warning.Id, updated.Id);
            Assert.Equal("2.11", updated.Entry.Version);
            Assert.Null(updated.VersionWarning);
            Assert.Equal(2, catalogRequests);
            Assert.Equal(1, downloads);
            await library.StopAsync();
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DownloadAndInstallReusesCheckedComparisonAndFollowsEnablementPreference(bool autoEnable)
    {
        string root = TestResources.ArtifactFile($"catalog-install-preference-{autoEnable}");
        Directory.CreateDirectory(root);
        RemoteModEntry entry = new(RemoteModCatalogAdapter.SourceId, Guid.NewGuid(), "Example", "1") { Links = ["iroj://Url/https$example.test/package.zip"] };
        string archive = Path.Combine(root, "package.zip");
        WritePackage(archive, entry);
        byte[] package = await File.ReadAllBytesAsync(archive, TestContext.Current.CancellationToken);
        int downloads = 0;
        using HttpClient client = new(new Handler(request =>
        {
            if (request.RequestUri!.Host == "codeload.github.com")
            {
                return CatalogResponse(entry);
            }
            Interlocked.Increment(ref downloads);
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(package) };
        }));
        string modsRoot = Path.Combine(root, "Mods");
        using ModRuntime mods = new(root, watch: false, modsDirectory: modsRoot);
        Assert.True(mods.SetAutoEnableNewMods(autoEnable).Success);
        ModPackageInstaller installer = new(Path.Combine(root, "state"), modsRoot, "test");
        await using ModLibraryService library = new(Path.Combine(root, "cache"), installer, mods, "test", true, client, refreshCatalogOnStartup: true);
        await Until(() => library.View.Catalog.Entries.Count == 1);
        library.Queue(entry);
        await Until(() => library.View.Jobs.SingleOrDefault()?.CanPreview == true);
        Guid comparison = Assert.Single(library.View.Jobs).Id;
        Assert.Null(installer.GetStatus(entry));
        RemoteModEntry differentArchive = entry with { Links = ["iroj://Url/https$example.test/different.zip"] };
        await Assert.ThrowsAsync<InvalidOperationException>(() => library.OpenPreviewAsync(differentArchive, null, TestContext.Current.CancellationToken));

        library.DownloadAndInstall(entry);
        await Until(() => library.View.Jobs.SingleOrDefault()?.Phase == "Waiting to apply");
        Assert.Equal(comparison, Assert.Single(library.View.Jobs).Id);
        Assert.Equal(1, downloads);
        ModPackageInstallResult result = Assert.Single(installer.RecoverAndApply());
        Assert.Null(result.Error);
        Assert.Null(Assert.Single(installer.CompleteStartupApplications([result.PackageId])).Error);
        string settings = File.ReadAllText(Path.Combine(modsRoot, result.PackageId, "mod.ini"));
        Assert.Contains(autoEnable ? "enabled=1" : "enabled=0", settings);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetryingCatalogInstallNeverAuthorizesChangedRelease(bool changeVersion)
    {
        string root = TestResources.ArtifactFile($"catalog-install-pin-{changeVersion}");
        Directory.CreateDirectory(root);
        RemoteModEntry old = new(RemoteModCatalogAdapter.SourceId, Guid.NewGuid(), "Example", "1") { Links = ["iroj://Url/https$example.test/first.zip"] };
        RemoteModEntry next = changeVersion ? old with { Version = "2" } : old with { Links = ["iroj://Url/https$example.test/replacement.zip"] };
        string firstArchive = Path.Combine(root, "first.zip");
        string secondArchive = Path.Combine(root, "second.zip");
        WritePackage(firstArchive, old with { Version = "2" });
        WritePackage(secondArchive, next);
        byte[] firstPackage = await File.ReadAllBytesAsync(firstArchive, TestContext.Current.CancellationToken);
        byte[] secondPackage = await File.ReadAllBytesAsync(secondArchive, TestContext.Current.CancellationToken);
        int catalogRequests = 0;
        int downloads = 0;
        using HttpClient client = new(new Handler(request =>
        {
            if (request.RequestUri!.Host == "codeload.github.com")
            {
                return CatalogResponse(Interlocked.Increment(ref catalogRequests) == 1 ? old : next);
            }
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(Interlocked.Increment(ref downloads) == 1 ? firstPackage : secondPackage) };
        }));
        using ModRuntime mods = new(root, watch: false);
        ModPackageInstaller installer = new(Path.Combine(root, "state"), Path.Combine(root, "Mods"), "test");
        await using ModLibraryService library = new(Path.Combine(root, "cache"), installer, mods, "test", true, client, refreshCatalogOnStartup: true);
        await Until(() => library.View.Catalog.Entries.Count == 1);
        library.DownloadAndInstall(old);
        await Until(() => library.View.Jobs.SingleOrDefault()?.VersionWarning is not null);
        ModLibraryJob warning = Assert.Single(library.View.Jobs);
        Assert.True(warning.CanInstall);
        Assert.Null(installer.GetStatus(old));

        library.Retry(warning.Id);
        await Until(() => library.View.Error?.Contains("selected release is no longer available") == true);
        Assert.Equal(warning.Id, Assert.Single(library.View.Jobs).Id);
        Assert.Equal(1, downloads);
        Assert.Null(installer.GetStatus(old));

        library.DownloadAndInstall(next);
        await Until(() => library.View.Jobs.Any(job => job.Id != warning.Id && job.Phase == "Waiting to apply"));
        Assert.Equal(next.Version, installer.GetStatus(next)!.Version);
        Assert.Equal(2, downloads);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task PausedCatalogInstallResumesAfterRestartOnlyIfItsOwnerIsUnchanged(bool replace, bool changeOwner)
    {
        string root = TestResources.ArtifactFile($"catalog-install-resume-{replace}-{changeOwner}");
        Directory.CreateDirectory(root);
        string modsRoot = Path.Combine(root, "Mods");
        string cache = Path.Combine(root, "cache");
        RemoteModEntry entry = new(RemoteModCatalogAdapter.SourceId, Guid.NewGuid(), "Example", "2") { Links = ["iroj://Url/https$example.test/package.zip"] };
        string archive = Path.Combine(root, "package.zip");
        WritePackage(archive, entry);
        byte[] package = await File.ReadAllBytesAsync(archive, TestContext.Current.CancellationToken);
        TaskCompletionSource downloading = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int downloads = 0;
        using HttpClient client = new(new AsyncHandler(async (request, token) =>
        {
            if (request.RequestUri!.Host == "codeload.github.com")
            {
                return CatalogResponse(entry);
            }
            if (Interlocked.Increment(ref downloads) == 1)
            {
                downloading.SetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(package) };
        }));
        using ModRuntime mods = new(root, watch: false, modsDirectory: modsRoot);
        ModPackageInstaller installer = new(Path.Combine(root, "state"), modsRoot, "test");
        Guid? previousInstallationId = null;
        if (replace)
        {
            previousInstallationId = await InstallLocalVersion("1");
        }

        Guid jobId;
        await using (ModLibraryService first = new(cache, installer, mods, "test", true, client, refreshCatalogOnStartup: true))
        {
            await Until(() => first.View.Catalog.Entries.Count == 1);
            if (replace)
            {
                first.QueueReplacementAndInstall(entry, ModPackageReplacement.Update);
            }
            else
            {
                first.DownloadAndInstall(entry);
            }
            await downloading.Task.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
            await Until(() => first.View.Jobs.SingleOrDefault()?.CanPause == true);
            jobId = Assert.Single(first.View.Jobs).Id;
            first.Pause(jobId);
            await Until(() => first.View.Jobs.SingleOrDefault()?.CanResume == true);
        }

        if (changeOwner)
        {
            Assert.Equal(previousInstallationId, await InstallLocalVersion("1.5"));
        }
        await using ModLibraryService second = new(cache, installer, mods, "test", true, client);
        await Until(() => second.View.Jobs.SingleOrDefault()?.CanResume == true);
        Assert.Equal(replace ? ModPackageReplacement.Update : (ModPackageReplacement?)null, Assert.Single(second.View.Jobs).Replacement);
        second.Resume(jobId);
        await Until(() => second.View.Jobs.SingleOrDefault()?.Phase == (changeOwner ? "Needs attention" : "Waiting to apply"));
        Assert.Equal(jobId, Assert.Single(second.View.Jobs).Id);
        Assert.Equal(changeOwner ? "1.5" : "2", installer.GetStatus(entry)!.Version);
        Assert.Equal(2, downloads);
        if (changeOwner)
        {
            Assert.Contains("owner changed", Assert.Single(second.View.Jobs).Error);
            Assert.False(installer.GetStatus(entry)!.RestartRequired);
        }
        else if (replace)
        {
            ModPackageInstallResult result = Assert.Single(installer.RecoverAndApply());
            Assert.Equal(previousInstallationId, result.InstallationId);
            Assert.Null(Assert.Single(installer.CompleteStartupApplications([result.PackageId])).Error);
            Assert.Contains("enabled=0", File.ReadAllText(Path.Combine(modsRoot, result.PackageId, "mod.ini")));
        }

        async Task<Guid> InstallLocalVersion(string version)
        {
            RemoteModEntry installed = entry with { Version = version };
            string installedArchive = Path.Combine(root, $"installed-{version}.zip");
            WritePackage(installedArchive, installed);
            ModPackageInstallPlan plan = await installer.InspectAsync(installedArchive, installed, TestContext.Current.CancellationToken);
            await installer.RequestInstallAsync(plan, autoEnableNewMods: false, cancellationToken: TestContext.Current.CancellationToken);
            ModPackageInstallResult result = Assert.Single(installer.RecoverAndApply());
            Assert.Null(Assert.Single(installer.CompleteStartupApplications([result.PackageId])).Error);
            return result.InstallationId;
        }
    }

    [Fact]
    public async Task BrowserActionOpensTheMirrorThatRequestedInteraction()
    {
        string root = TestResources.ArtifactFile("interactive-mirror");
        using HttpClient client = new(new Handler(request => request.RequestUri!.Host == "drive.google.com"
            ? new(HttpStatusCode.OK) { Content = new StringContent("<html>Sign in</html>", Encoding.UTF8, "text/html") }
            : new(HttpStatusCode.Forbidden)));
        using ModRuntime mods = new(root, watch: false);
        ModPackageInstaller installer = new(Path.Combine(root, "state"), Path.Combine(root, "Mods"), "remastered", false);
        TaskCompletionSource<Uri> opened = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using ModLibraryService library = new(Path.Combine(root, "cache"), installer, mods, "remastered", false, client, openDownloadPage: opened.SetResult);
        RemoteModEntry entry = new(SeventhHeavenCatalog.SourceId, Guid.NewGuid(), "Sample", "1.0") { Links = ["iros://Url/https$example.test/unavailable", "iros://GDrive/second"] };
        library.Queue(entry);
        await Until(() => library.View.Jobs.Any(job => job.CanOpenDownloadPage));
        library.OpenDownloadPage(Assert.Single(library.View.Jobs).Id);
        Assert.Equal(new Uri("https://drive.google.com/uc?export=download&id=second"), await opened.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task UnsupportedTargetCanBrowseButCannotQueue()
    {
        string root = Path.Combine(Path.GetTempPath(), "mod-library-" + Guid.NewGuid().ToString("N"));
        using HttpClient client = new(new Handler(_ => throw new InvalidOperationException("No network request was expected.")));
        using ModRuntime mods = new(root, watch: false);
        ModPackageInstaller installer = new(Path.Combine(root, "state"), Path.Combine(root, "Mods"), "remastered", false);
        using ModLibraryService library = new(Path.Combine(root, "cache"), installer, mods, "remastered", false, client);
        library.Queue(new("synthetic", Guid.NewGuid(), "Example", "1"));
        await Until(() => library.View.Error is not null);
        Assert.Empty(library.View.Jobs);
        Assert.False(library.View.TargetSupported);
    }

    [Fact]
    public async Task RecoveredPendingAndInstalledJobsNeedNoNetworkAndCacheRemovalPreservesInstallation()
    {
        string root = Path.Combine(Path.GetTempPath(), "mod-library-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        RemoteModEntry entry = new("synthetic", Guid.NewGuid(), "Example", "1");
        string package = Path.Combine(root, "source.zip");
        using (ZipArchive archive = ZipFile.Open(package, ZipArchiveMode.Create))
        {
            using StreamWriter writer = new(archive.CreateEntry("mod.xml").Open());
            writer.Write($"<ModInfo><ID>{entry.Id}</ID><Name>Example</Name><Version>1</Version></ModInfo>");
        }
        byte[] bytes = await File.ReadAllBytesAsync(package, TestContext.Current.CancellationToken);
        ModPackageInstaller installer = new(Path.Combine(root, "state"), Path.Combine(root, "Mods"), "test");
        ModPackageInstallPlan plan = await installer.InspectAsync(package, entry, TestContext.Current.CancellationToken);
        await installer.RequestInstallAsync(plan, false, TestContext.Current.CancellationToken);
        int requests = 0;
        using HttpClient client = new(new Handler(_ =>
        {
            Interlocked.Increment(ref requests);
            throw new InvalidOperationException("No network request was expected.");
        }));
        using ModRuntime mods = new(root, watch: false);
        async Task<(Guid Id, string Path)> WriteRecovered(string cache)
        {
            Guid id = Guid.NewGuid();
            string directory = Path.Combine(cache, "downloads", id.ToString("N"));
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "package.download");
            await File.WriteAllBytesAsync(path, bytes, TestContext.Current.CancellationToken);
            DownloadJobSnapshot job = new(id, entry, "test", false, ModDownloadPhase.ReadyToInstall) { ArchivePath = path, CompletedBytes = bytes.Length, Sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant() };
            await File.WriteAllTextAsync(Path.Combine(directory, "job.json"), JsonSerializer.Serialize(job), TestContext.Current.CancellationToken);
            return (id, path);
        }
        string pendingCache = Path.Combine(root, "pending-cache");
        await WriteRecovered(pendingCache);
        bool directoryAvailable = false;
        bool failFirstApplication = true;
        int applyAttempts = 0;
        using (ModLibraryService pending = new(pendingCache, installer, mods, "test", true, client, applyPendingChanges: _ =>
        {
            Interlocked.Increment(ref applyAttempts);
            if (!Volatile.Read(ref directoryAvailable))
            {
                return Task.FromResult(false);
            }
            if (failFirstApplication)
            {
                failFirstApplication = false;
                throw new IOException("Temporary application failure.");
            }
            using ModDirectoryResourceLease lease = ModDirectoryResourceLease.Acquire(Path.Combine(root, "Mods"), true);
            if (!lease.IsWriter)
            {
                return Task.FromResult(false);
            }
            installer.RecoverAndApply();
            return Task.FromResult(true);
        }))
        {
            await Until(() => pending.View.Jobs.FirstOrDefault()?.Phase == "Waiting to apply");
            Assert.False(pending.View.Jobs.Single().CanResume);
            Assert.False(pending.View.Jobs.Single().CanCancel);
            await Until(() => Volatile.Read(ref applyAttempts) > 0);
            Assert.False(Directory.Exists(plan.Destination));
            Volatile.Write(ref directoryAvailable, true);
            await Until(() => pending.View.Error is not null);
            await Until(() => pending.View.Jobs.Single().Phase == "Awaiting validation" && pending.View.Installations.Single().AwaitingValidation);
            Assert.Null(pending.View.Error);
            Assert.False(installer.GetStatus(entry)!.RestartRequired);
            Assert.True(Directory.Exists(plan.Destination));
            Assert.Single(Directory.GetFiles(Path.Combine(root, "state", "journals"), "*.json"));
        }
        installer.RecoverAndApply();
        installer.CompleteStartupApplications([plan.PackageId]);
        string installedCache = Path.Combine(root, "installed-cache");
        (Guid jobId, string cachedPath) = await WriteRecovered(installedCache);
        using ModLibraryService installed = new(installedCache, installer, mods, "test", true, client);
        await Until(() => installed.View.Jobs.FirstOrDefault()?.Phase == "Installed");
        Assert.True(installed.View.Jobs.Single().CanCancel);
        Assert.True(installed.View.Jobs.Single().CanDeleteDownload);
        installed.DeleteDownload(jobId);
        await Until(() => !File.Exists(cachedPath));
        Assert.True(Directory.Exists(plan.Destination));
        Assert.True(installer.GetStatus(entry)!.Installed);
        Assert.Equal(0, requests);
        await Until(() => installed.View.Installations.Any(item => item.CanUninstall));
        installed.Uninstall(entry);
        await Until(() => installed.View.Installations.Any(item => item.PendingRemoval));
        Assert.True(Directory.Exists(plan.Destination));
        Assert.True(installer.GetStatus(entry)!.PendingRemoval);
        Assert.Null(Assert.Single(installer.RecoverAndApply()).Error);
        Assert.False(Directory.Exists(plan.Destination));
        await installed.StopAsync();
        Directory.Delete(root, true);
    }

    [Fact]
    public async Task UpdatingAfterChangingDestinationMovesTheVerifiedInstallation()
    {
        string root = Path.Combine(Path.GetTempPath(), "mod-library-destination-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            const string oldProfile = "Classic/en/previous";
            const string newProfile = "Classic/en/selected";
            string previousRoot = Path.Combine(root, "Mods");
            string selectedRoot = Path.Combine(root, "Selected");
            string cache = Path.Combine(root, "cache");
            ModPackageInstaller previous = new(ModPackageInstaller.StateDirectoryFor(previousRoot), previousRoot, oldProfile);
            ModPackageInstaller selected = new(ModPackageInstaller.StateDirectoryFor(selectedRoot), selectedRoot, newProfile);
            RemoteModEntry original = new("synthetic", Guid.NewGuid(), "Existing", "1");
            RemoteModEntry update = original with { Version = "2" };
            RemoteModEntry fresh = new("synthetic", Guid.NewGuid(), "New", "1");
            string originalArchive = Path.Combine(root, "original.zip");
            WritePackage(originalArchive, original);
            ModPackageInstallPlan originalPlan = await previous.InspectAsync(originalArchive, original, TestContext.Current.CancellationToken);
            ModPackageInstallResult originalInstall = await previous.RequestInstallAsync(originalPlan, false, TestContext.Current.CancellationToken);
            Assert.Null(Assert.Single(previous.RecoverAndApply()).Error);
            Assert.Null(Assert.Single(previous.CompleteStartupApplications([originalPlan.PackageId])).Error);
            Guid updateJob = await WriteJob(update);
            Guid freshJob = await WriteJob(fresh);

            using ModRuntime mods = new(root, watch: false, additionalBaseDirectories: [root], modsDirectory: selectedRoot);
            mods.PreparePending(true);
            mods.CommitPending();
            using HttpClient client = new(new Handler(_ => throw new InvalidOperationException("No network request was expected.")));
            using ModLibraryService library = new(cache, selected, mods, newProfile, true, client, previousInstallers: [previous]);
            try
            {
                await Until(() => library.View.Jobs.Count(job => job.CanResume) == 2);
                library.Resume(updateJob);
                library.Resume(freshJob);
                await Until(() => library.View.Jobs.Count(job => job.CanInstall) == 2);
                library.Install(updateJob);
                library.Install(freshJob);
                await Until(() => library.View.Jobs.Count(job => job.Phase == "Waiting to apply") == 2);
                Assert.Null(selected.GetStatus(update));
                Assert.Null(previous.GetStatus(fresh));
                Assert.True(Directory.Exists(originalPlan.Destination));

                ModPackageInstallResult updated = Assert.Single(previous.RecoverAndApply());
                ModPackageInstallResult installed = Assert.Single(selected.RecoverAndApply());
                Assert.Null(updated.Error);
                Assert.Null(installed.Error);
                Assert.Equal("2", updated.Version);
                Assert.Equal(originalPlan.PackageId, updated.PackageId);
                Assert.True(Directory.Exists(originalPlan.Destination));
                Assert.Empty(previous.RecoverRelocations([previous, selected]));
                Assert.Null(Assert.Single(previous.CompleteStartupApplications([updated.PackageId])).Error);
                Assert.Null(Assert.Single(selected.CompleteStartupApplications([installed.PackageId])).Error);
                Assert.NotNull(Assert.Single(previous.RecoverRelocations([previous])).Error);
                Assert.True(Directory.Exists(originalPlan.Destination));
                Assert.Null(selected.GetStatus(update));

                string updatedDestination = Path.Combine(selectedRoot, updated.PackageId.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(updatedDestination);
                string unrelated = Path.Combine(updatedDestination, "unrelated.txt");
                File.WriteAllText(unrelated, "Keep this file.");
                ModPackageInstallResult blocked = Assert.Single(previous.RecoverRelocations([previous, selected]));
                Assert.NotNull(blocked.Error);
                Assert.True(Directory.Exists(originalPlan.Destination));
                Assert.Equal("Keep this file.", File.ReadAllText(unrelated));
                Directory.Delete(updatedDestination, true);

                ModPackageInstaller recoveredPrevious = new(ModPackageInstaller.StateDirectoryFor(previousRoot), previousRoot, oldProfile);
                ModPackageInstallResult relocation = Assert.Single(recoveredPrevious.RecoverRelocations([recoveredPrevious, selected]));
                Assert.Null(relocation.Error);
                Assert.True(relocation.Relocated);
                Assert.False(Directory.Exists(originalPlan.Destination));
                Assert.Null(previous.GetStatus(update));
                Assert.Equal(originalInstall.InstallationId, selected.GetStatus(update)!.InstallationId);
                Assert.Equal("[Mod]\nenabled=0\n", File.ReadAllText(Path.Combine(updatedDestination, "mod.ini")));
                mods.Refresh();
                mods.PreparePending(true);
                Assert.Equal(updatedDestination, Assert.Single(mods.InstalledPackages, package => package.Id == updated.PackageId).RootDirectory);
                Assert.StartsWith(selectedRoot + Path.DirectorySeparatorChar, Assert.Single(mods.InstalledPackages, package => package.Id == installed.PackageId).RootDirectory);

                await Until(() => library.View.Installations.Any(installation => installation.Id == update.Id && installation.CanUninstall));
                library.Uninstall(update);
                await Until(() => library.View.Installations.Any(installation => installation.Id == update.Id && installation.PendingRemoval));
                Assert.True(Directory.Exists(updatedDestination));
                Assert.True(selected.GetStatus(update)!.PendingRemoval);
                Assert.Null(Assert.Single(selected.RecoverAndApply()).Error);
                Assert.False(Directory.Exists(updatedDestination));
                Assert.Null(selected.GetStatus(update));
                Assert.True(selected.GetStatus(fresh)!.Installed);
            }
            finally
            {
                await library.StopAsync();
            }

            async Task<Guid> WriteJob(RemoteModEntry entry)
            {
                Guid id = Guid.NewGuid();
                string directory = Path.Combine(cache, "downloads", id.ToString("N"));
                Directory.CreateDirectory(directory);
                string archive = Path.Combine(directory, "package.download");
                WritePackage(archive, entry);
                byte[] bytes = await File.ReadAllBytesAsync(archive, TestContext.Current.CancellationToken);
                DownloadJobSnapshot job = new(id, entry, newProfile, false, ModDownloadPhase.ReadyToInstall) { ArchivePath = archive, CompletedBytes = bytes.Length, Sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant() };
                await File.WriteAllTextAsync(Path.Combine(directory, "job.json"), JsonSerializer.Serialize(job), TestContext.Current.CancellationToken);
                return id;
            }
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private static void WritePackage(string path, RemoteModEntry entry)
    {
        using ZipArchive archive = ZipFile.Open(path, ZipArchiveMode.Create);
        using StreamWriter writer = new(archive.CreateEntry("mod.xml").Open());
        writer.Write($"<ModInfo><ID>{entry.Id}</ID><Name>{entry.Name}</Name><Version>{entry.Version}</Version></ModInfo>");
    }

    private static HttpResponseMessage CatalogResponse(RemoteModEntry entry)
    {
        string xml = $"<Catalog><Mods><Mod><ID>{entry.Id}</ID><Name>{entry.Name}</Name><LatestVersion><Version>{entry.Version}</Version><Link>{entry.Links[0]}</Link></LatestVersion></Mod></Mods></Catalog>";
        return new(HttpStatusCode.OK) { Content = new ByteArrayContent(Encoding.UTF8.GetBytes(xml)) };
    }

    private static async Task Until(Func<bool> condition)
    {
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        while (!condition())
        {
            await Task.Delay(20, timeout.Token);
        }
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> handle) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => EmptySeventhHeavenCatalog(request) ?? Task.FromResult(handle(request));
    }

    private sealed class AsyncHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handle) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => EmptySeventhHeavenCatalog(request) ?? handle(request, cancellationToken);
    }

    private static Task<HttpResponseMessage>? EmptySeventhHeavenCatalog(HttpRequestMessage request) => request.RequestUri == SeventhHeavenCatalog.QhimmFeed || request.RequestUri == SeventhHeavenCatalog.SegaFeed
        ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<Catalog><Mods /></Catalog>") })
        : null;
}
