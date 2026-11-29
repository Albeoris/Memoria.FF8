using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Memoria.FF8.Platform;

namespace Memoria.Launcher;

internal sealed partial class LauncherWindow
{
    private readonly TextBlock maintenanceSidebarTotal = new() { Name = "MaintenanceSidebarTotal", FontSize = 11, Foreground = LauncherMuted, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock maintenanceScanStatus = LauncherDescription("Calculating storage usage…");
    private readonly TextBlock maintenanceActionStatus = LauncherDescription("");
    private readonly StackPanel maintenanceLocations = new() { Name = "MaintenanceLocations", Spacing = 10 };
    private readonly Button maintenanceRefresh = new() { Content = "Refresh", HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Button maintenanceClean = new() { Content = "Clear update downloads…", IsEnabled = false, HorizontalAlignment = HorizontalAlignment.Left };
    private TabItem? maintenanceTab;
    private MaintenanceReport? maintenanceReport;
    private bool maintenanceStarted;
    private bool maintenanceRefreshPending;
    private bool maintenanceScanning;
    private bool maintenanceCleaning;

    private TabItem CreateMaintenanceTab()
    {
        StackPanel page = LauncherPage("Maintenance", "Storage used by Memoria. Sizes are file sizes in decimal units.");
        WrapPanel actions = new();
        maintenanceRefresh.Margin = new Thickness(0, 0, 10, 8);
        maintenanceClean.Margin = new Thickness(0, 0, 0, 8);
        actions.Children.Add(maintenanceRefresh);
        actions.Children.Add(maintenanceClean);
        page.Children.Add(actions);
        page.Children.Add(maintenanceScanStatus);
        maintenanceActionStatus.IsVisible = false;
        page.Children.Add(maintenanceActionStatus);
        page.Children.Add(maintenanceLocations);

        StackPanel label = new();
        label.Children.Add(new TextBlock { Text = "Maintenance", FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
        maintenanceSidebarTotal.Text = "Calculating…";
        label.Children.Add(maintenanceSidebarTotal);
        maintenanceTab = CreateLauncherTab("Maintenance", page);
        maintenanceTab.Name = "MaintenanceTab";
        maintenanceTab.Header = label;
        AutomationProperties.SetName(maintenanceTab, $"Maintenance, {maintenanceSidebarTotal.Text}");

        maintenanceRefresh.Click += (_, _) =>
        {
            maintenanceActionStatus.IsVisible = false;
            QueueMaintenanceRefresh();
        };
        maintenanceClean.Click += async (_, _) => await CleanMaintenanceDownloadsAsync();
        launcherPages.SelectionChanged += (_, args) =>
        {
            if (ReferenceEquals(args.Source, launcherPages) && ReferenceEquals(launcherPages.SelectedItem, maintenanceTab))
            {
                QueueMaintenanceRefresh();
            }
        };
        Opened += (_, _) =>
        {
            maintenanceStarted = true;
            QueueMaintenanceRefresh();
        };
        return maintenanceTab;
    }

    private void QueueMaintenanceRefresh()
    {
        if (!maintenanceStarted || updateLifetime.IsCancellationRequested)
        {
            return;
        }
        maintenanceRefreshPending = true;
        if (!maintenanceScanning && !maintenanceCleaning)
        {
            _ = RefreshMaintenanceAsync();
        }
    }

    private async Task RefreshMaintenanceAsync()
    {
        maintenanceScanning = true;
        UpdateMaintenanceControls();
        maintenanceScanStatus.Text = "Calculating storage usage…";
        try
        {
            while (maintenanceRefreshPending && !updateLifetime.IsCancellationRequested)
            {
                maintenanceRefreshPending = false;
                string[] gameDirectories = installations.Items.OfType<GameInstallation>().Concat(ff7Installations.Items.OfType<GameInstallation>())
                    .Select(installation => installation.Directory).Distinct(ApplicationInstallation.ModPathComparer).ToArray();
                MaintenanceReport report = await Task.Run(() => MaintenanceStorage.Scan(
                    ApplicationPaths.Current, AppContext.BaseDirectory, gameDirectories, GameUpdateSession.SaveRoot, Path.GetTempPath(),
                    Environment.GetEnvironmentVariable("MEMORIA_FF8_SETTINGS_DIRECTORY"), Environment.GetEnvironmentVariable("MEMORIA_FF8_MEDIA_TOOLS"),
                    Environment.GetEnvironmentVariable("DOTNET_BUNDLE_EXTRACT_BASE_DIR"), updateLifetime.Token), updateLifetime.Token);
                if (!maintenanceRefreshPending && !updateLifetime.IsCancellationRequested)
                {
                    ShowMaintenanceReport(report);
                }
            }
        }
        catch (OperationCanceledException) when (updateLifetime.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidDataException)
        {
            maintenanceReport = null;
            maintenanceSidebarTotal.Text = "Unavailable";
            if (maintenanceTab is not null)
            {
                AutomationProperties.SetName(maintenanceTab, "Maintenance, storage unavailable");
            }
            maintenanceLocations.Children.Clear();
            maintenanceScanStatus.Text = "Could not calculate storage usage. " + exception.Message;
        }
        finally
        {
            maintenanceScanning = false;
            UpdateMaintenanceControls();
        }
    }

    internal void ShowMaintenanceReport(MaintenanceReport report)
    {
        maintenanceReport = report;
        maintenanceSidebarTotal.Text = MaintenanceStorage.FormatGigabytes(report.TotalBytes);
        if (maintenanceTab is not null)
        {
            AutomationProperties.SetName(maintenanceTab, $"Maintenance, {maintenanceSidebarTotal.Text}");
            ToolTip.SetTip(maintenanceTab, report.Incomplete ? "Storage estimate. Some files could not be measured." : null);
        }
        maintenanceScanStatus.Text = report.Incomplete
            ? $"{MaintenanceStorage.FormatBytes(report.TotalBytes)} measured. Some files could not be measured."
            : $"{MaintenanceStorage.FormatBytes(report.TotalBytes)} used.";
        maintenanceLocations.Children.Clear();
        foreach (MaintenanceLocation location in report.Locations)
        {
            maintenanceLocations.Children.Add(CreateMaintenanceLocation(location));
        }
        UpdateMaintenanceControls();
    }

    private Control CreateMaintenanceLocation(MaintenanceLocation location)
    {
        Grid heading = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("Auto,*"), ColumnSpacing = 10, RowSpacing = 5 };
        heading.Children.Add(new TextBlock { Text = location.Name, FontSize = 15, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
        TextBlock size = new() { Text = location.External ? "External" : MaintenanceStorage.FormatBytes(location.Bytes), Foreground = location.Incomplete ? LauncherWarning : LauncherText, FontWeight = FontWeight.SemiBold };

        StackPanel actions = new() { Spacing = 7, HorizontalAlignment = HorizontalAlignment.Right };
        size.HorizontalAlignment = HorizontalAlignment.Right;
        actions.Children.Add(size);
        Grid.SetColumn(actions, 1);
        Grid.SetRowSpan(actions, 2);

        StackPanel details = new() { Spacing = 5 };
        Grid.SetRow(details, 1);
        heading.Children.Add(details);
        heading.Children.Add(actions);
        if (location.Description is not null)
        {
            details.Children.Add(LauncherDescription(location.Description));
        }
        SelectableTextBlock path = new() { Text = location.Path, TextWrapping = TextWrapping.Wrap, Foreground = LauncherMuted, FontSize = 12 };
        details.Children.Add(path);
        if (location.Incomplete)
        {
            details.Children.Add(new TextBlock { Text = "Size may be incomplete.", Foreground = LauncherWarning, FontSize = 12, TextWrapping = TextWrapping.Wrap });
        }
        if (location.CanOpen)
        {
            Button open = new() { Content = "Open folder", HorizontalAlignment = HorizontalAlignment.Left };
            AutomationProperties.SetName(open, "Open folder for " + location.Name);
            open.Click += async (_, _) => await OpenMaintenanceFolderAsync(location.Path);
            actions.Children.Add(open);
        }
        return new Border { Background = LauncherSurface, BorderBrush = LauncherBorder, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Padding = new Thickness(12), Child = heading };
    }

    private async Task OpenMaintenanceFolderAsync(string path)
    {
        try
        {
            bool exists = await Task.Run(() => MaintenanceStorage.ReadAttributes(path) is { } attributes && attributes.HasFlag(FileAttributes.Directory));
            if (!exists || !await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(path)))
            {
                SetMaintenanceActionStatus("Could not open the folder.", warning: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException or InvalidDataException)
        {
            SetMaintenanceActionStatus("Could not open the folder. " + exception.Message, warning: true);
        }
    }

    private void UpdateMaintenanceControls()
    {
        maintenanceRefresh.IsEnabled = !maintenanceScanning && !maintenanceCleaning;
        maintenanceClean.IsEnabled = !maintenanceScanning && !maintenanceCleaning && !updating && maintenanceReport is { DistributionRoot: not null, Downloads.Count: > 0 };
    }

    private async Task CleanMaintenanceDownloadsAsync()
    {
        if (!maintenanceClean.IsEnabled || maintenanceReport is not { DistributionRoot: string root, Downloads.Count: > 0 } report)
        {
            return;
        }

        maintenanceCleaning = true;
        UpdateMaintenanceControls();
        RefreshReleaseSelection();
        bool refresh = false;
        try
        {
            string size = MaintenanceStorage.FormatBytes(report.Downloads.Sum(download => download.Bytes));
            bool confirmed = await LauncherDialogs.ConfirmAsync(this, "Clear update downloads", $"Remove {size} of completed engine update archives and temporary downloads older than 24 hours? Memoria can download the update again when needed.");
            if (!confirmed || updateLifetime.IsCancellationRequested)
            {
                return;
            }
            refresh = true;
            SetMaintenanceActionStatus("Clearing update downloads…");
            MaintenanceCleanup result = await Task.Run(() => MaintenanceStorage.RemoveDownloads(root, report.Downloads, updateLifetime.Token), updateLifetime.Token);
            string removed = $"Removed {MaintenanceStorage.FormatBytes(result.Bytes)} from {result.Removed} {(result.Removed == 1 ? "file" : "files")}.";
            string message = result.Skipped == 0 ? removed : $"{removed} {result.Skipped} changed or unreadable {(result.Skipped == 1 ? "file was" : "files were")} skipped.";
            SetMaintenanceActionStatus(message, warning: result.Skipped > 0);
        }
        catch (OperationCanceledException) when (updateLifetime.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidDataException)
        {
            SetMaintenanceActionStatus("Could not clear update downloads. " + exception.Message, warning: true);
        }
        finally
        {
            maintenanceCleaning = false;
            UpdateMaintenanceControls();
            RefreshReleaseSelection();
            if (refresh || maintenanceRefreshPending)
            {
                QueueMaintenanceRefresh();
            }
        }
    }

    private void SetMaintenanceActionStatus(string message, bool warning = false)
    {
        maintenanceActionStatus.Text = message;
        maintenanceActionStatus.Foreground = warning ? LauncherWarning : LauncherMuted;
        maintenanceActionStatus.IsVisible = true;
    }
}
