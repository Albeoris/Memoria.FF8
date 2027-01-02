using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;

namespace Memoria.Launcher;

internal sealed partial class LauncherWindow
{
    private sealed record MaintenanceModChoice(ModPackage Package, IReadOnlyList<MaintenanceFile> Files, string? Blocker);
    private Button? maintenanceChooseMods;

    private Control CreateMaintenanceModsGroup(MaintenanceReport report)
    {
        MaintenanceLocation[] locations = report.Locations.Where(location => location.Consequence == MaintenanceConsequence.Mods).ToArray();
        long total = locations.Sum(location => location.Bytes);
        StackPanel summary = new() { Spacing = 8 };
        summary.Children.Add(LauncherDescription(Ui.Get("Maintenance.RemoveInstalled")));
        foreach (MaintenanceLocation location in locations)
        {
            summary.Children.Add(CreateMaintenanceLocation(location));
        }
        maintenanceChooseMods = MaintenanceActionButton(Ui.Get("Maintenance.ChooseMods"), MaintenanceConsequence.Mods);
        maintenanceChooseMods.Click += async (_, _) => await ReviewMaintenanceModsAsync(report, locations);
        return CreateMaintenanceExpander(Ui.Get("Maintenance.InstalledMods"), MaintenanceStorage.FormatBytes(total), LauncherProblem, summary, maintenanceChooseMods);
    }

    private void UpdateMaintenanceModControls()
    {
        if (maintenanceChooseMods is { } button)
        {
            button.IsEnabled = !maintenanceScanning && !maintenanceCleaning && !busy && !updating;
        }
    }

    private async Task ReviewMaintenanceModsAsync(MaintenanceReport report, IReadOnlyList<MaintenanceLocation> locations)
    {
        try
        {
            await launcherModWork;
            if (updateLifetime.IsCancellationRequested || !ReferenceEquals(maintenanceReport, report))
            {
                return;
            }
            if (launcherMods is not { } runtime)
            {
                await LauncherDialogs.ShowAsync(this, Ui.Get("Maintenance.InstalledMods"), Ui.Get("Maintenance.ChooseInstallation"));
                return;
            }

            ModPackage[] installed = runtime.InstalledPackages.ToArray();
            MaintenanceFile[] files = locations.SelectMany(location => location.Files).ToArray();
            MaintenanceModChoice[] choices = await Task.Run(() =>
            {
                List<MaintenanceModChoice> result = [];
                foreach (ModPackage package in installed)
                {
                    if (!runtime.TryDescribeInstalledRemoval(package, out bool managed))
                    {
                        continue;
                    }
                    MaintenanceFile[] payload = files.Where(file => IsMaintenanceModFile(package, file.Path, managed)).ToArray();
                    if (payload.Length > 0 && payload.All(file => file.CanDelete))
                    {
                        result.Add(new(package, payload, runtime.InstalledRemovalBlocker(package)));
                    }
                }
                return result.OrderBy(choice => choice.Package.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
            }, updateLifetime.Token);
            if (!ReferenceEquals(maintenanceReport, report))
            {
                return;
            }
            MaintenanceModChoice[] selected = await ChooseMaintenanceModsAsync(choices);
            if (ReferenceEquals(launcherMods, runtime) && ReferenceEquals(maintenanceReport, report) && selected.Length > 0)
            {
                await RemoveMaintenanceModsAsync(runtime, selected);
            }
        }
        catch (OperationCanceledException) when (updateLifetime.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or System.Text.Json.JsonException)
        {
            SetMaintenanceActionStatus(Ui.Get("Maintenance.OwnershipFailed", exception.Message), warning: true);
        }
    }

    private async Task<MaintenanceModChoice[]> ChooseMaintenanceModsAsync(IReadOnlyList<MaintenanceModChoice> choices)
    {
        Window dialog = new()
        {
            Title = Ui.Get("Maintenance.ChooseModsTitle"), Width = 700, Height = 570, MinWidth = 440, MinHeight = 350,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, RequestedThemeVariant = ActualThemeVariant
        };
        StyleIncidentDialog(dialog);
        Grid layout = new() { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 12, Margin = new Thickness(20) };
        layout.Children.Add(LauncherDescription(Ui.Get("Maintenance.UninstallInstructions")));
        StackPanel list = new() { Spacing = 13 };
        if (choices.Count == 0)
        {
            list.Children.Add(LauncherDescription(Ui.Get("Maintenance.NoRemovableMods")));
        }
        HashSet<MaintenanceModChoice> selected = [];
        Button remove = MaintenanceActionButton(Ui.Get("Maintenance.Continue"), MaintenanceConsequence.Mods);
        remove.IsEnabled = false;
        remove.Click += (_, _) => dialog.Close(true);
        foreach (MaintenanceModChoice choice in choices)
        {
            StackPanel row = new() { Spacing = 4 };
            string detail = $"{choice.Package.Name} · {MaintenanceStorage.FormatBytes(choice.Files.Sum(file => file.Bytes))}";
            CheckBox check = new() { Content = LauncherDescription(detail), IsEnabled = choice.Blocker is null };
            AutomationProperties.SetName(check, detail);
            check.IsCheckedChanged += (_, _) =>
            {
                if (check.IsChecked == true)
                {
                    selected.Add(choice);
                }
                else
                {
                    selected.Remove(choice);
                }
                remove.IsEnabled = selected.Count > 0;
                remove.Content = selected.Count == 0 ? Ui.Get("Maintenance.Continue") : Ui.Get("Maintenance.ContinueSize", MaintenanceStorage.FormatBytes(selected.Sum(item => item.Files.Sum(file => file.Bytes))));
            };
            row.Children.Add(check);
            if (choice.Blocker is not null)
            {
                row.Children.Add(LauncherDescription(choice.Blocker));
            }
            string folder = Directory.Exists(choice.Package.RootDirectory) ? choice.Package.RootDirectory : Path.GetDirectoryName(choice.Package.RootDirectory)!;
            row.Children.Add(LauncherDescription(choice.Package.RootDirectory));
            Button open = new() { Content = Ui.Get("Maintenance.OpenFolder"), HorizontalAlignment = HorizontalAlignment.Left };
            open.Click += async (_, _) => await OpenMaintenanceFolderAsync(folder);
            row.Children.Add(open);
            row.Children.Add(CreateMaintenancePreview(folder, choice.Files, MaintenanceConsequence.Protected));
            list.Children.Add(row);
        }
        ScrollViewer scroll = new() { Content = list };
        Grid.SetRow(scroll, 1);
        layout.Children.Add(scroll);
        StackPanel actions = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        actions.Children.Add(remove);
        Button cancel = new() { Content = Ui.Get("Maintenance.Cancel"), IsDefault = true, IsCancel = true };
        cancel.Click += (_, _) => dialog.Close(false);
        actions.Children.Add(cancel);
        Grid.SetRow(actions, 2);
        layout.Children.Add(actions);
        dialog.Content = layout;
        return await dialog.ShowDialog<bool>(this) ? selected.ToArray() : [];
    }

    private async Task RemoveMaintenanceModsAsync(ModRuntime runtime, MaintenanceModChoice[] selected)
    {
        string names = string.Join(Environment.NewLine, selected.Select(choice => choice.Package.Name));
        await RunMaintenanceActionAsync(Ui.Get("Maintenance.DeleteModsTitle"), Ui.Get("Maintenance.ConfirmMods", names), async () =>
        {
            List<string> failures = [];
            int completed = 0;
            int removed = 0;
            SetMaintenanceProgress(0, selected.Length);
            MaintenanceReport current = await ScanMaintenanceAsync();
            Dictionary<string, MaintenanceFile> eligible = current.Locations.Where(location => location.Consequence == MaintenanceConsequence.Mods)
                .SelectMany(location => location.Files).Where(file => file.CanDelete).ToDictionary(file => file.Path, ApplicationInstallation.ModPathComparer);
            foreach (MaintenanceModChoice choice in selected)
            {
                updateLifetime.Token.ThrowIfCancellationRequested();
                SetMaintenanceActionStatus(Ui.Get("Maintenance.RemovingMod", choice.Package.Name));
                try
                {
                    await Task.Run(() =>
                    {
                        CheckMaintenanceIdle();
                        if (choice.Files.Any(file => !eligible.TryGetValue(file.Path, out MaintenanceFile? fresh) || fresh != file))
                        {
                            throw new InvalidOperationException(Ui.Get("Maintenance.ModFilesChanged"));
                        }
                        runtime.RemoveInstalledPackage(choice.Package, actual => MaintenanceStorage.ValidateModSelection(actual, choice.Files));
                    }, updateLifetime.Token);
                    removed++;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException or InvalidOperationException or System.Text.Json.JsonException)
                {
                    failures.Add($"{choice.Package.Name}: {exception.Message}");
                }
                SetMaintenanceProgress(++completed, selected.Length);
            }
            ShowMaintenanceResult(Ui.Get(removed == 1 ? "Maintenance.RemovedOneMod" : "Maintenance.RemovedMods", removed), failures);
        }, keepModRuntime: true, destructive: true);
    }

    private static bool IsMaintenanceModFile(ModPackage package, string path, bool managed)
    {
        return ApplicationInstallation.ModPathComparer.Equals(path, package.RootDirectory) ||
            managed && ApplicationInstallation.ModPathComparer.Equals(path, package.RootDirectory + ".ini") ||
            MaintenanceStorage.Within(package.RootDirectory, path);
    }
}
