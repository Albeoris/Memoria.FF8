using System.Net.Http;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Memoria.FF8.Platform;

namespace Memoria.Launcher;

internal sealed partial class LauncherWindow
{
    private readonly Button headerUpdate = new() { IsVisible = false, MinHeight = 40, Padding = new Thickness(16, 5), HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center, Background = LauncherSurface };
    private readonly TextBlock headerUpdateTitle = new() { Foreground = LauncherText, FontWeight = FontWeight.SemiBold, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center };
    private readonly TextBlock headerUpdateDate = new() { FontSize = 11, Foreground = LauncherSuccess, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center };
    private readonly Button releaseUpdate = new() { Content = Ui.Get("Updates.LatestRelease"), MinWidth = 180, MinHeight = 32, Margin = new Thickness(0, 0, 10, 0) };
    private readonly CheckBox selectOtherRelease = new() { Content = Ui.Get("Updates.ChooseRelease"), Margin = new Thickness(0, 8, 0, 0) };
    private readonly ComboBox releaseChoices = new() { MinWidth = 260, MaxWidth = 520, IsVisible = false, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch, Margin = new Thickness(0, 6, 0, 0) };
    private bool releaseCatalogLoaded;
    private readonly TextBlock updateStatus = new() { Text = Ui.Get("Updates.Checking"), TextWrapping = TextWrapping.Wrap, Foreground = LauncherMuted, Margin = new Thickness(0, 6, 0, 0) };
    private readonly Button manualUpdate = new() { Content = Ui.Get("Updates.ManualDownload"), IsVisible = false, Margin = new Thickness(0, 6, 0, 0) };
    private Uri manualUpdatePage = ReleaseClient.ReleasesPage;
    private readonly ProgressBar updateProgress = new() { Height = 8, Minimum = 0, Maximum = 100, IsVisible = false, Margin = new Thickness(0, 8, 0, 0) };
    private readonly CancellationTokenSource updateLifetime = new();
    private readonly Button cancelUpdate = new() { Content = Ui.Get("Updates.CancelDownload"), IsVisible = false, Margin = new Thickness(10, 0, 0, 0) };
    private CancellationTokenSource? updateDownload;
    private bool checkingUpdates;

    private StackPanel CreateUpdatePanel()
    {
        StackPanel panel = new() { Margin = new Thickness(0, 0, 0, 14) };
        if (RecompLauncherEnvironment.IsActive)
        {
            panel.Children.Add(updateStatus);
            return panel;
        }
        WrapPanel buttons = new();
        buttons.Children.Add(releaseUpdate);
        buttons.Children.Add(cancelUpdate);
        cancelUpdate.Click += (_, _) => updateDownload?.Cancel();
        panel.Children.Add(buttons);
        panel.Children.Add(selectOtherRelease);
        panel.Children.Add(releaseChoices);
        panel.Children.Add(updateStatus);
        panel.Children.Add(manualUpdate);
        panel.Children.Add(updateProgress);
        manualUpdate.Click += async (_, _) =>
        {
            if (ReportDesktop.OpenUrl(manualUpdatePage.AbsoluteUri) is string failure)
            {
                await LauncherDialogs.ShowAsync(this, Ui.Get("Updates.ManualDownload"), failure + Environment.NewLine + manualUpdatePage.AbsoluteUri);
            }
        };
        releaseUpdate.Click += async (_, _) => await InstallUpdateAsync();
        selectOtherRelease.IsCheckedChanged += async (_, _) =>
        {
            releaseChoices.IsVisible = selectOtherRelease.IsChecked == true;
            RefreshReleaseSelection();
            if (selectOtherRelease.IsChecked == true && !releaseCatalogLoaded)
            {
                await LoadReleaseCatalogAsync();
            }
        };
        releaseChoices.SelectionChanged += (_, _) => RefreshReleaseSelection();
        return panel;
    }

    private static HttpClient CreateUpdateClient() => new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan };

    private void ShowManualUpdate(Uri? releasePage)
    {
        manualUpdatePage = releasePage ?? ReleaseClient.ReleasesPage;
        manualUpdate.IsVisible = true;
    }

    private async Task CheckUpdatesAsync()
    {
        if (!LauncherCapabilities.CanUpdate)
        {
            updateStatus.Text = LauncherCapabilities.UpdateStatus;
            return;
        }
        headerUpdate.IsVisible = false;
        updateStatus.Foreground = LauncherMuted;
        checkingUpdates = true;
        releaseUpdate.IsEnabled = false;
        selectOtherRelease.IsEnabled = false;
        releaseChoices.IsEnabled = false;
        try
        {
            using HttpClient http = CreateUpdateClient();
            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(updateLifetime.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            ReleaseClient client = new(http);
            Task<PackageManifest?> inventory = Task.Run(() => PackageManifest.LoadOptional(MacBundleUpdate.NormalizeRoot(AppContext.BaseDirectory)), timeout.Token);
            UpdateRelease? release = await client.GetBootstrapAsync(UpdateChannel.Release, timeout.Token);
            PackageManifest? installed = await inventory;
            string current = installed is null ? Ui.Get("Updates.Development") : Ui.Get("Updates.Installed", installed.Version, installed.BuildId[..Math.Min(8, installed.BuildId.Length)]);
            bool sameBuild = installed is not null && string.Equals(release?.BuildId, installed.BuildId, StringComparison.OrdinalIgnoreCase);
            string description = release is null ? Ui.Get("Updates.NonePublished") : Ui.Get(sameBuild ? "Updates.LatestInstalled" : "Updates.LatestAvailable", release.Tag, release.UpdatedAt.ToLocalTime());
            bool available = release is not null && !sameBuild;
            if (available && release is { RequiresManualInstall: true })
            {
                ShowManualUpdate(release.ReleasePage);
                updateStatus.Text = current + Environment.NewLine + Ui.Get("Updates.ManualDownloadRequired");
                return;
            }
            if (available && release is not null)
            {
                headerUpdateTitle.Text = Ui.Get("Updates.UpdateTo", release.Tag);
                headerUpdateDate.Text = release.UpdatedAt.ToLocalTime().ToString("yyyy.MM.dd HH:mm");
            }
            headerUpdate.IsVisible = available;
            updateStatus.Text = current + Environment.NewLine + description;
            updateStatus.Foreground = available ? LauncherSuccess : LauncherMuted;
        }
        catch (Exception exception) when (!updateLifetime.IsCancellationRequested)
        {
            updateStatus.Foreground = LauncherProblem;
            updateStatus.Text = Ui.Get("Updates.CheckFailed", exception.Message);
            ShowManualUpdate(ReleaseClient.VerifiedReleasePage(exception));
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            checkingUpdates = false;
            SetBusy(busy);
            RefreshReleaseSelection();
        }
    }

    private void RefreshReleaseSelection()
    {
        bool chooseTag = selectOtherRelease.IsChecked == true;
        ReleaseCatalogEntry? selected = releaseChoices.SelectedItem as ReleaseCatalogEntry;
        releaseUpdate.Content = chooseTag && selected is not null ? Ui.Get("Updates.Download", selected.Tag) : Ui.Get("Updates.LatestRelease");
        releaseUpdate.IsEnabled = (!busy || gameUpdateSession is not null) && !updating && !maintenanceCleaning && !checkingUpdates && LauncherCapabilities.CanUpdate && (!chooseTag || selected is not null);
    }

    private async Task LoadReleaseCatalogAsync()
    {
        updateStatus.Foreground = LauncherMuted;
        checkingUpdates = true;
        SetBusy(busy);
        try
        {
            updateStatus.Text = Ui.Get("Updates.Loading");
            using HttpClient http = CreateUpdateClient();
            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(updateLifetime.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            IReadOnlyList<ReleaseCatalogEntry> releases = await new ReleaseClient(http).GetCatalogAsync(timeout.Token);
            releaseChoices.ItemsSource = releases;
            releaseChoices.SelectedIndex = releases.Count > 0 ? 0 : -1;
            releaseCatalogLoaded = true;
            updateStatus.Foreground = releases.Count > 0 ? LauncherSuccess : LauncherMuted;
            updateStatus.Text = releases.Count > 0 ? Ui.Get("Updates.ChooseTag") : Ui.Get("Updates.NoReleases");
        }
        catch (Exception exception) when (!updateLifetime.IsCancellationRequested)
        {
            updateStatus.Foreground = LauncherProblem;
            updateStatus.Text = Ui.Get("Updates.LoadFailed", exception.Message);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            checkingUpdates = false;
            SetBusy(busy);
            RefreshReleaseSelection();
        }
    }

    private async Task InstallUpdateAsync()
    {
        string? selectedTag = selectOtherRelease.IsChecked == true ? (releaseChoices.SelectedItem as ReleaseCatalogEntry)?.Tag : null;
        if (selectOtherRelease.IsChecked == true && selectedTag is null)
        {
            return;
        }
        if (updating || maintenanceCleaning || !LauncherCapabilities.CanUpdate)
        {
            return;
        }
        updateStatus.Foreground = LauncherMuted;
        updating = true;
        SetBusy(true);
        Uri? releasePage = null;
        try
        {
            using HttpClient http = CreateUpdateClient();
            ReleaseClient client = new(http);
            UpdateRelease? release;
            using (CancellationTokenSource metadataTimeout = CancellationTokenSource.CreateLinkedTokenSource(updateLifetime.Token))
            {
                metadataTimeout.CancelAfter(TimeSpan.FromSeconds(30));
                updateStatus.Text = Ui.Get("Updates.CheckingSelected");
                if (selectedTag is not null and not "nightly")
                {
                    releasePage = ReleaseClient.PageForTag(selectedTag);
                }
                release = selectedTag is null ? await client.GetBootstrapAsync(UpdateChannel.Release, metadataTimeout.Token) : await client.GetBootstrapByTagAsync(selectedTag, metadataTimeout.Token);
            }
            if (release is null)
            {
                updateStatus.Text = Ui.Get("Updates.SelectedUnavailable");
                return;
            }
            releasePage = release.ReleasePage ?? releasePage;
            string root = MacBundleUpdate.NormalizeRoot(AppContext.BaseDirectory);
            PackageManifest installed = await Task.Run(() => PackageManifest.Read(root));
            if (string.Equals(release.BuildId, installed.BuildId, StringComparison.OrdinalIgnoreCase))
            {
                updateStatus.Text = Ui.Get("Updates.AlreadyInstalled");
                return;
            }
            if (release.RequiresManualInstall)
            {
                ShowManualUpdate(releasePage);
                updateStatus.Text = Ui.Get("Updates.ManualDownloadRequired");
                return;
            }
            string prompt = Ui.Get("Updates.DownloadPrompt", release.Name, release.Size / 1048576d, installed.Version);
            if (!await LauncherDialogs.ConfirmAsync(this, Ui.Get("Updates.InstallTitle"), prompt))
            {
                return;
            }
            updateProgress.IsVisible = true;
            updateProgress.Value = 0;
            updateStatus.Text = Ui.Get("Updates.DownloadingVerify");
            using CancellationTokenSource downloadTimeout = CancellationTokenSource.CreateLinkedTokenSource(updateLifetime.Token);
            downloadTimeout.CancelAfter(TimeSpan.FromMinutes(20));
            updateDownload = downloadTimeout;
            cancelUpdate.IsVisible = true;
            (UpdateRelease Release, string Archive)? downloaded = await UpdatePackageCache.GetArchiveWithNightlyRefreshAsync(root, client, release, latest => LauncherDialogs.ConfirmAsync(this, Ui.Get("Updates.NightlyTitle"), Ui.Get("Updates.NightlyPrompt", latest.Name, latest.Size / 1048576d)), new Progress<double>(value =>
            {
                updateProgress.Value = value * 100;
                updateStatus.Text = Ui.Get("Updates.Downloading", value);
            }), downloadTimeout.Token);
            if (downloaded is not { } package)
            {
                updateStatus.Text = Ui.Get("Updates.Cancelled");
                return;
            }
            release = package.Release;
            cancelUpdate.IsVisible = false;
            updateDownload = null;
            updateProgress.IsIndeterminate = true;
            updateStatus.Text = Ui.Get("Updates.Validating");
            using UpdateBootstrapWorkspace? bootstrap = release.UpdaterEntry is not null
                ? await Task.Run(() => UpdateBootstrapWorkspace.Extract(package.Archive, release, updateLifetime.Token))
                : null;
            if (bootstrap is null)
            {
                await Task.Run(() =>
                {
                    UpdateInstaller.Prepare(root);
                    string staged = MacBundleUpdate.StagingPath(root);
                    PackageManifest.Extract(package.Archive, staged, installed.RuntimeIdentifier);
                    PackageManifest incoming = PackageManifest.Read(staged);
                    if (release.BuildId is not null && incoming.BuildId != release.BuildId)
                    {
                        throw new InvalidDataException(Ui.Get("Updates.IdentityMismatch"));
                    }
                    UpdateInstaller.CreateJournal(root, incoming);
                });
            }
            updateProgress.IsVisible = false;
            bool gameRunning = runningGame is { HasExited: false };
            string cancelLabel = Ui.Get("Dialogs.Cancel");
            string restartPrompt = Ui.Get(gameRunning ? "Updates.RestartGame" : "Updates.RestartLauncher", cancelLabel);
            if (!await LauncherDialogs.ConfirmAsync(this, Ui.Get("Updates.RestartTitle"), restartPrompt))
            {
                updateStatus.Text = Ui.Get("Updates.KeptForLater");
                return;
            }
            if (bootstrap is not null)
            {
                await bootstrap.StartAsync(root, updateLifetime.Token);
            }
            if (runningGame is { HasExited: false } activeProcess)
            {
                using System.Diagnostics.Process process = System.Diagnostics.Process.GetProcessById(activeProcess.Id);
                GameUpdateSession control = gameUpdateSession ?? throw new InvalidOperationException(Ui.Get("Updates.NoConnection"));
                string gameDirectory = runningGameDirectory ?? throw new InvalidOperationException(Ui.Get("Updates.UnknownGameDirectory"));
                try
                {
                    updateStatus.Text = Ui.Get("Updates.Saving");
                    await control.SaveAsync(() => process.HasExited);
                    new UpdateResume(gameDirectory, control.SavePath, runningAchievementsLocalOnly, launchGame == LauncherGame.Ff7).Write(root);
                    updateStatus.Text = Ui.Get("Updates.ClosingGame");
                    await control.RequestAsync("quit", () => process.HasExited);
                    using CancellationTokenSource exitTimeout = new(TimeSpan.FromSeconds(30));
                    await process.WaitForExitAsync(exitTimeout.Token);
                }
                catch (Exception exception)
                {
                    if (!process.HasExited)
                    {
                        try
                        {
                            await control.RequestAsync("cancel-update", () => process.HasExited, TimeSpan.FromSeconds(3));
                        }
                        catch (Exception cancelException)
                        {
                            status.Text = Ui.Get("Updates.ResumeFailed", cancelException.Message);
                        }
                    }
                    if (UpdateResume.TryDelete(root) is string warning)
                    {
                        status.Text = warning;
                    }
                    throw new InvalidOperationException(Ui.Get("Updates.AutomaticStopped", exception.Message), exception);
                }
            }
            updateStatus.Foreground = LauncherSuccess;
            updateStatus.Text = Ui.Get("Updates.StartingInstaller");
            if (bootstrap is null)
            {
                await UpdateInstaller.StartHelperAsync(root);
            }
            else
            {
                bootstrap.Accept();
            }
            closingForUpdate = true;
            Close();
        }
        catch (OperationCanceledException)
        {
            updateStatus.Text = Ui.Get("Updates.CancelledOffline");
        }
        catch (Exception exception)
        {
            updateStatus.Foreground = LauncherProblem;
            updateStatus.Text = Ui.Get("Updates.Failed", exception.Message);
            ShowManualUpdate(ReleaseClient.VerifiedReleasePage(exception) ?? releasePage);
            await ShowErrorAsync(Ui.Get("Updates.InstallFailed"), exception);
        }
        finally
        {
            updateProgress.IsVisible = false;
            updateProgress.IsIndeterminate = false;
            cancelUpdate.IsVisible = false;
            updateDownload = null;
            updating = false;
            SetBusy(false);
            QueueMaintenanceRefresh();
        }
    }
}
