using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Themes.Fluent;
using Avalonia.VisualTree;
using Memoria.FF8;
using Memoria.FF8.Mods;
using Memoria.FF8.Mods.Tests;
using Memoria.FF8.Platform;
using Memoria.FF8.Resources;
using Memoria.FF8.Tests;

namespace Memoria.Launcher.Tests;

[Collection("Incident dialog UI")]
public sealed class LauncherModPresentationTests(LauncherHeadlessFixture fixture)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SlowCatalogRefreshKeepsTheDispatcherFreeAndPublishesOnlyForTheCurrentGame(bool switchGame)
    {
        await fixture.Session.Dispatch(async () =>
        {
            string root = Directory.CreateTempSubdirectory("launcher-refresh-").FullName;
            string modsRoot = Path.Combine(root, "Mods");
            LauncherWindow window = new();
            using ManualResetEventSlim release = new(false);
            try
            {
                int owner = Environment.CurrentManagedThreadId;
                TaskCompletionSource<int> started = new(TaskCreationOptions.RunContinuationsAsynchronously);
                using ModRuntime mods = new(root, watch: false, modsDirectory: modsRoot, prepare: _ =>
                {
                    started.SetResult(Environment.CurrentManagedThreadId);
                    if (Environment.CurrentManagedThreadId != owner)
                    {
                        Assert.True(release.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
                    }
                    return ModPreparationResult.Accepted;
                });
                int? committed = null;
                using IDisposable subscription = mods.Subscribe(_ => committed = Environment.CurrentManagedThreadId);
                ModPackageInstaller installer = new(ModPackageInstaller.StateDirectoryFor(modsRoot), modsRoot, "Classic/en/test");
                await using ModLibraryService library = new(Path.Combine(root, "cache"), installer, mods, "Classic/en/test", true);
                await library.StopAsync();
                Set(window, "launcherMods", mods);
                Set(window, "launcherModLibrary", library);
                Task refresh = window.PollLauncherModsAsync();
                try
                {
                    Assert.NotEqual(owner, await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
                    Assert.Same(refresh, window.PollLauncherModsAsync());
                    Get<TabControl>(window, "launcherModTabs").SelectedIndex = 1;
                    if (switchGame)
                    {
                        Set(window, "officialModChecksStarted", true);
                        Get<ComboBox>(window, "selectedGame").SelectedIndex = (int)LauncherGame.Ff7;
                    }
                    Assert.False(refresh.IsCompleted);
                    Assert.Null(committed);
                }
                finally
                {
                    release.Set();
                    await refresh;
                }
                Assert.Equal(switchGame ? null : owner, committed);
                return true;
            }
            finally
            {
                window.Close();
                Directory.Delete(root, true);
            }
        }, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("1", "Reinstall")]
    [InlineData("2", "Update")]
    public async Task ManagedReplacementAndUninstallWorkWhileLauncherChildIsRunning(string releaseVersion, string action)
    {
        await fixture.Session.Dispatch(async () =>
        {
            string root = DistributionPaths.GetFullPath(Path.Combine(Path.GetTempPath(), "launcher-live-mod-" + Guid.NewGuid().ToString("N")));
            string modsRoot = Path.Combine(root, "Mods");
            Directory.CreateDirectory(root);
            ProcessStartInfo start = new(OperatingSystem.IsWindows() ? "ping.exe" : "/bin/sleep") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true };
            foreach (string argument in OperatingSystem.IsWindows() ? new[] { "-n", "45", "127.0.0.1" } : new[] { "45" })
            {
                start.ArgumentList.Add(argument);
            }
            using Process child = Process.Start(start)!;
            LauncherWindow window = new();
            try
            {
                Guid id = Guid.NewGuid();
                RemoteModEntry original = new(RemoteModCatalogAdapter.SourceId, id, "Live fixture", "1") { Links = ["iroj://Url/https$example.test/live.zip"] };
                string firstArchive = Path.Combine(root, "original.zip");
                WritePackage(firstArchive, "1");
                string releaseArchive = Path.Combine(root, "release.zip");
                WritePackage(releaseArchive, releaseVersion);
                byte[] release = File.ReadAllBytes(releaseArchive);
                ModPackageInstaller installer = new(ModPackageInstaller.StateDirectoryFor(modsRoot), modsRoot, "Classic/en/test");
                ModPackageInstallResult first = await installer.RequestInstallAsync(await installer.InspectAsync(firstArchive, original));
                installer.RecoverAndApply();
                installer.CompleteStartupApplications([first.PackageId]);
                string publication = File.ReadAllText(ModPackageInstaller.PublicationMarkerFor(modsRoot));
                using ModRuntime mods = new(root, watch: false, modsDirectory: modsRoot);
                mods.PreparePending(true);
                mods.CommitPending();
                using HttpClient client = new(new LivePackageHandler(request => request.RequestUri!.Host == "codeload.github.com"
                    ? Encoding.UTF8.GetBytes($"<Catalog><Mods><Mod><ID>{id}</ID><Name>Live fixture</Name><LatestVersion><Version>{releaseVersion}</Version><Link>iroj://Url/https$example.test/live.zip</Link></LatestVersion></Mod></Mods></Catalog>")
                    : release));
                await using ModLibraryService library = new(Path.Combine(root, "cache"), installer, mods, "Classic/en/test", true, client, applyPendingChanges: _ =>
                {
                    using ModDirectoryResourceLease startup = ModDirectoryResourceLease.Acquire(modsRoot, false, retainStartupForReader: true, generationReader: true);
                    if (installer.ApplyLiveChanges().Count == 0)
                    {
                        return Task.FromResult(false);
                    }
                    Guid[] applied = installer.ReadPendingLiveApplications().Select(application => application.TransactionId).ToArray();
                    installer.CompleteLiveApplications(applied, []);
                    mods.Refresh();
                    return Task.FromResult(true);
                }, refreshCatalogOnStartup: true);
                using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
                deadline.CancelAfter(TimeSpan.FromSeconds(15));
                async Task Until(Func<bool> ready)
                {
                    while (!ready())
                    {
                        await Task.Delay(25, deadline.Token);
                    }
                }
                await Until(() => library.View.Installations.Any(item => item.CanUninstall) && library.View.Catalog.Entries.Count == 1);
                Set(window, "updatingInstallationSelection", true);
                ComboBox installations = Get<ComboBox>(window, "installations");
                installations.ItemsSource = new[] { new GameInstallation(root, "Classic") };
                installations.SelectedIndex = 0;
                Set(window, "launcherMods", mods);
                Set(window, "launcherModLibrary", library);
                Set(window, "runningGame", child);
                Set(window, "runningGameDirectory", root);
                typeof(LauncherWindow).GetMethod("SetBusy", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [true]);
                StackPanel details = Get<StackPanel>(window, "launcherModDetails");
                Click(action);
                await Until(() => library.View.Jobs.Any(job => job.CanInstall));
                Render(window);
                Click(action);
                await Until(() => library.View.Jobs.Any(job => job.Phase == "Installed") && library.View.Installations.Any(item => item.Version == releaseVersion && item.CanUninstall));
                Assert.NotEqual(publication, File.ReadAllText(ModPackageInstaller.PublicationMarkerFor(modsRoot)));
                Render(window);
                Click("Uninstall");
                await Until(() => installer.GetStatus(original) is null && library.View.Installations.Count == 0);
                Assert.False(child.HasExited);
                await library.StopAsync();

                void Click(string label)
                {
                    Button button = Assert.Single(details.GetLogicalDescendants().OfType<Button>(), candidate => Equals(candidate.Content, label));
                    Assert.True(button.IsEnabled);
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }

                void WritePackage(string path, string version)
                {
                    using ZipArchive zip = ZipFile.Open(path, ZipArchiveMode.Create);
                    using StreamWriter manifest = new(zip.CreateEntry("mod.xml").Open());
                    manifest.Write($"<ModInfo><ID>{id}</ID><Name>Live fixture</Name><Version>{version}</Version></ModInfo>");
                }
            }
            finally
            {
                if (!child.HasExited)
                {
                    child.Kill();
                    await child.WaitForExitAsync();
                }
                typeof(LauncherWindow).GetField("runningGame", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, null);
                Set(window, "busy", false);
                window.Close();
                Directory.Delete(root, true);
            }
            return true;
        }, TestContext.Current.CancellationToken);
    }

    private sealed class LivePackageHandler(Func<HttpRequestMessage, byte[]> payload) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri == SeventhHeavenCatalog.QhimmFeed || request.RequestUri == SeventhHeavenCatalog.SegaFeed)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<Catalog><Mods /></Catalog>") });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload(request)) });
        }
    }

    [Fact]
    public async Task Ff7PlayDownloadsAndAppliesTranslationsWithoutChangingNativeResourcesOrFf8()
    {
        await fixture.Session.Dispatch(async () =>
        {
            using Ff7LanguageFixture language = new();
            using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(20));
            GameLanguageOffer russian = await language.RussianAsync(deadline.Token);
            Assert.True(russian.RequiresAcquisition);
            string? managedData = Environment.GetEnvironmentVariable("RECOMPLAUNCHER_DATA");
            Environment.SetEnvironmentVariable("RECOMPLAUNCHER_DATA", Path.Combine(language.Directory, "launcher-data"));
            try
            {
                Application.Current!.Styles.Add(new FluentTheme());
                LauncherWindow window = new();
                window.Opened -= window.InitializeOnOpen;
                try
                {
                    window.Show();
                    ComboBox game = Get<ComboBox>(window, "selectedGame");
                    LauncherWindow.GameLanguageControl ff7 = Get<LauncherWindow.GameLanguageControl>(window, "ff7GameLanguage");
                    LauncherWindow.GameLanguageControl ff8 = Get<LauncherWindow.GameLanguageControl>(window, "gameLanguage");
                    game.SelectedIndex = 1;
                    Assert.False(ff7.Selector.IsEnabled);
                    Set(window, "selectedFf7GameDirectory", language.Directory);
                    Set(window, "effectiveFf7ResourceLanguage", "en");
                    Set(window, "launcherMods", language.Mods);
                    Set(window, "launcherModLibrary", language.Library);
                    Set(window, "launcherModTarget", (language.Directory, new GameLanguageProfile(ModLibraryProfile.Ff7Edition, "en")));
                    ModDirectories locations = ApplicationInstallation.ResolveModDirectories(AppContext.BaseDirectory, language.Directory, ApplicationPaths.Current, LauncherSettings.Load(LauncherSettings.DefaultPath));
                    string target = ModLibraryProfile.Identity(locations.LegacyDefault, language.Directory, ModLibraryProfile.Ff7Edition, "en");
                    Set(window, "launcherModIdentity", string.Join('\0', locations.Discovery.Prepend(locations.Primary).Prepend(target)));
                    typeof(LauncherWindow).GetMethod("SetBusy", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [false]);
                    Assert.True(ff7.Selector.IsEffectivelyVisible);
                    Assert.False(ff8.Selector.IsEffectivelyVisible);
                    Assert.True(Get<ComboBox>(window, "ff7ResourceLanguage").IsEffectivelyVisible);
                    Assert.Equal("English…", AutomationProperties.GetName(ff7.Selector));

                    await SelectAsync("ru", "Mods.DownloadAndSelect");
                    Assert.Equal(1, language.Downloads);
                    ModPackage package = Assert.Single(language.Mods.InstalledPackages, Ff7LanguageSelection.IsTranslation);
                    Assert.True(language.Mods.Catalog.HasFf7Translation(package.Id));
                    Assert.Equal("Russian…", AutomationProperties.GetName(ff7.Selector));
                    Assert.Equal("en", window.SelectedModProfile?.Language);
                    Assert.False(File.Exists(LauncherSettings.DefaultPath));

                    game.SelectedIndex = 0;
                    Assert.False(ff7.Selector.IsEffectivelyVisible);
                    Assert.True(ff8.Selector.IsEffectivelyVisible);
                    Assert.False(ff8.Selector.IsEnabled);
                    Assert.Equal(Ui.Get("Mods.ChooseLanguage"), AutomationProperties.GetName(ff8.Selector));
                    game.SelectedIndex = 1;
                    Assert.Equal("Russian…", AutomationProperties.GetName(ff7.Selector));
                    await SelectAsync("en", "Mods.SelectLanguage");
                    Assert.False(language.Mods.Catalog.HasFf7Translation(package.Id));
                    Assert.Equal("English…", AutomationProperties.GetName(ff7.Selector));
                    await SelectAsync("ru", "Mods.SelectLanguage");
                    Assert.True(language.Mods.Catalog.HasFf7Translation(package.Id));
                    Assert.Equal(1, language.Downloads);
                    Assert.False(File.Exists(LauncherSettings.DefaultPath));

                    async Task SelectAsync(string tag, string action)
                    {
                        Click(ff7.Selector);
                        Click(ff7.Selector);
                        while (window.OwnedWindows.Count == 0)
                        {
                            await Task.Delay(20, deadline.Token);
                        }
                        Window dialog = Assert.Single(window.OwnedWindows);
                        Assert.Equal(Ui.Get("Mods.GameLanguage"), dialog.Title);
                        Expander branch = Assert.Single(dialog.GetLogicalDescendants().OfType<Expander>(), item => Equals(item.Tag, tag));
                        branch.IsExpanded = true;
                        Click(Assert.Single(branch.GetLogicalDescendants().OfType<Button>(), item => Equals(item.Content, Ui.Get(action))));
                        Window confirmation = Assert.Single(dialog.OwnedWindows);
                        Assert.Equal(Ui.Get("Mods.ReviewLanguageChange"), confirmation.Title);
                        Assert.Contains(confirmation.GetLogicalDescendants().OfType<TextBlock>(), text => text.Text?.Contains("FFVII English", StringComparison.Ordinal) == true);
                        Click(Assert.Single(confirmation.GetLogicalDescendants().OfType<Button>(), item => Equals(item.Content, Ui.Get("Dialogs.Continue"))));
                        while (dialog.IsVisible)
                        {
                            if (dialog.OwnedWindows.FirstOrDefault(child => child.Title == Ui.Get("Mods.LanguageChangeFailed")) is { } failure)
                            {
                                Assert.Fail(string.Join(Environment.NewLine, failure.GetLogicalDescendants().OfType<TextBlock>().Select(block => block.Text)));
                            }
                            await Task.Delay(20, deadline.Token);
                        }
                    }

                    static void Click(Button button)
                    {
                        Assert.True(button.IsEnabled);
                        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    }
                }
                finally
                {
                    Set(window, "launcherModsStopped", true);
                    window.Close();
                }
            }
            finally
            {
                Environment.SetEnvironmentVariable("RECOMPLAUNCHER_DATA", managedData);
            }
            return true;
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task PlayShowsUpdatesOnlyForTheSelectedLanguageInTheCurrentInstallation()
    {
        await fixture.Session.Dispatch(async () =>
        {
            string root = DistributionPaths.GetFullPath(Path.Combine(Path.GetTempPath(), "launcher-language-" + Guid.NewGuid().ToString("N")));
            string modsRoot = Path.Combine(root, "Mods");
            string install = Path.Combine(modsRoot, "Junction", "ILP");
            Directory.CreateDirectory(Path.Combine(install, "Assets", "movies"));
            LauncherWindow window = new();
            try
            {
                Guid id = Guid.Parse("3d7436a1-2cd7-4503-821a-910b0f7aa7e3");
                File.WriteAllText(Path.Combine(install, "Assets", "movies", "intro.cam"), "fixture");
                File.WriteAllText(Path.Combine(install, "mod.xml"), $"""
                    <ModInfo><Name>ILP</Name><ID>{id}</ID><Version>1.8</Version>
                    <GameLanguage>EN</GameLanguage><ModFolder Folder="Assets" />
                    <ConfigOption><Type>List</Type><Default>2</Default><ID>Language</ID><Name>Language</Name>
                    <Option Value="2" Name="French" /></ConfigOption></ModInfo>
                    """);
                using ModRuntime mods = new(root, watch: false, modsDirectory: modsRoot);
                mods.PreparePending(force: true);
                mods.CommitPending();
                ModPackage package = Assert.Single(mods.InstalledPackages);
                GameLanguageProfile profile = new("Classic", "en");
                GameLanguageGroup group = GameLanguageInventory.Create([profile], profile, [package], [], []).Groups.Single(group => group.DisplayTag == "fr");
                GameLanguageOffer offer = Assert.Single(group.Offers);
                using (LanguageSelectionChange change = mods.StageLanguageSelection(offer, package.Id, null))
                {
                    mods.PreparePending(force: true);
                    mods.CommitPending();
                    change.Commit();
                }
                Assert.True(mods.PendingLanguageMatches(package.Id, null));

                ModPackageInstaller installer = new(ModPackageInstaller.StateDirectoryFor(modsRoot), modsRoot, "Classic/en/test");
                using ModLibraryService library = new(Path.Combine(root, "cache"), installer, mods, "Classic/en/test", true);
                await library.StopAsync();
                Set(window, "launcherMods", mods);
                Set(window, "launcherModLibrary", library);
                Set(window, "launcherModTarget", (root, profile));
                Set(window, "updatingInstallationSelection", true);
                Set(window, "selectedResourceLanguages", new InstalledResourceLanguages(GameDataEdition.Classic, "en", ["en"]));
                Set(window, "configuredResourceLanguage", "en");
                Set(window, "selectedLanguageChoice", offer.ToChoice(package.Id));
                GameInstallation first = new(root, "Classic");
                GameInstallation second = new(Path.Combine(root, "other"), "Classic");
                ComboBox installations = Get<ComboBox>(window, "installations");
                installations.ItemsSource = new[] { first, second };
                installations.SelectedItem = first;
                Set(window, "resourceLanguageInstallationDirectory", first.Directory);

                LauncherWindow.GameLanguageControl control = Get<LauncherWindow.GameLanguageControl>(window, "gameLanguage");
                Button language = control.Selector;
                TextBlock update = control.Update;
                TabItem[] tabs = Get<TabControl>(window, "launcherPages").Items.OfType<TabItem>().ToArray();
                Control playPage = (Control)tabs.Single(tab => Equals(tab.Header, "Play")).Content!;
                Control settingsPage = (Control)tabs.Single(tab => Equals(tab.Header, "Settings")).Content!;
                ComboBox interfaceLanguage = Get<ComboBox>(window, "interfaceLanguage");
                Assert.Contains(language, playPage.GetLogicalDescendants());
                Assert.DoesNotContain(language, settingsPage.GetLogicalDescendants());
                Assert.Contains(interfaceLanguage, settingsPage.GetLogicalDescendants());
                Assert.Contains(Ui.Get("Core.SystemLanguage"), interfaceLanguage.Items.Select(item => item?.ToString()));
                Assert.Contains("Русский", interfaceLanguage.Items.Select(item => item?.ToString()));
                Assert.Equal("Interface language", AutomationProperties.GetName(interfaceLanguage));

                async Task PublishCatalogAsync(long revision, string version)
                {
                    RemoteModEntry entry = new(RemoteModCatalogAdapter.SourceId, id, "ILP", version) { Tags = ["language", "French"] };
                    ModLibrarySnapshot snapshot = new(revision, new([entry], null, false, false, null), [], "Classic/en/test", true) { LanguageEntries = [entry] };
                    typeof(ModLibraryService).GetField("view", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(library, snapshot);
                    await window.PollLauncherModsAsync();
                }

                await PublishCatalogAsync(1, "1.8");
                Assert.Equal("French…", AutomationProperties.GetName(language));
                Assert.False(update.IsVisible);

                await PublishCatalogAsync(2, "1.9");
                Assert.Equal("French… Update to 1.9", AutomationProperties.GetName(language));
                Assert.True(update.IsVisible);

                Set(window, "selectedLanguageChoice", new GameLanguageChoice("en", "original", null, profile, null));
                await PublishCatalogAsync(3, "1.9");
                Assert.Equal("English…", AutomationProperties.GetName(language));
                Assert.False(update.IsVisible);

                installations.SelectedItem = second;
                Set(window, "resourceLanguageInstallationDirectory", second.Directory);
                Set(window, "selectedLanguageChoice", offer.ToChoice(package.Id));
                await PublishCatalogAsync(4, "1.9");
                Assert.Equal("French…", AutomationProperties.GetName(language));
                Assert.False(update.IsVisible);
            }
            finally
            {
                window.Close();
                Directory.Delete(root, true);
            }
            return true;
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task JunctionArchiveWithAnUndeclaredLibraryInAnInactiveFolderInstallsButRequiresAnAdapter()
    {
        await fixture.Session.Dispatch(async () =>
        {
            string root = DistributionPaths.GetFullPath(Path.Combine(Path.GetTempPath(), "launcher-junction-" + Guid.NewGuid().ToString("N")));
            string modsRoot = Path.Combine(root, "Mods");
            Directory.CreateDirectory(root);
            try
            {
                Guid dependency = Guid.NewGuid();
                RemoteModEntry entry = new(RemoteModCatalogAdapter.SourceId, Guid.NewGuid(), "Example", "2.0") { Links = ["iroj://Url/https$example.test/package.iroj"] };
                string manifest = $"""
                    <ModInfo>
                        <ID>{entry.Id}</ID><Name>{entry.Name}</Name><Version>{entry.Version}</Version>
                        <LoadLibrary>Content/Extension.dll</LoadLibrary>
                        <ModFolder Folder="Content"/>
                        <ModFolder Folder="Optional"><ActiveWhen><Option>extras = 1</Option></ActiveWhen></ModFolder>
                        <ConfigOption><Type>Bool</Type><ID>extras</ID><Default>0</Default><Option Value="0"/><Option Value="1"/></ConfigOption>
                        <Compatibility><Require ModID="{dependency}" MinVersion="1.2">Dependency</Require></Compatibility>
                    </ModInfo>
                    """;
                string archive = Path.Combine(root, "package.iroj");
                IrosArchiveFixture.WriteArchive(archive, 0x10002,
                    ("mod.xml", 0, Encoding.UTF8.GetBytes(manifest)),
                    ("Content/Extension.dll", 0, [1]),
                    ("Content/example.bin", 0, [2]),
                    ("Optional/Extra.dll", 0, [3]));
                byte[] payload = File.ReadAllBytes(archive);
                using HttpClient client = new(new LivePackageHandler(_ => payload));
                using ModRuntime mods = new(root, watch: false, modsDirectory: modsRoot);
                Assert.True(mods.SetAutoEnableNewMods(true).Success);
                ModPackageInstaller installer = new(ModPackageInstaller.StateDirectoryFor(modsRoot), modsRoot, "Classic/en/test");
                await using ModLibraryService library = new(Path.Combine(root, "cache"), installer, mods, "Classic/en/test", true, client);
                using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
                deadline.CancelAfter(TimeSpan.FromSeconds(15));
                async Task<ModLibraryJob> WaitForJob(Func<ModLibraryJob, bool> ready)
                {
                    while (true)
                    {
                        if (library.View.Jobs.SingleOrDefault() is { } job)
                        {
                            Assert.Null(job.Error);
                            if (ready(job))
                            {
                                return job;
                            }
                        }
                        await Task.Delay(25, deadline.Token);
                    }
                }

                library.Queue(entry);
                ModLibraryJob checkedJob = await WaitForJob(job => job.CanInstall);
                Assert.Contains("compatibility adapter", checkedJob.Details);
                using (ModPreviewDocument preview = await library.OpenPreviewAsync(entry, null, deadline.Token))
                {
                    Assert.Equal("example.bin", Assert.Single(preview.PackageCatalog.Files).RelativePath);
                }
                Assert.Null(installer.GetStatus(entry));
                library.Install(checkedJob.Id);
                await WaitForJob(job => job.Phase == "Waiting to apply");
                await library.StopAsync();
                ModPackageInstallResult result = Assert.Single(installer.RecoverAndApply());
                Assert.Null(result.Error);
                mods.Refresh();
                mods.PreparePending(true);
                mods.CommitPending();
                ModPackageView installed = Assert.Single(mods.View.Packages);
                Assert.Equal(entry.Id, installed.Package.JunctionMetadata?.Id);
                Assert.Equal(dependency, Assert.Single(installed.Package.JunctionMetadata!.RequiredMods));
                Assert.Equal(ModEffectiveStatus.JunctionCompatibilityBlocked, installed.CommittedStatus);
                Assert.Empty(mods.Catalog.Files);
                Assert.Equal(result.PackageId, installed.Package.Id);
                Assert.Null(Assert.Single(installer.CompleteStartupApplications([installed.Package.Id])).Error);
                Assert.True(installer.GetStatus(entry)!.Installed);

                LauncherWindow window = new();
                try
                {
                    Set(window, "launcherMods", mods);
                    Set(window, "launcherModLibrary", library);
                    Get<TabControl>(window, "launcherModTabs").SelectedIndex = 0;
                    Render(window);
                    StackPanel details = Get<StackPanel>(window, "launcherModDetails");
                    Assert.Contains(details.GetLogicalDescendants().OfType<TextBlock>(), text => text.Text?.Contains("compatibility adapter", StringComparison.OrdinalIgnoreCase) == true);
                }
                finally
                {
                    window.Close();
                }
            }
            finally
            {
                Directory.Delete(root, true);
            }
            return true;
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task InstalledLocalJunctionArchiveOffersDeleteWithoutAnInstallerReceipt()
    {
        await fixture.Session.Dispatch(async () =>
        {
            string root = DistributionPaths.GetFullPath(Path.Combine(Path.GetTempPath(), "launcher-local-mod-" + Guid.NewGuid().ToString("N")));
            string modsRoot = Path.Combine(root, "Mods");
            string wrapper = Path.Combine(modsRoot, "Junction", "Download");
            Directory.CreateDirectory(wrapper);
            try
            {
                string archive = Path.Combine(wrapper, "Local.iroj");
                RemoteModEntry entry = new("external", Guid.NewGuid(), "Local archive", "1");
                byte[] manifest = Encoding.UTF8.GetBytes($"<ModInfo><ID>{entry.Id}</ID><Name>{entry.Name}</Name><Version>1</Version></ModInfo>");
                IrosArchiveFixture.WriteArchive(archive, 0x10002, ("mod.xml", 0, manifest));
                string metadata = Path.Combine(wrapper, "download.json");
                File.WriteAllText(metadata, "{}");
                string settings = archive + ".ini";
                File.WriteAllText(settings, "enabled = 0\n");
                using ModRuntime mods = new(root, watch: false, modsDirectory: modsRoot);
                ModPackageInstaller installer = new(ModPackageInstaller.StateDirectoryFor(modsRoot), modsRoot, "Classic/en/test");
                using ModLibraryService library = new(Path.Combine(root, "cache"), installer, mods, "Classic/en/test", true);
                await library.StopAsync();
                mods.PreparePending(true);
                mods.CommitPending();
                ModPackage package = Assert.Single(mods.InstalledPackages);
                Assert.Equal(entry.Id, package.JunctionMetadata?.Id);
                ModLibrarySnapshot snapshot = new(1, new([entry], null, false, false, null), [], "Classic/en/test", true);
                typeof(ModLibraryService).GetField("view", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(library, snapshot);
                LauncherWindow window = new();
                try
                {
                    Set(window, "launcherMods", mods);
                    Set(window, "launcherModLibrary", library);
                    Get<TabControl>(window, "launcherModTabs").SelectedIndex = 0;
                    Render(window);
                    StackPanel details = Get<StackPanel>(window, "launcherModDetails");
                    string[] buttons = details.GetLogicalDescendants().OfType<Button>().Select(button => (string)button.Content!).ToArray();
                    Assert.Contains("Delete", buttons);
                    Assert.DoesNotContain("Uninstall", buttons);

                    mods.DeleteLocalPackage(package);
                    mods.Refresh();
                    mods.PreparePending(true);
                    mods.CommitPending();
                    Render(window);

                    Assert.False(File.Exists(archive));
                    Assert.True(File.Exists(metadata));
                    Assert.True(File.Exists(settings));
                    Assert.Empty(Get<ListBox>(window, "launcherModRows").Items);
                }
                finally
                {
                    window.Close();
                }
            }
            finally
            {
                Directory.Delete(root, true);
            }
            return true;
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task PreviewProfileUsesTheCurrentFf7InstallationAndLanguageWithoutReplacingFf8()
    {
        await fixture.Session.Dispatch(() =>
        {
            LauncherWindow window = new();
            try
            {
                Set(window, "selectedFf7GameDirectory", "first");
                Set(window, "effectiveFf7ResourceLanguage", "en");
                ModPreviewResourcesProfile first = window.CreateLauncherPreviewProfile("main");
                Set(window, "selectedFf7GameDirectory", "second");
                Set(window, "effectiveFf7ResourceLanguage", "fr");
                ModPreviewResourcesProfile next = window.CreateLauncherPreviewProfile("main");
                Assert.Equal(("main", "first", "en"), (first.GameDirectory, first.Ff7GameDirectory, first.Ff7ResourceLanguage));
                Assert.Equal(("main", "second", "fr"), (next.GameDirectory, next.Ff7GameDirectory, next.Ff7ResourceLanguage));
            }
            finally
            {
                window.Close();
            }
            return true;
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task InstalledDemasterPackageGetsThePreviewAction()
    {
        await fixture.Session.Dispatch(async () =>
        {
            string root = Path.Combine(Path.GetTempPath(), "launcher-preview-action-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                using ModRuntime mods = new(root, watch: false);
                ModPackageInstaller installer = new(Path.Combine(root, "state"), Path.Combine(root, "Mods"), "Classic/en/test");
                using ModLibraryService library = new(Path.Combine(root, "cache"), installer, mods, "Classic/en/test", false);
                await library.StopAsync();
                LauncherWindow window = new();
                try
                {
                    Set(window, "updatingInstallationSelection", true);
                    ComboBox installations = Get<ComboBox>(window, "installations");
                    installations.ItemsSource = new[] { new GameInstallation(root, "Preview fixture") };
                    installations.SelectedIndex = 0;
                    Set(window, "launcherModLibrary", library);
                    ModPackage package = new("Demaster/cards", "Cards", ModFormat.Demaster, true, true, ModEffectiveStatus.Active, root);
                    ModPackageView installed = new(package, ModEffectiveStatus.Active, "Active", null, false, true);
                    var method = typeof(LauncherWindow).GetMethod("CreateLauncherModPreview", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    Button button = Assert.IsType<Button>(method.Invoke(window, [installed, null]));
                    Assert.Equal("Preview changes", button.Content);
                }
                finally
                {
                    window.Close();
                }
            }
            finally
            {
                Directory.Delete(root, true);
            }
            return true;
        }, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Ff9CatalogAndDownloadsShowInspectionProgressIndependentlyOfTransfer(int tab)
    {
        await fixture.Session.Dispatch(async () =>
        {
            string root = Path.Combine(Path.GetTempPath(), "launcher-inspection-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                const string profile = "FFIX/US/test";
                RemoteModEntry entry = new(Ff9ModCatalog.SourceId, Guid.NewGuid(), "Fixture", "1") { Links = ["https://example.invalid/mod.zip"] };
                using ModRuntime mods = new(root, watch: false, edition: ModLibraryProfile.Ff9Edition, language: "US");
                ModPackageInstaller installer = new(Path.Combine(root, "state"), Path.Combine(root, "Mods"), profile, junctionSupported: false);
                using ModLibraryService library = new(Path.Combine(root, "cache"), installer, mods, profile, false);
                await library.StopAsync();
                LauncherWindow window = new();
                try
                {
                    Get<ComboBox>(window, "selectedGame").SelectedIndex = (int)LauncherGame.Ff9;
                    Set(window, "launcherMods", mods);
                    Set(window, "launcherModLibrary", library);
                    Get<TabControl>(window, "launcherModTabs").SelectedIndex = tab;
                    StackPanel details = Get<StackPanel>(window, "launcherModDetails");
                    ModLibraryJob inspecting = new(Guid.NewGuid(), entry, "Inspecting package", 100, 100, 0, null, null, false, false, true, false, false);
                    Show(inspecting with { Phase = "Downloading", CanPause = true, ReceivedBytes = 75 }, "Downloading | 75%");
                    AssertProgress(75);
                    Show(inspecting with { Phase = "Checking download" }, "Checking download");
                    Show(inspecting, "Inspecting package");
                    AssertProgress(null);
                    Button cancel = Assert.Single(details.GetLogicalDescendants().OfType<Button>(), button => Equals(button.Content, "Cancel"));
                    Show(inspecting with { InspectionProgress = new(ModPackageInspectionStage.Extracting, 1, null) }, "Extracting package");
                    AssertProgress(null);
                    Show(inspecting with { InspectionProgress = new(ModPackageInspectionStage.Extracting, 2, 8) }, "Extracting package | 25%");
                    AssertProgress(25);
                    Show(inspecting with { InspectionProgress = new(ModPackageInspectionStage.Validating, 8, 8) }, "Inspecting package");
                    AssertProgress(null);
                    Show(inspecting with { InspectionProgress = new(ModPackageInspectionStage.Hashing, 3, 8) }, "Calculating checksum | 37%");
                    AssertProgress(37.5);
                    Assert.Same(cancel, Assert.Single(details.GetLogicalDescendants().OfType<Button>(), button => Equals(button.Content, "Cancel")));
                    Assert.True(cancel.IsEnabled);
                    Show(inspecting with { Phase = "Ready to install", CanInstall = true }, "Ready to install");
                    Assert.Empty(details.GetLogicalDescendants().OfType<ProgressBar>());
                    Assert.Contains(details.GetLogicalDescendants().OfType<Button>(), button => Equals(button.Content, "Install"));

                    void Show(ModLibraryJob job, string expected)
                    {
                        ModLibrarySnapshot snapshot = new(library.View.Revision + 1, new([entry], null, false, false, null), [job], profile, false);
                        typeof(ModLibraryService).GetField("view", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(library, snapshot);
                        Render(window);
                        ListBoxItem row = Assert.IsType<ListBoxItem>(Get<ListBox>(window, "launcherModRows").SelectedItem);
                        Assert.Contains(Assert.IsType<StackPanel>(row.Content).Children.OfType<TextBlock>(), block => block.Text == expected);
                        Assert.Contains(details.GetLogicalDescendants().OfType<TextBlock>(), block => block.Text == expected);
                        Assert.Contains(expected, Get<string>(window, "launcherModDetailText").Split("\n\n"));
                    }

                    void AssertProgress(double? value)
                    {
                        ProgressBar bar = Assert.Single(details.GetLogicalDescendants().OfType<ProgressBar>());
                        Assert.Equal(!value.HasValue, bar.IsIndeterminate);
                        Assert.Equal(value ?? 0, bar.Value);
                    }
                }
                finally
                {
                    window.Close();
                }
            }
            finally
            {
                Directory.Delete(root, true);
            }
            return true;
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task CheckedVersionMismatchKeepsItsPreviewAndExplicitInstallAfterCatalogRefresh()
    {
        await fixture.Session.Dispatch(async () =>
        {
            string root = DistributionPaths.GetFullPath(Path.Combine(Path.GetTempPath(), "launcher-version-warning-" + Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(root);
            try
            {
                RemoteModEntry pinned = new("external", Guid.NewGuid(), "Fixture", "1") { Links = ["https://example.invalid/mod.zip"] };
                RemoteModEntry current = pinned with { Version = "3" };
                string archive = Path.Combine(root, "mod.zip");
                using (ZipArchive zip = ZipFile.Open(archive, ZipArchiveMode.Create))
                {
                    using (StreamWriter manifest = new(zip.CreateEntry("mod.xml").Open()))
                    {
                        manifest.Write($"<ModInfo><ID>{pinned.Id}</ID><Name>Fixture</Name><Version>2</Version></ModInfo>");
                    }
                    using StreamWriter payload = new(zip.CreateEntry("a.bin").Open());
                    payload.Write("Preview fixture");
                }
                using ModRuntime mods = new(root, watch: false);
                ModPackageInstaller installer = new(Path.Combine(root, "state"), Path.Combine(root, "Mods"), "Classic/en/test");
                using ModLibraryService library = new(Path.Combine(root, "cache"), installer, mods, "Classic/en/test", true);
                await library.StopAsync();
                ModPackageInstallPlan plan = await installer.InspectAsync(archive, pinned, TestContext.Current.CancellationToken);
                string warning = Assert.IsType<string>(plan.VersionWarning);
                ModLibraryJob job = new(Guid.NewGuid(), pinned, "Ready", 0, null, 0, null, null, false, false, false, true, false) { VersionWarning = warning };
                typeof(ModLibraryJob).GetProperty("PreviewPlan", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(job, plan);
                ModLibrarySnapshot snapshot = new(1, new([current], null, false, false, null), [job], "Classic/en/test", true);
                typeof(ModLibraryService).GetField("view", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(library, snapshot);
                LauncherWindow window = new();
                try
                {
                    Set(window, "updatingInstallationSelection", true);
                    ComboBox installations = Get<ComboBox>(window, "installations");
                    installations.ItemsSource = new[] { new GameInstallation(root, "Preview fixture") };
                    installations.SelectedIndex = 0;
                    Set(window, "launcherMods", mods);
                    Set(window, "launcherModLibrary", library);
                    TabControl tabs = Get<TabControl>(window, "launcherModTabs");
                    StackPanel details = Get<StackPanel>(window, "launcherModDetails");
                    tabs.SelectedIndex = 2;
                    Render(window);

                    TextBlock notice = Assert.Single(details.GetLogicalDescendants().OfType<TextBlock>(), block => block.Text == warning);
                    Color color = Assert.IsAssignableFrom<ISolidColorBrush>(notice.Foreground).Color;
                    Assert.Contains(color, new[] { Color.Parse("#F3A654"), Color.Parse("#9A4600") });
                    Assert.Contains(warning, Get<string>(window, "launcherModDetailText"));
                    string[] actions = details.GetLogicalDescendants().OfType<Button>().Select(button => (string)button.Content!).ToArray();
                    Assert.Contains("Install anyway", actions);
                    Assert.DoesNotContain("Install", actions);
                    Assert.Contains("Preview changes", actions);
                    Get<ComboBox>(window, "launcherModFilter").SelectedIndex = 4;
                    Assert.Single(Get<ListBox>(window, "launcherModRows").Items);

                    Get<ComboBox>(window, "launcherModFilter").SelectedIndex = 0;
                    tabs.SelectedIndex = 1;
                    Render(window);
                    Assert.Contains(details.GetLogicalDescendants().OfType<Button>(), button => Equals(button.Content, "Download & check"));
                    Assert.DoesNotContain(details.GetLogicalDescendants().OfType<Button>(), button => Equals(button.Content, "Install anyway"));
                }
                finally
                {
                    window.Close();
                }
            }
            finally
            {
                Directory.Delete(root, true);
            }
            return true;
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task CatalogPackageExpandsWithCrestAndKeepsComponentSelectionOnRefresh()
    {
        await fixture.Session.Dispatch(async () =>
        {
            string root = Path.Combine(Path.GetTempPath(), "launcher-mod-presentation-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                using ModRuntime mods = new(root, watch: false);
                ModPackageInstaller installer = new(Path.Combine(root, "state"), Path.Combine(root, "Mods"), "Classic/en/test");
                using ModLibraryService library = new(Path.Combine(root, "cache"), installer, mods, "Classic/en/test", false);
                await library.StopAsync();
                Application.Current!.Styles.Add(new FluentTheme());
                RemoteModEntry[] external = Enumerable.Range(1, 30).Select(index => new RemoteModEntry("external", Guid.NewGuid(), $"Third-party mod {index}", "1")).ToArray();
                RemoteModEntry official = new(OfficialModCatalog.SourceId, OfficialModCatalog.GirlNextDoor.CatalogId, "Girl Next Door", "1") { Official = OfficialModCatalog.GirlNextDoor };
                ModLibrarySnapshot snapshot = new(1, new([.. external, official], null, false, false, null), [], "Classic/en/test", true);
                typeof(ModLibraryService).GetField("view", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(library, snapshot);
                LauncherWindow window = new();
                Window host = new() { Width = 900, Height = 480 };
                try
                {
                    Set(window, "launcherMods", mods);
                    Set(window, "launcherModLibrary", library);
                    Get<TabControl>(window, "launcherModTabs").SelectedIndex = 1;
                    Render(window);
                    TabItem modsPage = Assert.IsType<TabItem>(Get<TabControl>(window, "launcherPages").Items[1]);
                    host.Content = modsPage.Content;
                    modsPage.Content = null;
                    host.Show();
                    host.UpdateLayout();
                    ListBox rows = Get<ListBox>(window, "launcherModRows");
                    ListBoxItem[] collapsed = rows.Items.Cast<ListBoxItem>().ToArray();
                    Assert.Equal(31, collapsed.Length);
                    Assert.Equal("group:Memoria", collapsed[0].Tag);
                    Image crest = Assert.Single(((Control)collapsed[0].Content!).GetLogicalDescendants().OfType<Image>());
                    Assert.NotNull(crest.Source);
                    GridSplitter splitter = Assert.Single(((Grid)rows.Parent!).Children.OfType<GridSplitter>());
                    Assert.Equal(Colors.Transparent, Assert.IsAssignableFrom<ISolidColorBrush>(splitter.Background).Color);
                    Button toggle = Assert.Single(((Control)collapsed[0].Content!).GetLogicalDescendants().OfType<Button>());
                    Assert.Equal("\u25B8", toggle.Content);
                    StackPanel details = Get<StackPanel>(window, "launcherModDetails");
                    Button open = Assert.Single(details.Children.OfType<Button>());
                    open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    host.UpdateLayout();
                    Assert.Equal(32, rows.ItemCount);
                    ListBoxItem component = rows.Items.Cast<ListBoxItem>().ElementAt(1);
                    Assert.Equal(official.SourceId + ":" + official.Id, component.Tag);
                    Assert.Same(component, rows.SelectedItem);
                    Assert.Contains(rows, component.GetVisualAncestors());
                    Render(window);
                    Assert.Same(component, rows.SelectedItem);
                    Assert.DoesNotContain(details.GetLogicalDescendants().OfType<TextBlock>(), text => text.Text?.Contains("Restart required", StringComparison.OrdinalIgnoreCase) == true);

                    ListBoxItem header = Assert.IsType<ListBoxItem>(rows.Items[0]);
                    Button collapse = Assert.Single(((Control)header.Content!).GetLogicalDescendants().OfType<Button>());
                    collapse.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    host.UpdateLayout();
                    Assert.Equal(31, rows.ItemCount);
                    ListBoxItem selectedHeader = Assert.IsType<ListBoxItem>(rows.SelectedItem);
                    Assert.Equal("group:Memoria", selectedHeader.Tag);
                    Assert.Contains(rows, selectedHeader.GetVisualAncestors());
                    Button expand = Assert.Single(((Control)selectedHeader.Content!).GetLogicalDescendants().OfType<Button>());
                    expand.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    host.UpdateLayout();
                    Assert.Equal(32, rows.ItemCount);
                }
                finally
                {
                    host.Close();
                    window.Close();
                }
            }
            finally
            {
                Directory.Delete(root, true);
            }
            return true;
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task GameSelectionChangesInstalledCatalogAndDownloadsWithoutChangingTheSharedLibrary()
    {
        await fixture.Session.Dispatch(async () =>
        {
            string root = Path.Combine(Path.GetTempPath(), "launcher-mod-games-" + Guid.NewGuid().ToString("N"));
            string modsRoot = Path.Combine(root, "Mods");
            try
            {
                Guid id = Guid.NewGuid();
                foreach ((string folder, string name) in new[] { ("SeventhHeaven", "Seven"), ("Junction", "Eight") })
                {
                    string path = Directory.CreateDirectory(Path.Combine(modsRoot, folder, name)).FullName;
                    File.WriteAllText(Path.Combine(path, "mod.xml"), $"<ModInfo><Name>{name}</Name><ID>{id}</ID><Version>1</Version></ModInfo>");
                }
                using ModRuntime mods = new(root, watch: false, modsDirectory: modsRoot);
                mods.PreparePending(force: true);
                mods.CommitPending();
                Assert.Equal(2, mods.InstalledPackages.Count);
                ModPackageInstaller installer = new(Path.Combine(root, "state"), modsRoot, "Classic/en/test");
                using ModLibraryService library = new(Path.Combine(root, "cache"), installer, mods, "Classic/en/test", true);
                await library.StopAsync();
                RemoteModEntry ff8 = new(RemoteModCatalogAdapter.SourceId, id, "Eight", "1") { Category = "Fields" };
                RemoteModEntry ff7 = new(SeventhHeavenCatalog.SourceId, id, "Seven", "1") { Category = "Models" };
                ModLibraryJob eight = new(Guid.NewGuid(), ff8, "Downloading", 0, null, 0, null, null, false, false, false, false, false);
                ModLibraryJob seven = eight with { Id = Guid.NewGuid(), Entry = ff7 };
                ModLibrarySnapshot snapshot = new(1, new([ff7, ff8], null, false, false, null), [seven, eight], "Classic/en/test", true, null);
                typeof(ModLibraryService).GetField("view", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(library, snapshot);
                LauncherWindow window = new();
                try
                {
                    Set(window, "launcherMods", mods);
                    Set(window, "launcherModLibrary", library);
                    ComboBox game = Get<ComboBox>(window, "selectedGame");
                    TabControl tabs = Get<TabControl>(window, "launcherModTabs");
                    ListBox rows = Get<ListBox>(window, "launcherModRows");
                    TextBox search = Get<TextBox>(window, "launcherModSearch");
                    Render(window);
                    Check("installed:Junction/Eight");
                    tabs.SelectedIndex = 1;
                    Check(ff8.SourceId + ":" + id);
                    search.Text = "Eight";
                    Render(window);
                    game.SelectedIndex = 1;
                    Assert.Empty(search.Text!);
                    Check(ff7.SourceId + ":" + id);
                    tabs.SelectedIndex = 0;
                    Check("installed:SeventhHeaven/Seven");
                    tabs.SelectedIndex = 2;
                    Check("job:" + seven.Id);
                    game.SelectedIndex = 0;
                    Check("job:" + eight.Id);
                    tabs.SelectedIndex = 1;
                    Check(ff8.SourceId + ":" + id);
                    Assert.Same(snapshot, library.View);

                    void Check(string key)
                    {
                        Assert.Equal(key, Assert.Single(rows.Items.Cast<ListBoxItem>()).Tag);
                        Assert.Equal(key, Assert.IsType<ListBoxItem>(rows.SelectedItem).Tag);
                    }
                }
                finally
                {
                    window.Close();
                }
            }
            finally
            {
                Directory.Delete(root, true);
            }
            return true;
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task DownloadsShowExactJobAndExposeFullDiagnosticsAfterClearingFilters()
    {
        await fixture.Session.Dispatch(async () =>
        {
            string root = Path.Combine(Path.GetTempPath(), "launcher-mod-downloads-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                using ModRuntime mods = new(root, watch: false);
                ModPackageInstaller installer = new(Path.Combine(root, "state"), Path.Combine(root, "Mods"), "Classic/en/test");
                using ModLibraryService library = new(Path.Combine(root, "cache"), installer, mods, "Classic/en/test", true);
                await library.StopAsync();
                RemoteModEntry entry = new("external", Guid.NewGuid(), "Test mod", "1") { Author = "Test author", Category = "Graphics" };
                string error = string.Join("\n", Enumerable.Repeat("The transfer failed. Retry or open the download page.", 80)) + "\nFinal diagnostic line.";
                ModLibraryJob failed = new(Guid.NewGuid(), entry, "Failed", 0, null, 0, error, "Transfer diagnostic", false, false, false, false, true);
                ModLibraryJob recent = new(Guid.NewGuid(), entry with { Version = "2" }, "Cancelled", 0, null, 0, null, null, false, false, false, false, false);
                ModLibrarySnapshot snapshot = new(1, new([entry], null, false, false, "Catalog refresh failed."), [recent, failed], "Classic/en/test", true, "Library update failed.");
                typeof(ModLibraryService).GetField("view", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(library, snapshot);
                LauncherWindow window = new();
                try
                {
                    Set(window, "launcherMods", mods);
                    Set(window, "launcherModLibrary", library);
                    Get<TabControl>(window, "launcherModTabs").SelectedIndex = 2;
                    Render(window);

                    ListBox rows = Get<ListBox>(window, "launcherModRows");
                    Assert.Equal(2, rows.ItemCount);
                    Assert.Equal("job:" + failed.Id, Assert.IsType<ListBoxItem>(rows.SelectedItem).Tag);
                    Assert.Contains(error, Get<string>(window, "launcherModDetailText"));
                    Assert.Contains("Transfer diagnostic", Get<string>(window, "launcherModDetailText"));
                    Assert.Contains("Catalog refresh failed.", Get<string>(window, "launcherModIssueText"));
                    Assert.Contains("Library update failed.", Get<string>(window, "launcherModIssueText"));
                    Control panel = Assert.IsAssignableFrom<Control>(Assert.IsType<TabItem>(Get<TabControl>(window, "launcherPages").Items[1]).Content);
                    // Leave room for the launcher header and its vertical navigation at 1280 × 720.
                    panel.Measure(new Size(1100, 610));
                    panel.Arrange(new Rect(0, 0, 1100, 610));
                    ScrollViewer details = Get<ScrollViewer>(window, "launcherModDetailScroll");
                    Assert.True(rows.Bounds.Width > 200 && details.Bounds.Width > 300);
                    Assert.True(rows.Bounds.Height > 320 && details.Bounds.Height > 250);
                    Assert.True(rows.Bounds.Right <= ((Grid)rows.Parent!).Bounds.Width);
                    Control detailContent = Assert.IsAssignableFrom<Control>(details.Content);
                    detailContent.Measure(new Size(details.Bounds.Width, double.PositiveInfinity));
                    Assert.True(detailContent.DesiredSize.Height > details.Bounds.Height);
                    Assert.True(Get<Button>(window, "launcherModExpand").IsEnabled);

                    Button next = Get<Button>(window, "launcherModNext");
                    next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Equal("job:" + recent.Id, Assert.IsType<ListBoxItem>(rows.SelectedItem).Tag);
                    Assert.DoesNotContain("Final diagnostic line.", Get<string>(window, "launcherModDetailText"));

                    TextBox search = Get<TextBox>(window, "launcherModSearch");
                    search.Text = "Test author";
                    Render(window);
                    Assert.Equal(2, rows.ItemCount);
                    ComboBox filter = Get<ComboBox>(window, "launcherModFilter");
                    filter.SelectedIndex = 4;
                    Assert.Equal(1, rows.ItemCount);
                    search.Text = "No such mod";
                    Render(window);
                    Assert.Empty(rows.Items);
                    Assert.False(Get<Button>(window, "launcherModExpand").IsEnabled);
                    Get<Button>(window, "launcherModClearFilters").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Empty(search.Text!);
                    Assert.Equal(0, filter.SelectedIndex);
                    Assert.Equal(2, rows.ItemCount);
                    Assert.Equal("job:" + failed.Id, Assert.IsType<ListBoxItem>(rows.SelectedItem).Tag);
                }
                finally
                {
                    window.Close();
                }
            }
            finally
            {
                Directory.Delete(root, true);
            }
            return true;
        }, TestContext.Current.CancellationToken);
    }

    private static T Get<T>(LauncherWindow window, string field) => (T)typeof(LauncherWindow).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;

    private static void Set(LauncherWindow window, string field, object value)
    {
        typeof(LauncherWindow).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, value);
    }

    private static void Render(LauncherWindow window)
    {
        typeof(LauncherWindow).GetMethod("RenderLauncherMods", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null);
    }
}
