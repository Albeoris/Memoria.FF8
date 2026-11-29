using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;

namespace Memoria.Launcher;

internal sealed partial class LauncherWindow
{
    private readonly TextBlock officialModStatus = new() { Text = Ui.Get("Updates.CheckingOfficial"), TextWrapping = TextWrapping.Wrap, Foreground = LauncherMuted };
    private readonly Button officialModDetails = new() { Content = Ui.Get("Updates.OfficialDetails"), IsEnabled = false, Margin = new Thickness(0, 0, 10, 0) };
    private readonly Button manageOfficialMods = new() { Content = Ui.Get("Updates.AdvancedInGame"), IsEnabled = false, Margin = new Thickness(0, 0, 10, 0) };
    private readonly Button refreshOfficialMods = new() { Content = Ui.Get("Updates.RefreshMods"), IsEnabled = false };
    private OfficialModNotifications? officialModNotifications;
    private CancellationTokenSource? officialModCheck;
    private long lastManualModRefresh;
    private bool officialModChecksStarted;

    private StackPanel CreateOfficialModsPanel()
    {
        StackPanel panel = new() { Spacing = 6, Margin = new Thickness(0, 12, 0, 0) };
        WrapPanel actions = new();
        actions.Children.Add(officialModDetails);
        actions.Children.Add(manageOfficialMods);
        actions.Children.Add(refreshOfficialMods);
        panel.Children.Add(officialModStatus);
        panel.Children.Add(actions);
        officialModDetails.Click += async (_, _) => await ShowOfficialModDetailsAsync();
        manageOfficialMods.Click += async (_, _) => await ManageOfficialModsAsync();
        refreshOfficialMods.Click += async (_, _) => await CheckOfficialModsAsync(force: true);
        return panel;
    }

    private Task RecheckOfficialModSelectionAsync() => officialModChecksStarted ? CheckOfficialModsAsync() : Task.CompletedTask;

    private async Task CheckOfficialModsAsync(bool force = false)
    {
        if (force)
        {
            long now = Stopwatch.GetTimestamp();
            if (lastManualModRefresh != 0 && Stopwatch.GetElapsedTime(lastManualModRefresh, now) < TimeSpan.FromSeconds(20))
            {
                return;
            }
            lastManualModRefresh = now;
        }
        await InitializeLauncherModsAsync(force);
        officialModCheck?.Cancel();
        if (installations.SelectedItem is not GameInstallation selected)
        {
            officialModNotifications = null;
            officialModDetails.IsEnabled = false;
            refreshOfficialMods.IsEnabled = false;
            officialModStatus.Text = Ui.Get("Updates.ChooseInstallation");
            UpdateOfficialModOverview();
            return;
        }
        if (SelectedResourceLanguage is not string language)
        {
            officialModNotifications = null;
            officialModDetails.IsEnabled = false;
            refreshOfficialMods.IsEnabled = false;
            officialModStatus.Text = Ui.Get("Updates.NoTextResources");
            UpdateOfficialModOverview();
            return;
        }
        string packageDirectory = AppContext.BaseDirectory;
        officialModNotifications = null;
        officialModDetails.IsEnabled = false;
        refreshOfficialMods.IsEnabled = false;
        officialModStatus.Text = Ui.Get("Updates.CheckingOfficial");
        UpdateOfficialModOverview();
        using CancellationTokenSource check = CancellationTokenSource.CreateLinkedTokenSource(updateLifetime.Token);
        officialModCheck = check;
        try
        {
            OfficialModNotifications result = await Task.Run(async () =>
            {
                OfficialCatalogSnapshot catalog = await OfficialModCatalog.RefreshAsync(OfficialModCatalog.DefaultCacheDirectory, force: force, cancellationToken: check.Token);
                string edition = GameInstallationSelection.ResolveEdition(selected.Directory).ToString();
                ApplicationPaths paths = ApplicationPaths.Current;
                ModDirectories locations = ApplicationInstallation.ResolveModDirectories(packageDirectory, selected.Directory, paths, LauncherSettings.Load(paths.LauncherSettings));
                string profile = OfficialModNotifications.StateDirectory(paths.Configuration, locations.LegacyDefault, selected.Directory, edition, language);
                string? engine = EngineBuildMetadata.ReadInstalledCompatibilityVersion(MacBundleUpdate.NormalizeRoot(packageDirectory));
                Dictionary<string, ModPackageInstallResult> installed = new(StringComparer.OrdinalIgnoreCase);
                foreach (string root in locations.Discovery)
                {
                    foreach ((string key, ModPackageInstallResult installation) in ModPackageInstaller.ReadOfficialInventory(root))
                    {
                        installed.TryAdd(key, installation);
                    }
                }
                return OfficialModNotifications.Create(catalog, profile, engine, edition, language, installed);
            }, check.Token);
            if (!check.IsCancellationRequested)
            {
                officialModNotifications = result;
                officialModStatus.Text = result.Summary;
                UpdateOfficialModOverview();
                officialModDetails.IsEnabled = result.Notices.Count > 0;
            }
        }
        catch (OperationCanceledException) when (check.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (!check.IsCancellationRequested)
            {
                officialModStatus.Text = Ui.Get("Updates.CheckOfficialFailed", exception.Message);
            }
        }
        finally
        {
            if (ReferenceEquals(officialModCheck, check))
            {
                officialModCheck = null;
                refreshOfficialMods.IsEnabled = !updateLifetime.IsCancellationRequested && installations.SelectedItem is GameInstallation;
            }
        }
    }

    private async Task ShowOfficialModDetailsAsync()
    {
        if (officialModNotifications is not { } shown)
        {
            return;
        }
        string details = string.Join("\n\n", shown.Notices.Select(notice => notice.Describe()));
        if (shown.Error is string error)
        {
            details = Ui.Get("Updates.SavedDetails", error, details);
        }
        await LauncherDialogs.ShowAsync(this, Ui.Get("Updates.OfficialTitle"), details);
        if (shown.Notices.All(notice => notice is { AcknowledgementKey: null } or { Reviewed: true }))
        {
            return;
        }
        try
        {
            OfficialModNotifications acknowledged = await Task.Run(shown.Acknowledge);
            if (ReferenceEquals(officialModNotifications, shown))
            {
                officialModNotifications = acknowledged;
                officialModStatus.Text = acknowledged.Summary;
                UpdateOfficialModOverview();
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            officialModStatus.Text = Ui.Get("Updates.ReviewFailed", exception.Message);
        }
    }

    private async Task ManageOfficialModsAsync()
    {
        if (runningGame is { HasExited: false } || await Task.Run(IsAnotherGameRunning))
        {
            await ShowRunningGameModInstructionsAsync();
            return;
        }
        await PlayAsync(openModManager: true);
    }

    private static bool IsAnotherGameRunning()
    {
        Process[] processes = Process.GetProcessesByName("Memoria.FF8");
        try
        {
            return processes.Length > 0;
        }
        finally
        {
            foreach (Process process in processes)
            {
                process.Dispose();
            }
        }
    }

    private Task ShowRunningGameModInstructionsAsync()
    {
        return LauncherDialogs.ShowAsync(this, Ui.Get("Updates.ManageTitle"), Ui.Get("Updates.ManageRunning"));
    }
}
