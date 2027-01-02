using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;

namespace Memoria.Launcher;

internal sealed partial class LauncherWindow
{
    private readonly TextBlock maintenanceSidebarTotal = new() { Name = "MaintenanceSidebarTotal", FontSize = 11, Foreground = LauncherMuted, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock maintenanceScanStatus = LauncherDescription(Ui.Get("Maintenance.CalculatingUsage"));
    private readonly TextBlock maintenanceActionStatus = LauncherDescription("");
    private readonly TextBlock maintenanceAvailability = LauncherDescription("");
    private readonly ProgressBar maintenanceProgress = new() { Name = "MaintenanceProgress", IsVisible = false, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly StackPanel maintenanceLocations = new() { Name = "MaintenanceLocations", Spacing = 10 };
    private readonly Button maintenanceRefresh = new() { Content = Ui.Get("Maintenance.Refresh"), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Dictionary<MaintenanceConsequence, Button> maintenanceActions = [];
    private readonly Dictionary<MaintenanceConsequence, HashSet<MaintenanceFile>> maintenanceSelection = [];
    private readonly Dictionary<MaintenanceConsequence, HashSet<string>> maintenanceFolders = [];
    private TabItem? maintenanceTab;
    private MaintenanceReport? maintenanceReport;
    private bool maintenanceStarted;
    private bool maintenanceRefreshPending;
    private bool maintenanceScanning;
    private bool maintenanceCleaning;

    private TabItem CreateMaintenanceTab()
    {
        StackPanel page = LauncherPage(Ui.Get("Maintenance.Title"), Ui.Get("Maintenance.Description"));
        WrapPanel actions = new();
        maintenanceRefresh.Margin = new Thickness(0, 0, 10, 8);
        actions.Children.Add(maintenanceRefresh);
        page.Children.Add(actions);
        page.Children.Add(maintenanceScanStatus);
        page.Children.Add(maintenanceAvailability);
        maintenanceActionStatus.IsVisible = false;
        page.Children.Add(maintenanceActionStatus);
        page.Children.Add(maintenanceProgress);
        page.Children.Add(maintenanceLocations);

        StackPanel label = new();
        label.Children.Add(new TextBlock { Text = Ui.Get("Maintenance.Title"), FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
        maintenanceSidebarTotal.Text = Ui.Get("Maintenance.Calculating");
        label.Children.Add(maintenanceSidebarTotal);
        maintenanceTab = CreateLauncherTab(label, page);
        maintenanceTab.Name = "MaintenanceTab";
        AutomationProperties.SetName(maintenanceTab, Ui.Get("Maintenance.AccessibleTotal", maintenanceSidebarTotal.Text));

        maintenanceRefresh.Click += (_, _) =>
        {
            maintenanceActionStatus.IsVisible = false;
            QueueMaintenanceRefresh();
        };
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
        maintenanceScanStatus.Text = Ui.Get("Maintenance.CalculatingUsage");
        try
        {
            while (maintenanceRefreshPending && !updateLifetime.IsCancellationRequested)
            {
                maintenanceRefreshPending = false;
                MaintenanceReport report = await ScanMaintenanceAsync();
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
            maintenanceSidebarTotal.Text = Ui.Get("Maintenance.Unavailable");
            if (maintenanceTab is not null)
            {
                AutomationProperties.SetName(maintenanceTab, Ui.Get("Maintenance.AccessibleUnavailable"));
            }
            maintenanceLocations.Children.Clear();
            maintenanceScanStatus.Text = Ui.Get("Maintenance.ScanFailed", exception.Message);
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
            AutomationProperties.SetName(maintenanceTab, Ui.Get("Maintenance.AccessibleTotal", maintenanceSidebarTotal.Text));
            ToolTip.SetTip(maintenanceTab, report.Incomplete ? Ui.Get("Maintenance.Estimate") : null);
        }
        maintenanceScanStatus.Text = report.Incomplete
            ? Ui.Get("Maintenance.Measured", MaintenanceStorage.FormatBytes(report.TotalBytes))
            : Ui.Get("Maintenance.Used", MaintenanceStorage.FormatBytes(report.TotalBytes));
        maintenanceLocations.Children.Clear();
        maintenanceActions.Clear();
        maintenanceSelection.Clear();
        maintenanceFolders.Clear();
        foreach (MaintenanceConsequence consequence in new[] { MaintenanceConsequence.Disposable, MaintenanceConsequence.Rebuildable, MaintenanceConsequence.Review, MaintenanceConsequence.Delete })
        {
            maintenanceLocations.Children.Add(CreateMaintenanceGroup(consequence, report.Locations.Where(location => location.Consequence == consequence).ToArray()));
        }
        maintenanceLocations.Children.Add(CreateMaintenanceModsGroup(report));
        maintenanceLocations.Children.Add(CreateMaintenanceGroup(MaintenanceConsequence.Protected, report.Locations.Where(location => location.Consequence == MaintenanceConsequence.Protected).ToArray()));
        UpdateMaintenanceControls();
    }

    private Control CreateMaintenanceLocation(MaintenanceLocation location)
    {
        Grid heading = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("Auto,*"), ColumnSpacing = 10, RowSpacing = 5 };
        heading.Children.Add(new TextBlock { Text = location.Name, FontSize = 15, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
        TextBlock size = new() { Text = location.External ? Ui.Get("Maintenance.External") : MaintenanceStorage.FormatBytes(location.Bytes), Foreground = location.Incomplete ? LauncherWarning : LauncherText, FontWeight = FontWeight.SemiBold };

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
            details.Children.Add(new TextBlock { Text = Ui.Get("Maintenance.IncompleteSize"), Foreground = LauncherWarning, FontSize = 12, TextWrapping = TextWrapping.Wrap });
        }
        if (location.CanOpen)
        {
            Button open = new() { Content = Ui.Get("Maintenance.OpenFolder"), HorizontalAlignment = HorizontalAlignment.Left };
            AutomationProperties.SetName(open, Ui.Get("Maintenance.OpenNamedFolder", location.Name));
            open.Click += async (_, _) => await OpenMaintenanceFolderAsync(location.Path);
            actions.Children.Add(open);
        }
        StackPanel row = new() { Spacing = 8 };
        row.Children.Add(heading);
        if (location.Files.Count > 0)
        {
            row.Children.Add(CreateMaintenancePreview(location.Path, location.Files,
                location.Consequence == MaintenanceConsequence.Mods ? MaintenanceConsequence.Protected : location.Consequence));
        }
        return new Border { Background = LauncherSurface, BorderBrush = LauncherBorder, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Padding = new Thickness(12), Child = row };
    }

    private async Task OpenMaintenanceFolderAsync(string path)
    {
        try
        {
            bool exists = await Task.Run(() => MaintenanceStorage.ReadAttributes(path) is { } attributes && attributes.HasFlag(FileAttributes.Directory));
            if (!exists || !await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(path)))
            {
                SetMaintenanceActionStatus(Ui.Get("Maintenance.OpenFailed"), warning: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException or InvalidDataException)
        {
            SetMaintenanceActionStatus(Ui.Get("Maintenance.OpenError", exception.Message), warning: true);
        }
    }

    private void UpdateMaintenanceControls()
    {
        maintenanceRefresh.IsEnabled = !maintenanceScanning && !maintenanceCleaning;
        restartForLanguage.IsEnabled = !busy && !maintenanceCleaning;
        maintenanceAvailability.IsVisible = runningGame is not null;
        maintenanceAvailability.Text = Ui.Get("Maintenance.CloseGame");
        foreach ((MaintenanceConsequence consequence, Button action) in maintenanceActions)
        {
            HashSet<MaintenanceFile> selected = maintenanceSelection[consequence];
            action.IsEnabled = !maintenanceScanning && !maintenanceCleaning && !busy && !updating;
            action.Content = selected.Count == 0 ? MaintenanceActionName(consequence) :
                $"{MaintenanceActionName(consequence)} ({MaintenanceStorage.FormatBytes(selected.Sum(file => file.Bytes))})";
        }
        UpdateMaintenanceModControls();
    }

    private Task<MaintenanceReport> ScanMaintenanceAsync()
    {
        string[] gameDirectories = installations.Items.OfType<GameInstallation>().Concat(ff7Installations.Items.OfType<GameInstallation>())
            .Select(installation => installation.Directory).Concat(new[] { selectedModelSourceDirectory }.OfType<string>())
            .Distinct(ApplicationInstallation.ModPathComparer).ToArray();
        return Task.Run(() => MaintenanceStorage.Scan(
            ApplicationPaths.Current, AppContext.BaseDirectory, gameDirectories, GameUpdateSession.SaveRoot, Path.GetTempPath(),
            Environment.GetEnvironmentVariable("MEMORIA_FF8_SETTINGS_DIRECTORY"), Environment.GetEnvironmentVariable("MEMORIA_FF8_MEDIA_TOOLS"),
            Environment.GetEnvironmentVariable("DOTNET_BUNDLE_EXTRACT_BASE_DIR"), updateLifetime.Token), updateLifetime.Token);
    }

    private static void CheckMaintenanceIdle()
    {
        if (IsAnotherGameRunning())
        {
            throw new InvalidOperationException(Ui.Get("Maintenance.CloseMemoria"));
        }
        foreach (string name in new[] { "Memoria.Launcher", "Memoria.Launche", "Memoria.FF8", "Memoria.FF7", "FF8_EN", "FFVIII", "FFVIII_EN", "FFVIII_Remastered" })
        {
            foreach (System.Diagnostics.Process process in System.Diagnostics.Process.GetProcessesByName(name))
            {
                using (process)
                {
                    if (process.Id != Environment.ProcessId && !process.HasExited)
                    {
                        throw new InvalidOperationException(Ui.Get("Maintenance.CloseOtherInstances"));
                    }
                }
            }
        }
    }

    private async Task RunMaintenanceActionAsync(string title, string prompt, Func<Task> perform, bool suspendModLibrary = false, bool keepModRuntime = false, bool destructive = false)
    {
        if (launcherModLibrary is null)
        {
            await launcherModWork;
        }
        if (maintenanceCleaning || maintenanceScanning || busy || updating || updateLifetime.IsCancellationRequested)
        {
            return;
        }

        maintenanceCleaning = true;
        bool refresh = false;
        bool restoreModLibrary = (suspendModLibrary || keepModRuntime) && launcherModLibrary is not null;
        SetBusy(true);
        ModRuntime? retained = keepModRuntime ? launcherMods : null;
        try
        {
            await Task.Run(CheckMaintenanceIdle, updateLifetime.Token);
            bool confirmed = await LauncherDialogs.Create(title, prompt, true, destructive ? Ui.Get("Maintenance.DeletePermanently") : Ui.Get("Maintenance.RemoveFiles")).ShowDialog<bool>(this);
            if (!confirmed || updateLifetime.IsCancellationRequested)
            {
                return;
            }
            refresh = true;
            SetMaintenanceActionStatus(Ui.Get("Maintenance.CheckingActivity"));
            await Task.Run(CheckMaintenanceIdle, updateLifetime.Token);
            using IDisposable storage = MaintenanceStorageLease.BeginMaintenance();
            if (restoreModLibrary)
            {
                if (launcherModLibrary?.HasActiveWork == true)
                {
                    throw new InvalidOperationException(Ui.Get("Maintenance.PauseModWork"));
                }
                await StopLauncherModLibraryAsync(retainRuntime: keepModRuntime);
            }
            await perform();
        }
        catch (OperationCanceledException) when (updateLifetime.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidDataException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            SetMaintenanceActionStatus(Ui.Get("Maintenance.Stopped", exception.Message), warning: true);
        }
        finally
        {
            if (retained is not null && !ReferenceEquals(retained, launcherMods))
            {
                retained.Dispose();
            }
            maintenanceProgress.IsVisible = false;
            maintenanceCleaning = false;
            SetBusy(false);
            if (restoreModLibrary && launcherModLibrary is null && !updateLifetime.IsCancellationRequested)
            {
                await InitializeLauncherModsAsync();
            }
            if (refresh || maintenanceRefreshPending)
            {
                QueueMaintenanceRefresh();
            }
        }
    }

    private async Task CleanMaintenanceFilesAsync(MaintenanceConsequence consequence)
    {
        if (!await ReviewMaintenanceFilesAsync(consequence))
        {
            return;
        }
        MaintenanceFile[] selected = maintenanceSelection[consequence].ToArray();
        string[] selectedFolders = maintenanceFolders[consequence].ToArray();
        if (selected.Length == 0)
        {
            return;
        }
        string size = MaintenanceStorage.FormatBytes(selected.Sum(file => file.Bytes));
        string warning = consequence switch
        {
            MaintenanceConsequence.Delete => Ui.Get("Maintenance.DeleteWarning"),
            MaintenanceConsequence.Review => Ui.Get("Maintenance.ReviewWarning"),
            MaintenanceConsequence.Rebuildable => Ui.Get("Maintenance.RebuildWarning"),
            _ => Ui.Get("Maintenance.DisposableWarning")
        };
        await RunMaintenanceActionAsync(MaintenanceActionName(consequence).TrimEnd('…'),
            Ui.Get("Maintenance.ConfirmFiles", selected.Length, size, warning), async () =>
        {
            SetMaintenanceProgress(0, selected.Length);
            MaintenanceReport current = await ScanMaintenanceAsync();
            Progress<MaintenanceProgress> progress = new(update =>
            {
                SetMaintenanceProgress(update.Completed, selected.Length);
                SetMaintenanceActionStatus(update.Message);
            });
            MaintenanceDeletion result = await Task.Run(() => MaintenanceStorage.DeleteFiles(current, selected, CheckMaintenanceIdle, progress, updateLifetime.Token, selectedFolders), updateLifetime.Token);
            string removed = selected.Any(file => file.Kind == MaintenanceFileKind.ModReadGeneration)
                ? Ui.Get("Maintenance.RemovedEntries", result.Removed)
                : Ui.Get(result.Removed == 1 ? "Maintenance.RemovedOneFile" : "Maintenance.RemovedFiles", MaintenanceStorage.FormatBytes(result.Bytes), result.Removed);
            ShowMaintenanceResult(removed, result.Failures);
        }, suspendModLibrary: selected.Any(file => file.Kind is MaintenanceFileKind.ModDownload or MaintenanceFileKind.RemoteCatalog), destructive: consequence is MaintenanceConsequence.Delete or MaintenanceConsequence.Review);
    }

    private void SetMaintenanceProgress(int completed, int total)
    {
        maintenanceProgress.Maximum = total;
        maintenanceProgress.Value = completed;
        maintenanceProgress.IsVisible = true;
    }

    private void ShowMaintenanceResult(string message, IReadOnlyList<string> failures)
    {
        if (failures.Count == 0)
        {
            SetMaintenanceActionStatus(message);
            return;
        }
        SetMaintenanceActionStatus(Ui.Get("Maintenance.ResultIssues", message, failures.Count, string.Join(Environment.NewLine, failures.Take(5))) +
            (failures.Count > 5 ? Environment.NewLine + Ui.Get("Maintenance.RefreshRemaining") : ""), warning: true);
    }

    private void SetMaintenanceActionStatus(string message, bool warning = false)
    {
        maintenanceActionStatus.Text = message;
        maintenanceActionStatus.Foreground = warning ? LauncherWarning : LauncherMuted;
        maintenanceActionStatus.IsVisible = true;
    }
}
