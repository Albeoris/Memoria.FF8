using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;

namespace Memoria.Launcher;

internal sealed partial class LauncherWindow
{
    private event Action<MaintenanceConsequence>? MaintenanceSelectionChanged;

    private static string MaintenanceActionName(MaintenanceConsequence consequence) => consequence switch
    {
        MaintenanceConsequence.Disposable => Ui.Get("Maintenance.ReviewDisposable"),
        MaintenanceConsequence.Rebuildable => Ui.Get("Maintenance.ReviewCaches"),
        MaintenanceConsequence.Review => Ui.Get("Maintenance.ReviewUntracked"),
        MaintenanceConsequence.Delete => Ui.Get("Maintenance.DeleteSaves"),
        _ => throw new ArgumentOutOfRangeException(nameof(consequence))
    };

    private Control CreateMaintenanceGroup(MaintenanceConsequence consequence, IReadOnlyList<MaintenanceLocation> locations)
    {
        (string title, string description, IBrush color) = consequence switch
        {
            MaintenanceConsequence.Disposable => (Ui.Get("Maintenance.DisposableFiles"), Ui.Get("Maintenance.DisposableDescription"), LauncherSuccess),
            MaintenanceConsequence.Rebuildable => (Ui.Get("Maintenance.RebuildableCaches"), Ui.Get("Maintenance.RebuildDescription"), LauncherWarning),
            MaintenanceConsequence.Review => (Ui.Get("Maintenance.UntrackedFiles"), Ui.Get("Maintenance.UntrackedDescription"), LauncherWarning),
            MaintenanceConsequence.Delete => (Ui.Get("Maintenance.SpecificSaves"), Ui.Get("Maintenance.SpecificSavesDescription"), LauncherProblem),
            _ => (Ui.Get("Maintenance.ProtectedStorage"), Ui.Get("Maintenance.ProtectedDescription"), LauncherMuted)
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
                    Button selectAll = new() { Content = Ui.Get("Maintenance.SelectAll"), Margin = new Thickness(0, 0, 8, 0) };
                    selectAll.Click += (_, _) =>
                    {
                        selection.UnionWith(eligible);
                        MaintenanceSelectionChanged?.Invoke(consequence);
                        UpdateMaintenanceControls();
                    };
                    controls.Children.Add(selectAll);
                }
                Button clear = new() { Content = Ui.Get("Maintenance.ClearSelection"), Margin = new Thickness(0, 0, 8, 0) };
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
                content.Children.Add(LauncherDescription(Ui.Get("Maintenance.NoneEligible")));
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
            detail = Ui.Get("Maintenance.EligibleSize", detail, eligibleSize);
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
            MaintenanceConsequence.Review => Ui.Get("Maintenance.ReviewInstructions"),
            MaintenanceConsequence.Rebuildable => Ui.Get("Maintenance.CacheInstructions"),
            MaintenanceConsequence.Delete => Ui.Get("Maintenance.SaveInstructions"),
            _ => Ui.Get("Maintenance.DisposableInstructions")
        };
        layout.Children.Add(LauncherDescription(explanation));
        StackPanel folders = new() { Spacing = 10 };
        HashSet<MaintenanceFile> selected = maintenanceSelection[consequence];
        MaintenanceLocation[] eligibleLocations = report.Locations.Where(location => location.Consequence == consequence && location.Files.Any(file => file.CanDelete)).ToArray();
        if (consequence is MaintenanceConsequence.Disposable or MaintenanceConsequence.Rebuildable)
        {
            Button all = new() { Content = Ui.Get("Maintenance.SelectAll"), HorizontalAlignment = HorizontalAlignment.Left };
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
        Button next = MaintenanceActionButton(Ui.Get("Maintenance.Continue"), consequence);
        next.Click += (_, _) => dialog.Close(true);
        actions.Children.Add(next);
        Button cancel = new() { Content = Ui.Get("Maintenance.Cancel"), IsDefault = true, IsCancel = true };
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
                summary.Text = Ui.Get("Maintenance.SelectedSize", selected.Count, MaintenanceStorage.FormatBytes(selected.Sum(file => file.Bytes)));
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
        Expander preview = new() { Header = Ui.Get("Maintenance.BrowseFiles", files.Count), HorizontalAlignment = HorizontalAlignment.Stretch };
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
                if (node.Files[0] is { Kind: MaintenanceFileKind.ModReadGeneration, Owner: { } modRoot } &&
                    (!ApplicationInstallation.ModPathComparer.Equals(directory, ModPackageReadGenerations.DirectoryFor(modRoot)) || eligible.Length != node.Files.Length))
                {
                    eligible = [];
                }
                string detail = $"{node.Name} · {MaintenanceStorage.FormatBytes(node.Files.Sum(file => file.Bytes))}";
                if (eligible.Length > 0 && eligible.Length != node.Files.Length)
                {
                    detail = Ui.Get("Maintenance.EligibleCount", detail, eligible.Length, node.Files.Length);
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
                more.Content = Ui.Get("Maintenance.ShowMore", Math.Min(pageSize, nodes.Length - position));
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
