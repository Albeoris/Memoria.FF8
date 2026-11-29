using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Memoria.FF8.Platform;

namespace Memoria.Launcher;

internal sealed partial class LauncherWindow
{
    private event Action<MaintenanceConsequence>? MaintenanceSelectionChanged;

    private static string MaintenanceActionName(MaintenanceConsequence consequence) => consequence switch
    {
        MaintenanceConsequence.Disposable => "Review disposable files…",
        MaintenanceConsequence.Rebuildable => "Review caches…",
        MaintenanceConsequence.Review => "Review untracked files…",
        MaintenanceConsequence.Delete => "Delete selected saves…",
        _ => throw new ArgumentOutOfRangeException(nameof(consequence))
    };

    private Control CreateMaintenanceGroup(MaintenanceConsequence consequence, IReadOnlyList<MaintenanceLocation> locations)
    {
        (string title, string description, IBrush color) = consequence switch
        {
            MaintenanceConsequence.Disposable => ("Disposable files", "Remove old logs, completed downloads and unused installer files.", LauncherSuccess),
            MaintenanceConsequence.Rebuildable => ("Rebuildable caches", "Memoria can recreate these files. The next launch or preview may take longer.", LauncherWarning),
            MaintenanceConsequence.Review => ("Review untracked files", "Memoria cannot identify these files. Expand folders and select only items you recognize and want to delete.", LauncherWarning),
            MaintenanceConsequence.Delete => ("Delete specific saves", "Choose individual saves. This permanently removes their saved progress.", LauncherProblem),
            _ => ("Protected storage", "Engine files, settings, catalogs and recovery data. Open folders to inspect them.", LauncherMuted)
        };
        StackPanel content = new() { Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
        content.Children.Add(LauncherDescription(description));
        Button? reviewAction = null;
        if (consequence != MaintenanceConsequence.Protected)
        {
            HashSet<MaintenanceFile> selection = [];
            MaintenanceFile[] eligible = locations.SelectMany(location => location.Files).Where(file => file.CanDelete).ToArray();
            maintenanceSelection[consequence] = selection;
            maintenanceFolders[consequence] = new(ApplicationInstallation.ModPathComparer);
            Button action = MaintenanceActionButton(MaintenanceActionName(consequence), consequence);
            maintenanceActions[consequence] = action;
            action.Click += async (_, _) => await CleanMaintenanceFilesAsync(consequence);
            if (eligible.Length > 0)
            {
                WrapPanel controls = new();
                if (consequence is MaintenanceConsequence.Disposable or MaintenanceConsequence.Rebuildable)
                {
                    Button selectAll = new() { Content = "Select all eligible files", Margin = new Thickness(0, 0, 8, 0) };
                    selectAll.Click += (_, _) =>
                    {
                        selection.UnionWith(eligible);
                        MaintenanceSelectionChanged?.Invoke(consequence);
                        UpdateMaintenanceControls();
                    };
                    controls.Children.Add(selectAll);
                }
                Button clear = new() { Content = "Clear selection", Margin = new Thickness(0, 0, 8, 0) };
                clear.Click += (_, _) =>
                {
                    selection.Clear();
                    maintenanceFolders[consequence].Clear();
                    MaintenanceSelectionChanged?.Invoke(consequence);
                    UpdateMaintenanceControls();
                };
                controls.Children.Add(clear);
                reviewAction = action;
                content.Children.Add(controls);
            }
            else
            {
                content.Children.Add(LauncherDescription("No files are eligible here."));
            }
        }
        foreach (MaintenanceLocation location in locations)
        {
            content.Children.Add(CreateMaintenanceLocation(location));
        }

        long total = locations.Sum(location => location.Bytes);
        long selectable = locations.SelectMany(location => location.Files).Where(file => file.CanDelete).Sum(file => file.Bytes);
        string detail = MaintenanceStorage.FormatBytes(total);
        string eligibleSize = MaintenanceStorage.FormatBytes(selectable);
        if (eligibleSize != detail && consequence != MaintenanceConsequence.Protected)
        {
            detail += $" · {eligibleSize} eligible";
        }
        return CreateMaintenanceExpander(title, detail, color, content, reviewAction);
    }

    private static Button MaintenanceActionButton(string title, MaintenanceConsequence consequence)
    {
        string background = consequence switch
        {
            MaintenanceConsequence.Disposable => "#235643",
            MaintenanceConsequence.Delete or MaintenanceConsequence.Mods => "#752D45",
            _ => "#634415"
        };
        return new Button
        {
            Content = title, HorizontalAlignment = HorizontalAlignment.Left, Foreground = Brushes.White,
            Background = new SolidColorBrush(Color.Parse(background))
        };
    }

    private async Task<bool> ReviewMaintenanceFilesAsync(MaintenanceConsequence consequence)
    {
        if (maintenanceReport is not { } report || maintenanceScanning || maintenanceCleaning || busy)
        {
            return false;
        }
        Window dialog = new()
        {
            Title = MaintenanceActionName(consequence).TrimEnd('…'), Width = 700, Height = 570, MinWidth = 440, MinHeight = 350,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, RequestedThemeVariant = ActualThemeVariant
        };
        StyleIncidentDialog(dialog);
        Grid layout = new() { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 12, Margin = new Thickness(20) };
        string explanation = consequence switch
        {
            MaintenanceConsequence.Review => "Memoria cannot identify the purpose of these items. Select only files or folders you recognize and want to delete permanently. Protected files and files created after the scan will be kept.",
            MaintenanceConsequence.Rebuildable => "Select the cached files to clear. Memoria recreates them when needed, which can make the next launch or preview take longer.",
            MaintenanceConsequence.Delete => "Select specific saves. Deleted saves and their progress cannot be recovered through Memoria.",
            _ => "Select disposable files. Clearing downloaded installers removes their offline copies. Catalogs, download records, and active recovery files are kept."
        };
        layout.Children.Add(LauncherDescription(explanation));
        StackPanel folders = new() { Spacing = 10 };
        HashSet<MaintenanceFile> selected = maintenanceSelection[consequence];
        MaintenanceLocation[] eligibleLocations = report.Locations.Where(location => location.Consequence == consequence && location.Files.Any(file => file.CanDelete)).ToArray();
        if (consequence is MaintenanceConsequence.Disposable or MaintenanceConsequence.Rebuildable)
        {
            Button all = new() { Content = "Select all eligible files", HorizontalAlignment = HorizontalAlignment.Left };
            all.Click += (_, _) =>
            {
                selected.UnionWith(eligibleLocations.SelectMany(location => location.Files).Where(file => file.CanDelete));
                MaintenanceSelectionChanged?.Invoke(consequence);
                UpdateMaintenanceControls();
            };
            folders.Children.Add(all);
        }
        foreach (MaintenanceLocation location in eligibleLocations)
        {
            StackPanel contents = new() { Spacing = 5 };
            contents.Children.Add(LauncherDescription(location.Path));
            if (location.Description is { } description)
            {
                contents.Children.Add(LauncherDescription(description));
            }
            Expander branch = CreateMaintenanceExpander(location.Name, MaintenanceStorage.FormatBytes(location.Bytes), LauncherText, contents);
            branch.Expanded += (_, args) =>
            {
                if (ReferenceEquals(args.Source, branch) && contents.Children.OfType<StackPanel>().Any() == false)
                {
                    contents.Children.Add(CreateMaintenanceFolder(location.Path, location.Files, consequence));
                }
            };
            folders.Children.Add(branch);
        }
        ScrollViewer scroll = new() { Content = folders };
        Grid.SetRow(scroll, 1);
        layout.Children.Add(scroll);

        StackPanel actions = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        TextBlock summary = LauncherDescription("");
        summary.VerticalAlignment = VerticalAlignment.Center;
        actions.Children.Add(summary);
        Button next = MaintenanceActionButton("Continue…", consequence);
        next.Click += (_, _) => dialog.Close(true);
        actions.Children.Add(next);
        Button cancel = new() { Content = "Cancel", IsDefault = true, IsCancel = true };
        cancel.Click += (_, _) => dialog.Close(false);
        actions.Children.Add(cancel);
        Grid.SetRow(actions, 2);
        layout.Children.Add(actions);
        dialog.Content = layout;

        MaintenanceSelectionChanged += UpdateSummary;
        UpdateSummary(consequence);
        try
        {
            bool proceed = await dialog.ShowDialog<bool>(this);
            return proceed && ReferenceEquals(maintenanceReport, report) && !updateLifetime.IsCancellationRequested;
        }
        finally
        {
            MaintenanceSelectionChanged -= UpdateSummary;
        }

        void UpdateSummary(MaintenanceConsequence kind)
        {
            if (kind == consequence)
            {
                next.IsEnabled = selected.Count > 0;
                summary.Text = $"{selected.Count:N0} selected · {MaintenanceStorage.FormatBytes(selected.Sum(file => file.Bytes))}";
            }
        }
    }

    private static Expander CreateMaintenanceExpander(string title, string detail, IBrush color, Control? content = null, Button? action = null)
    {
        StackPanel label = new() { Spacing = 3 };
        label.Children.Add(new TextBlock { Text = title, Foreground = color, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
        label.Children.Add(LauncherDescription(detail));
        Control header = label;
        if (action is not null)
        {
            Grid actions = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
            actions.Children.Add(label);
            Grid.SetColumn(action, 1);
            actions.Children.Add(action);
            header = actions;
        }
        Expander expander = new() { Header = header, Content = content, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(expander, $"{title}, {detail}");
        return expander;
    }

    private Expander CreateMaintenancePreview(string directory, IReadOnlyList<MaintenanceFile> files, MaintenanceConsequence consequence)
    {
        Expander preview = new() { Header = $"Browse files ({files.Count:N0})", HorizontalAlignment = HorizontalAlignment.Stretch };
        LoadMaintenanceFolderWhenExpanded(preview, directory, files, consequence);
        return preview;
    }

    private void LoadMaintenanceFolderWhenExpanded(Expander expander, string directory, IReadOnlyList<MaintenanceFile> files, MaintenanceConsequence consequence)
    {
        expander.Expanded += (_, args) =>
        {
            if (ReferenceEquals(args.Source, expander) && expander.Content is null)
            {
                expander.Content = CreateMaintenanceFolder(directory, files, consequence);
            }
        };
    }

    private StackPanel CreateMaintenanceFolder(string directory, IReadOnlyList<MaintenanceFile> files, MaintenanceConsequence consequence)
    {
        const int pageSize = 100;
        StackPanel items = new() { Spacing = 4, Margin = new Thickness(12, 4, 0, 0) };
        var nodes = files.GroupBy(file => Path.GetRelativePath(directory, file.Path).Split(Path.DirectorySeparatorChar, 2)[0])
            .Select(group => (Name: group.Key, Path: Path.Combine(directory, group.Key), Files: group.ToArray()))
            .OrderByDescending(node => node.Files.Length > 1 || !ApplicationInstallation.ModPathComparer.Equals(node.Path, node.Files[0].Path))
            .ThenBy(node => node.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        int position = 0;
        Button more = new() { HorizontalAlignment = HorizontalAlignment.Left };
        more.Click += (_, _) => AddPage();
        AddPage();
        return items;

        void AddPage()
        {
            items.Children.Remove(more);
            int end = Math.Min(nodes.Length, position + pageSize);
            for (; position < end; position++)
            {
                var node = nodes[position];
                bool folder = !ApplicationInstallation.ModPathComparer.Equals(node.Path, node.Files[0].Path);
                MaintenanceFile[] eligible = consequence == MaintenanceConsequence.Protected ? [] : node.Files.Where(file => file.CanDelete).ToArray();
                string detail = $"{node.Name} · {MaintenanceStorage.FormatBytes(node.Files.Sum(file => file.Bytes))}";
                if (eligible.Length > 0 && eligible.Length != node.Files.Length)
                {
                    detail += $" ({eligible.Length:N0} of {node.Files.Length:N0} files eligible)";
                }
                Control label = eligible.Length == 0 || (folder && consequence == MaintenanceConsequence.Delete)
                    ? LauncherDescription(detail)
                    : CreateMaintenanceCheckbox(detail, eligible, consequence, folder ? node.Path : null);
                if (folder)
                {
                    Expander branch = new() { Header = label, HorizontalAlignment = HorizontalAlignment.Stretch };
                    AutomationProperties.SetName(branch, detail);
                    LoadMaintenanceFolderWhenExpanded(branch, node.Path, node.Files, consequence);
                    items.Children.Add(branch);
                }
                else
                {
                    items.Children.Add(label);
                }
            }
            if (position < nodes.Length)
            {
                more.Content = $"Show {Math.Min(pageSize, nodes.Length - position):N0} more";
                items.Children.Add(more);
            }
        }
    }

    private CheckBox CreateMaintenanceCheckbox(string text, MaintenanceFile[] files, MaintenanceConsequence consequence, string? folder)
    {
        CheckBox check = new() { Content = LauncherDescription(text) };
        AutomationProperties.SetName(check, text);
        HashSet<MaintenanceFile> selection = maintenanceSelection[consequence];
        bool synchronizing = false;
        check.IsCheckedChanged += (_, _) =>
        {
            if (synchronizing)
            {
                return;
            }
            if (check.IsChecked == true)
            {
                selection.UnionWith(files);
                if (folder is not null && consequence == MaintenanceConsequence.Review)
                {
                    maintenanceFolders[consequence].Add(folder);
                }
            }
            else
            {
                selection.ExceptWith(files);
                if (folder is not null && consequence == MaintenanceConsequence.Review)
                {
                    maintenanceFolders[consequence].Remove(folder);
                }
            }
            MaintenanceSelectionChanged?.Invoke(consequence);
            UpdateMaintenanceControls();
        };
        MaintenanceSelectionChanged += Synchronize;
        check.DetachedFromLogicalTree += (_, _) => MaintenanceSelectionChanged -= Synchronize;
        Synchronize(consequence);
        return check;

        void Synchronize(MaintenanceConsequence kind)
        {
            if (kind != consequence)
            {
                return;
            }
            synchronizing = true;
            int count = files.Count(selection.Contains);
            check.IsChecked = count == files.Length ? true : count == 0 ? false : null;
            synchronizing = false;
        }
    }
}
