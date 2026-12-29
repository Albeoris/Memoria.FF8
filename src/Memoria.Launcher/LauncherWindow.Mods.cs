using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Memoria.FF8;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;
using Memoria.FF8.Resources;
using Memoria.Launcher.Controller;

namespace Memoria.Launcher;

internal sealed partial class LauncherWindow
{
    private readonly ListBox launcherModRows = new() { MinWidth = 180, Background = LauncherSurface, BorderBrush = LauncherBorder, BorderThickness = new Thickness(1) };
    private readonly StackPanel launcherModDetails = new() { Spacing = 8 };
    private readonly ScrollViewer launcherModDetailScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly Button launcherModClearFilters = LauncherModButton(Ui.Get("Mods.ClearFilters"));
    private readonly Button launcherModPrevious = LauncherModButton(Ui.Get("Mods.Previous"));
    private readonly Button launcherModNext = LauncherModButton(Ui.Get("Mods.Next"));
    private readonly Button launcherModExpand = LauncherModButton(Ui.Get("Mods.ExpandDetails"));
    private readonly Button launcherModIssues = LauncherModButton(Ui.Get("Mods.ViewIssues"));
    private readonly Button launcherModComplete = LauncherModButton(Ui.Get("Mods.DownloadMissing"));
    private readonly Button launcherModRefresh = LauncherModButton(Ui.Get("Mods.Refresh"));
    private string? launcherModInitializationError;
    private (LauncherModRow Row, ModLibraryInstallation? Managed, bool Busy, bool TargetSupported, bool OfficialSupported, string? Language)? launcherModRenderedCard;
    private Action<ModLibraryJob>? updateLauncherModInspection;
    private string launcherModIssueText = "";
    private string launcherModDetailText = "";
    private RemoteModEntry[] launcherModMissing = [];
    private readonly TextBlock launcherModActionStatus = new() { Foreground = LauncherMuted, TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly HashSet<string> expandedLauncherCompatibility = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ListBoxItem> launcherModItems = new(StringComparer.Ordinal);
    private LauncherModRow[] launcherModVisible = [];
    private string? launcherModSelectedKey;
    private readonly string?[] launcherModTabSelections = new string?[3];
    private bool launcherModChangingRows;
    private const string LauncherMemoriaGroupKey = "group:Memoria";
    private bool launcherMemoriaExpanded;
    private LauncherModRow[] launcherMemoriaComponents = [];


    internal sealed record LauncherModRow(string Key, string Name, string Description, string Category, ModPackageView? Installed, RemoteModEntry? Entry)
    {
        public ModLibraryJob? Job { get; init; }
        public string DisplayName => ModCatalogSource.ListName(Name, Entry, Installed?.Package);
        public bool IsMemoria => Entry?.Official is not null || Installed is not null && ModRuntime.SettingsGroupId(Installed.Package) == ModRuntime.MemoriaPackageId;
    }

    internal sealed record LauncherModCategory(string? Name, int Count)
    {
        public override string ToString() => Ui.Get("Mods.CategoryCount", Name ?? Ui.Get("Mods.AllCategories"), Count);
    }
    private static string[] LauncherModFilters => [Ui.Get("Mods.AllMods"), Ui.Get("Mods.CheckRequired"), Ui.Get("Mods.Installed"), Ui.Get("Mods.Downloads"), Ui.Get("Mods.NeedsAttention"), Ui.Get("Mods.OfficialMods")];
    private readonly TextBox launcherModSearch = new() { Watermark = Ui.Get("Mods.SearchPlaceholder"), MinWidth = 100, MinHeight = 32 };
    private readonly ComboBox launcherModCategory = new() { ItemsSource = new[] { new LauncherModCategory(null, 0) }, SelectedIndex = 0, MinWidth = 128, MaxWidth = 170, MinHeight = 32 };
    private readonly ComboBox launcherModFilter = new() { ItemsSource = LauncherModFilters, SelectedIndex = 0, MinWidth = 120, MinHeight = 32 };
    private readonly TextBlock launcherModSummary = new() { Foreground = LauncherMuted, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, FontSize = 13 };
    private readonly TabControl launcherModTabs = new();
    private readonly DispatcherTimer launcherModTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private ModRuntime? launcherMods;
    private ModLibraryService? launcherModLibrary;
    private string? launcherModIdentity;
    private (string Directory, GameLanguageProfile Profile)? launcherModTarget;
    private long launcherModRevision = -1;
    private long launcherModGeneration = -1;
    private int launcherModInitialization;
    private bool launcherModChangingFilter;
    private Task launcherModStopping = Task.CompletedTask;
    private Task launcherModWork = Task.CompletedTask;
    private bool preparingLauncherMods;

    private static Button LauncherModButton(string label)
    {
        return new Button { Content = label, MinHeight = 30, Padding = new Thickness(9, 4) };
    }

    private Control CreateModsPage()
    {
        Grid page = new() { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 8 };
        StackPanel header = new() { Spacing = 6 };
        Grid navigation = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        launcherModTabs.FontSize = 14;
        launcherModTabs.MinHeight = 0;
        launcherModTabs.Height = 34;
        launcherModTabs.ItemsSource = new[] { Ui.Get("Mods.Installed"), Ui.Get("Mods.Catalog"), Ui.Get("Mods.Downloads") }.Select(title => new TabItem { Header = title, FontSize = 14, MinHeight = 0, Height = 34, Padding = new Thickness(8, 4) }).ToArray();
        launcherModTabs.SelectedIndex = 0;
        launcherModTabs.SelectionChanged += (_, _) =>
        {
            if (!launcherModChangingFilter && launcherModTabs.SelectedIndex >= 0)
            {
                launcherModSelectedKey = launcherModTabSelections[launcherModTabs.SelectedIndex];
                launcherModDetailScroll.Offset = default;
                RenderLauncherMods();
            }
        };
        navigation.Children.Add(launcherModTabs);
        launcherModRefresh.Click += async (_, _) => await CheckOfficialModsAsync(force: true);
        Grid.SetColumn(launcherModRefresh, 1);
        navigation.Children.Add(launcherModRefresh);
        header.Children.Add(navigation);
        if (ApplicationPaths.Current.RecompLauncherData is null)
        {
            header.Children.Add(CreateLauncherModLocationControl());
        }

        Grid filters = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), ColumnSpacing = 8 };
        filters.Children.Add(launcherModSearch);
        Grid.SetColumn(launcherModCategory, 1);
        filters.Children.Add(launcherModCategory);
        Grid.SetColumn(launcherModFilter, 2);
        filters.Children.Add(launcherModFilter);
        Grid.SetColumn(launcherModClearFilters, 3);
        filters.Children.Add(launcherModClearFilters);
        launcherModSearch.TextChanged += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(launcherModSearch.Text))
            {
                launcherMemoriaExpanded = true;
            }
            LauncherModFilterChanged();
        };
        launcherModCategory.SelectionChanged += (_, _) => LauncherModFilterChanged();
        launcherModFilter.SelectionChanged += (_, _) => LauncherModFilterChanged();
        launcherModClearFilters.Click += (_, _) => ClearLauncherModFilters();
        AutomationProperties.SetName(launcherModSearch, Ui.Get("Mods.Search"));
        AutomationProperties.SetName(launcherModCategory, Ui.Get("Mods.Category"));
        AutomationProperties.SetName(launcherModFilter, Ui.Get("Mods.Status"));
        header.Children.Add(filters);

        Grid status = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 8 };
        status.Children.Add(launcherModSummary);
        Grid.SetColumn(launcherModComplete, 1);
        status.Children.Add(launcherModComplete);
        Grid.SetColumn(launcherModIssues, 2);
        status.Children.Add(launcherModIssues);
        launcherModComplete.Click += (_, _) =>
        {
            if (launcherModLibrary is { } library)
            {
                QueueMissingLauncherMods(launcherModMissing, library.View);
            }
        };
        launcherModIssues.Click += async (_, _) => await ShowLauncherModDetailsAsync(Ui.Get("Mods.LibraryIssues"), launcherModIssueText);
        header.Children.Add(status);
        header.Children.Add(launcherModActionStatus);
        page.Children.Add(header);

        Grid collection = new() { ColumnDefinitions = new ColumnDefinitions("2*,10,3*"), RowDefinitions = new RowDefinitions("*,Auto"), RowSpacing = 6 };
        collection.ColumnDefinitions[0].MinWidth = 180;
        collection.ColumnDefinitions[2].MinWidth = 220;
        ScrollViewer.SetHorizontalScrollBarVisibility(launcherModRows, ScrollBarVisibility.Disabled);
        collection.Children.Add(launcherModRows);
        Border divider = new() { Width = 1, Background = LauncherBorder, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false };
        Grid.SetColumn(divider, 1);
        Grid.SetRowSpan(divider, 2);
        collection.Children.Add(divider);
        GridSplitter splitter = new() { ResizeDirection = GridResizeDirection.Columns, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent };
        Grid.SetColumn(splitter, 1);
        Grid.SetRowSpan(splitter, 2);
        AutomationProperties.SetName(splitter, Ui.Get("Mods.ResizeModList"));
        ToolTip.SetTip(splitter, Ui.Get("Mods.ResizeList"));
        collection.Children.Add(splitter);

        launcherModDetailScroll.Content = launcherModDetails;
        Grid.SetColumn(launcherModDetailScroll, 2);
        collection.Children.Add(launcherModDetailScroll);
        StackPanel rowNavigation = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
        rowNavigation.Children.Add(launcherModPrevious);
        rowNavigation.Children.Add(launcherModNext);
        Grid.SetRow(rowNavigation, 1);
        collection.Children.Add(rowNavigation);
        Grid.SetColumn(launcherModExpand, 2);
        Grid.SetRow(launcherModExpand, 1);
        launcherModExpand.HorizontalAlignment = HorizontalAlignment.Left;
        collection.Children.Add(launcherModExpand);
        launcherModPrevious.Click += (_, _) => MoveLauncherModSelection(-1);
        launcherModNext.Click += (_, _) => MoveLauncherModSelection(1);
        launcherModExpand.Click += async (_, _) => await ShowLauncherModDetailsAsync(Ui.Get("Mods.Details"), launcherModDetailText);
        Grid.SetRow(collection, 1);
        page.Children.Add(collection);

        launcherModRows.SelectionChanged += (_, _) =>
        {
            if (!launcherModChangingRows && launcherModRows.SelectedItem is ListBoxItem { Tag: string key })
            {
                launcherModSelectedKey = key;
                if (launcherModTabs.SelectedIndex >= 0)
                {
                    launcherModTabSelections[launcherModTabs.SelectedIndex] = key;
                }
                launcherModDetailScroll.Offset = default;
                RenderLauncherModDetails();
            }
        };
        launcherModRows.AddHandler(KeyDownEvent, (_, input) =>
        {
            if (input.Key == Key.Enter && launcherModRows.SelectedIndex >= 0)
            {
                if (launcherModSelectedKey == LauncherMemoriaGroupKey)
                {
                    ToggleLauncherMemoriaGroup();
                }
                else
                {
                    launcherModExpand.Focus();
                }
                input.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
        ControllerNavigation.SetListCommitAction(launcherModRows, () =>
        {
            if (launcherModSelectedKey == LauncherMemoriaGroupKey)
            {
                ToggleLauncherMemoriaGroup();
            }
            else if (launcherModExpand.IsEnabled)
            {
                launcherModExpand.Focus(NavigationMethod.Directional);
            }
        });
        page.AddHandler(KeyDownEvent, (_, input) =>
        {
            if (input.Key == Key.F && input.KeyModifiers == KeyModifiers.Control)
            {
                launcherModSearch.Focus();
                launcherModSearch.SelectAll();
                input.Handled = true;
            }
            else if (input.Key == Key.Escape && launcherModSearch.IsKeyboardFocusWithin && !string.IsNullOrEmpty(launcherModSearch.Text))
            {
                launcherModSearch.Text = "";
                input.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
        launcherModTimer.Tick += async (_, _) => await PollLauncherModsAsync();
        return page;
    }

    private void LauncherModFilterChanged()
    {
        if (!launcherModChangingFilter)
        {
            RenderLauncherMods();
        }
    }

    private void ResetLauncherModGame()
    {
        launcherModSelectedKey = null;
        Array.Clear(launcherModTabSelections);
        launcherModRenderedCard = null;
        launcherModDetailScroll.Offset = default;
        launcherModActionStatus.IsVisible = false;
        launcherMemoriaExpanded = false;
        ClearLauncherModFilters(focus: false);
    }

    private void ClearLauncherModFilters(bool focus = true)
    {
        launcherModChangingFilter = true;
        launcherModSearch.Text = "";
        launcherModCategory.SelectedIndex = 0;
        launcherModFilter.SelectedIndex = 0;
        launcherModChangingFilter = false;
        if (focus)
        {
            launcherModSearch.Focus();
        }
        RenderLauncherMods();
    }

    private void MoveLauncherModSelection(int direction)
    {
        int index = launcherModRows.SelectedIndex + direction;
        if (index >= 0 && index < launcherModRows.ItemCount)
        {
            launcherModRows.SelectedIndex = index;
            launcherModRows.ScrollIntoView(index);
        }
    }

    private void ToggleLauncherMemoriaGroup()
    {
        launcherMemoriaExpanded = !launcherMemoriaExpanded;
        launcherModSelectedKey = LauncherMemoriaGroupKey;
        launcherModDetailScroll.Offset = default;
        RenderLauncherMods();
    }

    private async Task ShowLauncherModDetailsAsync(string title, string detail)
    {
        Window dialog = new() { Title = title, Width = 720, Height = 440, MinWidth = 360, MinHeight = 240, WindowStartupLocation = WindowStartupLocation.CenterOwner, RequestedThemeVariant = ActualThemeVariant };
        Grid layout = new() { Margin = new Thickness(18), RowDefinitions = new RowDefinitions("*,Auto"), RowSpacing = 12 };
        ScrollViewer scroll = new() { Content = new SelectableTextBlock { Text = detail, TextWrapping = TextWrapping.Wrap }, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = true };
        layout.Children.Add(scroll);
        StackPanel actions = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        Button maximize = LauncherModButton(Ui.Get("Mods.Maximize"));
        maximize.Click += (_, _) =>
        {
            dialog.WindowState = dialog.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            maximize.Content = dialog.WindowState == WindowState.Maximized ? Ui.Get("Mods.RestoreSize") : Ui.Get("Mods.Maximize");
        };
        Button close = LauncherModButton(Ui.Get("Mods.Back"));
        close.IsCancel = true;
        close.Click += (_, _) => dialog.Close();
        actions.Children.Add(maximize);
        actions.Children.Add(close);
        Grid.SetRow(actions, 1);
        layout.Children.Add(actions);
        dialog.Content = layout;
        dialog.Opened += (_, _) => scroll.Focus();
        await dialog.ShowDialog(this);
    }

    private void UpdateOfficialModOverview()
    {
        RenderLauncherMods();
    }

    internal sealed record LauncherModProfile(string Directory, string LocationOwner, string Language, GameDataEdition? Ff8Edition, bool Ff9 = false)
    {
        public string Edition => Ff9 ? ModLibraryProfile.Ff9Edition : Ff8Edition?.ToString() ?? ModLibraryProfile.Ff7Edition;

        public bool IsCompatible(ModFormat format) => Ff9 ? format == ModFormat.MemoriaIX : Ff8Edition is { } edition ? ModCompatibility.IsCompatible(edition, format) : ModCompatibility.IsCompatibleWithFf7(format);
    }

    private string? SelectedModDirectory => SelectedGame switch
    {
        LauncherGame.Ff8 => (installations.SelectedItem as GameInstallation)?.Directory,
        LauncherGame.Ff7 => selectedFf7GameDirectory,
        LauncherGame.Ff9 => SelectedFf9Directory,
        _ => null
    };

    private string? SelectedModLanguage => SelectedGame switch
    {
        LauncherGame.Ff9 => SelectedFf9Language,
        LauncherGame.Ff7 => effectiveFf7ResourceLanguage,
        _ => EffectiveResourceLanguage
    };
    private string? SelectedModLocationOwner => SelectedGame == LauncherGame.Ff7 ? SelectedFf8ForCrossover ?? selectedFf7GameDirectory : SelectedModDirectory;

    internal LauncherModProfile? SelectedModProfile => SelectedModDirectory is string directory && SelectedModLanguage is string language
        ? new(directory, SelectedModLocationOwner ?? directory, language, SelectedGame == LauncherGame.Ff8 ? selectedResourceLanguages.Edition : null, SelectedGame == LauncherGame.Ff9)
        : null;

    private bool LauncherModCommandsAvailable => !updateLifetime.IsCancellationRequested && !updating && !maintenanceCleaning &&
        (!busy || runningGame is not null && LauncherCapabilities.PathComparer.Equals(runningGameDirectory, SelectedModDirectory));

    private async Task InitializeLauncherModsAsync(bool refresh = false)
    {
        if (!LauncherModCommandsAvailable)
        {
            return;
        }
        if (SelectedModProfile is not { } selected)
        {
            await StopLauncherModLibraryAsync();
            RenderLauncherMods();
            return;
        }
        ApplicationPaths paths = ApplicationPaths.Current;
        ModDirectories locations;
        try
        {
            locations = ApplicationInstallation.ResolveModDirectories(AppContext.BaseDirectory, selected.LocationOwner, paths, LauncherSettings.Load(paths.LauncherSettings));
        }
        catch (ArgumentException exception)
        {
            await StopLauncherModLibraryAsync();
            launcherModInitializationError = exception.Message;
            RenderLauncherMods();
            return;
        }
        string targetIdentity = ModLibraryProfile.Identity(locations.LegacyDefault, selected.Directory, selected.Edition, selected.Language);
        string libraryIdentity = string.Join('\0', locations.Discovery.Prepend(locations.Primary).Prepend(targetIdentity));
        if (libraryIdentity == launcherModIdentity)
        {
            await launcherModWork;
            if (refresh && libraryIdentity == launcherModIdentity && launcherModLibrary is not null)
            {
                launcherModLibrary.RefreshCatalog();
                launcherMods?.Refresh();
            }
            return;
        }
        int initialization = ++launcherModInitialization;
        await StopLauncherModLibraryAsync(invalidateInitialization: false);
        if (initialization != launcherModInitialization || !LauncherModCommandsAvailable || SelectedModProfile != selected)
        {
            return;
        }
        launcherModIdentity = libraryIdentity;
        launcherModWork = OpenLauncherModLibraryAsync(selected, locations, targetIdentity, initialization);
        await launcherModWork;
    }

    private async Task OpenLauncherModLibraryAsync(LauncherModProfile selected, ModDirectories locations, string targetIdentity, int initialization)
    {
        string root = locations.Primary;
        string edition = selected.Edition;
        string language = selected.Language;
        ModRuntime? opening = null;
        try
        {
            string profile = $"{edition}/{language}/{targetIdentity}";
            bool junction = selected.IsCompatible(ModFormat.Junction) && language.Equals("en", StringComparison.OrdinalIgnoreCase);
            Action<ModPackageInstaller>? validate = selected.Ff9 ? target => Ff9ModMount.CompleteApplications(target, selected.Directory, language, locations) : null;
            var (installer, previousInstallers, installers) = await Task.Run(() =>
            {
                ModRuntime.ImportLocationPreferences(locations);
                ModPackageInstaller primary = ModLibraryProfile.CreateInstaller(root, selected.Directory, edition, language, junction, locations.Preferences);
                ModPackageInstaller[] previous = locations.Discovery
                    .Where(directory => !ApplicationInstallation.ModPathComparer.Equals(directory, root) && Directory.Exists(ModPackageInstaller.StateDirectoryFor(directory)))
                    .Select(directory => ModLibraryProfile.CreateInstaller(directory, selected.Directory, edition, language, junction, locations.Preferences)).ToArray();
                ModPackageInstaller[] all = previous.Prepend(primary).OrderBy(item => item.ModsRoot, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.ModsRoot, StringComparer.Ordinal).ToArray();
                RecoverLauncherModInstallations(all, root, validate);
                return (primary, previous, all);
            });
            if (initialization != launcherModInitialization || SelectedModProfile != selected)
            {
                return;
            }
            ModRuntime mods = new(ApplicationInstallation.DataDirectory, selected.IsCompatible, prepare: selected.Ff9 ? snapshot => Ff9ModMount.Validate(snapshot, selected.Directory) : null, watch: false, edition: edition, language: language, modLocations: locations, observePackagePublications: true, classicGameDirectory: edition == "Classic" ? selected.Directory : null);
            opening = mods;
            if (!await PrepareLauncherModsAsync(mods, initialization, selected))
            {
                return;
            }
            string libraryCache = Path.Combine(ApplicationPaths.Current.Cache, "mod-library");
            string transferCache = Path.Combine(libraryCache, "launcher-" + targetIdentity);
            launcherModLibrary = new ModLibraryService(Path.Combine(libraryCache, targetIdentity), installer, mods, profile, junction, openDownloadPage: OpenLauncherModDownloadPage, officialCacheDirectory: OfficialModCatalog.DefaultCacheDirectory, officialSupported: !selected.Ff9, applyPendingChanges: cancellationToken => ApplyLauncherModChangesAsync(installers, mods, validate, cancellationToken), previousInstallers: previousInstallers, officialDownloadsDirectory: Path.Combine(transferCache, "official-downloads"), refreshCatalogOnStartup: true, downloadsDirectory: Path.Combine(transferCache, "downloads"));
            launcherMods = mods;
            opening = null;
            launcherModTarget = (selected.Directory, new(edition, language));
            launcherModTimer.Start();
            UpdateLauncherModView();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or InvalidOperationException)
        {
            if (initialization == launcherModInitialization)
            {
                launcherModInitializationError = exception.Message;
                RenderLauncherMods();
            }
        }
        finally
        {
            opening?.Dispose();
            if (initialization == launcherModInitialization && launcherModLibrary is null)
            {
                launcherModIdentity = null;
            }
        }
    }

    private static bool RecoverLauncherModInstallations(IEnumerable<ModPackageInstaller> installers, string primaryRoot, Action<ModPackageInstaller>? validate, bool applyLiveChanges = false)
    {
        bool exclusivelyAvailable = true;
        bool changed = false;
        List<ModDirectoryResourceLease> leases = [];
        List<ModPackageInstaller> writable = [];
        try
        {
            foreach (ModPackageInstaller installer in installers)
            {
                ModDirectoryResourceLease lease;
                try
                {
                    lease = ModDirectoryResourceLease.Acquire(installer.ModsRoot, requestWriter: true, retainStartupForReader: applyLiveChanges, generationReader: true);
                }
                catch (Exception exception) when (!ApplicationInstallation.ModPathComparer.Equals(installer.ModsRoot, primaryRoot)
                    && exception is (IOException or UnauthorizedAccessException or InvalidDataException))
                {
                    exclusivelyAvailable = false;
                    continue;
                }
                leases.Add(lease);
                if (lease.IsWriter)
                {
                    writable.Add(installer);
                }
                else
                {
                    exclusivelyAvailable = false;
                    if (applyLiveChanges)
                    {
                        IReadOnlyList<ModPackageInstallResult> results = installer.ApplyLiveChanges();
                        changed |= results.Any(result => result.Error is null);
                        if (results.FirstOrDefault(result => result.Error is not null)?.Error is { } error)
                        {
                            throw new IOException(error);
                        }
                    }
                }
            }
            foreach (ModPackageInstaller installer in writable)
            {
                changed |= installer.RecoverRelocations(writable).Any(result => result.Relocated);
                var applications = installer.RecoverAndApply();
                changed |= applications.Any(result => result.Error is null);
                if (applications.Any(result => result.Installed))
                {
                    validate?.Invoke(installer);
                }
                installer.ReclaimPackageBackings();
            }
            return exclusivelyAvailable || changed;
        }
        finally
        {
            foreach (ModDirectoryResourceLease lease in leases)
            {
                lease.Dispose();
            }
        }
    }

    private async Task<bool> ApplyLauncherModChangesAsync(IReadOnlyList<ModPackageInstaller> installers, ModRuntime mods, Action<ModPackageInstaller>? validate, CancellationToken cancellationToken)
    {
        bool available = await Dispatcher.UIThread.InvokeAsync(() => !cancellationToken.IsCancellationRequested && ReferenceEquals(launcherMods, mods));
        if (!available)
        {
            return false;
        }
        // Launch and shutdown await the library worker before disposing this runtime or starting a game.
        return await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            bool applied = RecoverLauncherModInstallations(installers, mods.PrimaryModsDirectory, validate, applyLiveChanges: true);
            if (applied)
            {
                // The UI timer publishes the refreshed catalog on the runtime's owning thread.
                mods.RequestRefresh();
            }
            return applied;
        }, cancellationToken);
    }

    private async Task StopLauncherModLibraryAsync(bool invalidateInitialization = true, bool retainRuntime = false)
    {
        if (invalidateInitialization)
        {
            launcherModInitialization++;
        }
        launcherModTimer.Stop();
        ModLibraryService? library = launcherModLibrary;
        ModRuntime? mods = launcherMods;
        launcherModLibrary = null;
        launcherMods = null;
        launcherModIdentity = null;
        launcherModTarget = null;
        UpdateGameLanguageControl();
        launcherModInitializationError = null;
        launcherModActionStatus.Text = "";
        launcherModActionStatus.IsVisible = false;
        launcherModRevision = -1;
        launcherModGeneration = -1;
        if (library is not null)
        {
            launcherModStopping = library.StopAsync();
            RenderLauncherMods();
        }
        await Task.WhenAll(launcherModStopping, launcherModWork);
        if (!retainRuntime)
        {
            mods?.Dispose();
        }
    }

    // Discovery holds the runtime lock. Keep it off the dispatcher and publish only on the owning thread.
    private async Task<bool> PrepareLauncherModsAsync(ModRuntime mods, int initialization, LauncherModProfile? openingProfile = null)
    {
        preparingLauncherMods = true;
        try
        {
            await Task.Run(() => mods.PreparePending(force: openingProfile is not null));
            if (initialization != launcherModInitialization || openingProfile is not null && SelectedModProfile != openingProfile)
            {
                return false;
            }
            mods.CommitPending();
            return true;
        }
        finally
        {
            preparingLauncherMods = false;
        }
    }

    internal Task PollLauncherModsAsync()
    {
        if (launcherMods is not { } mods || launcherModLibrary is null || !launcherModWork.IsCompleted)
        {
            return launcherModWork;
        }
        return launcherModWork = PollAsync();

        async Task PollAsync()
        {
            if (await PrepareLauncherModsAsync(mods, launcherModInitialization))
            {
                UpdateLauncherModView();
            }
        }
    }

    private void UpdateLauncherModView()
    {
        if (launcherMods is null || launcherModLibrary is null)
        {
            return;
        }
        ModLibrarySnapshot snapshot = launcherModLibrary.View;
        if (snapshot.Revision != launcherModRevision || launcherMods.Catalog.Generation != launcherModGeneration)
        {
            launcherModRevision = snapshot.Revision;
            launcherModGeneration = launcherMods.Catalog.Generation;
            UpdateGameLanguageControl();
            RenderLauncherMods();
        }
    }

    private IReadOnlyList<ModPackageView> LauncherInstalledModViews(ModCatalogScope scope)
    {
        if (launcherMods is null)
        {
            return [];
        }
        ModServiceView grouped = launcherMods.View;
        IReadOnlyList<RemoteModEntry> languageEntries = launcherModLibrary?.View.LanguageEntries ?? [];
        return ModServiceView.Create(launcherMods.Catalog, launcherMods.InstalledPackages, grouped.AutoEnableNewMods, grouped.IsReloadPending, grouped.Diagnostics, grouped.Outcome).Packages
            .Where(view => scope.Includes(view.Package) && !LanguagePackages.IsLanguage(view.Package, languageEntries)).ToArray();
    }

    private bool DeferLauncherModView()
    {
        if (launcherMods is null || !preparingLauncherMods)
        {
            return false;
        }
        launcherModRevision = -1;
        return true;
    }

    private void RenderLauncherMods()
    {
        UpdateLauncherModLocationControl();
        if (DeferLauncherModView())
        {
            return;
        }
        launcherModClearFilters.IsEnabled = !string.IsNullOrEmpty(launcherModSearch.Text) || launcherModCategory.SelectedIndex > 0 || launcherModFilter.SelectedIndex > 0;
        if (launcherMods is null || launcherModLibrary is null)
        {
            launcherModRows.ItemsSource = null;
            launcherModItems.Clear();
            launcherModVisible = [];
            launcherModMissing = [];
            launcherModComplete.IsVisible = false;
            launcherModRefresh.IsEnabled = LauncherModCommandsAvailable && SelectedModDirectory is not null;
            SetLauncherModIssues(new[] { launcherModInitializationError }.OfType<string>());
            launcherModSummary.Foreground = launcherModInitializationError is null ? LauncherMuted : LauncherProblem;
            launcherModSummary.Text = launcherModInitializationError is not null ? Ui.Get("Mods.LibraryOpenFailed")
                : SelectedModDirectory is null ? Ui.Get("Mods.ChooseInstallation")
                : runningGame is not null && !LauncherCapabilities.PathComparer.Equals(runningGameDirectory, SelectedModDirectory) ? Ui.Get("Mods.OtherGameProfile")
                : SelectedModLanguage is null ? Ui.Get("Mods.ChooseSupportedInstallation")
                : Ui.Get("Mods.LibraryOpening");
            RenderLauncherModDetails();
            return;
        }
        ModLibrarySnapshot shared = launcherModLibrary.View;
        ModCatalogScope scope = new(SelectedGame switch
        {
            LauncherGame.Ff7 => ModCatalogGame.Ff7,
            LauncherGame.Ff9 => ModCatalogGame.Ff9,
            _ => ModCatalogGame.Ff8
        }, shared.TargetProfile);
        ModLibrarySnapshot snapshot = scope.Filter(shared);
        string? category = (launcherModCategory.SelectedItem as LauncherModCategory)?.Name;
        string search = launcherModSearch.Text?.Trim() ?? "";
        bool downloads = launcherModTabs.SelectedIndex == 2;
        launcherModRefresh.IsEnabled = LauncherModCommandsAvailable && !snapshot.Catalog.IsRefreshing;
        IReadOnlyList<ModPackageView> packages = LauncherInstalledModViews(scope);
        ModLibraryJob[] jobs = snapshot.Jobs.Where(job => !IsLauncherLanguageEntry(job.Entry, snapshot)).ToArray();
        RemoteModEntry[] entries = LauncherKnownModEntries(snapshot).ToArray();
        LauncherModRow[] rows = launcherModTabs.SelectedIndex switch
        {
            0 => packages.Where(package => !package.Package.IsSettingsGroup).Select(package =>
            {
                RemoteModEntry? entry = entries.FirstOrDefault(entry => FindLauncherPackage(entry, [package]) is not null)
                    ?? snapshot.Installations.FirstOrDefault(item => item.PackageId == package.Package.Id)?.Entry;
                return new LauncherModRow("installed:" + package.Package.Id, package.Package.Name, entry?.Description ?? package.Package.Descriptor?.DescriptionForLanguage(SelectedModLanguage) ?? "", entry?.Category ?? ModCatalogSource.FormatLabel(package.Package.Format), package, entry) { Job = LauncherEntryJob(entry, snapshot) };
            }).ToArray(),
            2 => jobs.OrderBy(LauncherJobGroup).ThenBy(job => job.Entry.Name, StringComparer.OrdinalIgnoreCase).ThenBy(job => job.Id).Select(job =>
                new LauncherModRow("job:" + job.Id, job.Entry.Name, job.Entry.Description, job.Entry.Category, FindLauncherPackage(job.Entry, packages), job.Entry) { Job = job }).ToArray(),
            _ => entries.OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase).ThenBy(entry => entry.Id).Select(entry =>
                new LauncherModRow(entry.SourceId + ":" + entry.Id, entry.Name, entry.Description, entry.Category, FindLauncherPackage(entry, packages), entry) { Job = LauncherEntryJob(entry, snapshot) }).ToArray()
        };
        LauncherModCategory[] categories = CreateLauncherModCategories(rows.Select(row => row.Category));
        if (!categories.SequenceEqual(launcherModCategory.Items.Cast<LauncherModCategory>()))
        {
            launcherModChangingFilter = true;
            launcherModCategory.ItemsSource = categories;
            launcherModCategory.SelectedItem = categories.FirstOrDefault(item => string.Equals(item.Name, category, StringComparison.OrdinalIgnoreCase)) ?? categories[0];
            launcherModChangingFilter = false;
        }
        category = ((LauncherModCategory)launcherModCategory.SelectedItem!).Name;
        LauncherModRow[] filtered = rows.Where(row => MatchesLauncherModFilter(row.Name, row.Description + " " + row.Entry?.Author + " " + row.Category + (row.IsMemoria ? " Memoria" : ""), row.Category, search, category, row.Entry, row.Installed?.Package) && MatchesLauncherModStatus(row, snapshot, launcherModFilter.SelectedIndex)).ToArray();
        launcherMemoriaComponents = downloads ? [] : filtered.Where(row => row.IsMemoria).ToArray();
        bool expanded = launcherMemoriaExpanded;
        launcherModVisible = downloads ? filtered : GroupLauncherModRows(filtered, expanded);

        int activeDownloads = jobs.Count(job => !job.IsHistory);
        launcherModSummary.Foreground = snapshot.Error is null && snapshot.Catalog.Error is null ? LauncherMuted : LauncherProblem;
        launcherModSummary.Text = snapshot.Catalog.IsRefreshing ? Ui.Get("Mods.RefreshingCatalog") : downloads ? Ui.Get("Mods.MatchingDownloads", filtered.Length) : Ui.Get("Mods.MatchingMods", filtered.Length, activeDownloads);
        launcherModMissing = entries.Where(entry => IsLauncherDownloadComponent(entry) && FindLauncherPackage(entry, packages) is null).ToArray();
        int eligible = launcherModMissing.Count(entry => LauncherModDownloadAllowed(entry, snapshot));
        launcherModComplete.IsVisible = !downloads && eligible > 0;
        launcherModComplete.IsEnabled = LauncherModCommandsAvailable && eligible > 0;
        launcherModComplete.Content = Ui.Get("Mods.DownloadMissingCount", eligible);
        IEnumerable<string> unavailable = launcherModMissing.Select(entry => (entry.Name, Reason: LauncherModDownloadBlocker(entry, snapshot))).Where(item => item.Reason is not null).Select(item => item.Name + "\n" + item.Reason);
        SetLauncherModIssues(new[] { snapshot.Error, snapshot.Catalog.Error }.OfType<string>().Concat(unavailable));

        string[] keys = launcherModVisible.Select(row => row.Key).ToArray();
        bool changed = !launcherModItems.Keys.SequenceEqual(keys);
        bool restoreListFocus = changed && launcherModRows.IsKeyboardFocusWithin;
        launcherModChangingRows = true;
        if (changed)
        {
            // The virtualizing panel detaches existing containers when the source is replaced.
            // Give the new source its own containers so they can be realized and anchored.
            ListBoxItem[] items = keys.Select(key => new ListBoxItem { Tag = key, HorizontalContentAlignment = HorizontalAlignment.Stretch }).ToArray();
            launcherModItems.Clear();
            foreach (ListBoxItem item in items)
            {
                launcherModItems.Add((string)item.Tag!, item);
            }
            launcherModRows.ItemsSource = items;
        }
        foreach (LauncherModRow row in launcherModVisible)
        {
            ListBoxItem item = launcherModItems[row.Key];
            if (row.Key == LauncherMemoriaGroupKey)
            {
                item.Padding = new Thickness(6, 3);
                UpdateLauncherMemoriaHeader(item, expanded);
                continue;
            }
            item.Padding = new Thickness(row.IsMemoria && !downloads ? 26 : 8, 4, 8, 4);
            if (item.Content is not StackPanel label)
            {
                label = new StackPanel { Spacing = 2 };
                label.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold });
                label.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 });
                item.Content = label;
            }
            ((TextBlock)label.Children[0]).Text = row.DisplayName;
            TextBlock status = (TextBlock)label.Children[1];
            ModLibraryInstallation? managed = LauncherManagedMod(row.Entry, snapshot);
            string state = LauncherModStatusText(row.Installed, row.Entry, row.Job, managed, snapshot);
            status.Text = string.IsNullOrWhiteSpace(row.Category) ? state : row.Category + " · " + state;
            bool hasProblem = row.Job?.Error is not null || row.Installed?.NeedsAttention == true || managed?.Error is not null || managed?.LastChangeError is not null || row.Entry?.CompatibilityError is not null;
            status.Foreground = hasProblem ? LauncherProblem : row.Job?.VersionWarning is not null ? LauncherWarning : LauncherMuted;
        }
        string? previousSelection = launcherModSelectedKey;
        launcherModSelectedKey = SelectLauncherModKey(keys, launcherModSelectedKey);
        if (launcherModTabs.SelectedIndex >= 0)
        {
            launcherModTabSelections[launcherModTabs.SelectedIndex] = launcherModSelectedKey;
        }
        if (previousSelection != launcherModSelectedKey)
        {
            launcherModDetailScroll.Offset = default;
        }
        launcherModRows.SelectedItem = launcherModSelectedKey is null ? null : launcherModItems[launcherModSelectedKey];
        if ((changed || previousSelection != launcherModSelectedKey) && launcherModRows.SelectedIndex >= 0)
        {
            launcherModRows.ScrollIntoView(launcherModRows.SelectedIndex);
        }
        launcherModChangingRows = false;
        RenderLauncherModDetails();
        if (restoreListFocus && launcherModRows.SelectedItem is ListBoxItem selectedItem)
        {
            selectedItem.Focus();
        }
    }

    private void SetLauncherModIssues(IEnumerable<string> issues)
    {
        launcherModIssueText = string.Join("\n\n", issues.Where(issue => !string.IsNullOrWhiteSpace(issue)).Distinct());
        launcherModIssues.IsVisible = launcherModIssueText.Length > 0;
    }

    private static int LauncherJobGroup(ModLibraryJob job)
    {
        return job.IsHistory ? 3 : job.Error is not null || job.CanInstall || job.CanResume || job.CanRetry ? 0 : job.Phase == "Queued" ? 2 : 1;
    }

    private static ModLibraryJob? LauncherEntryJob(RemoteModEntry? entry, ModLibrarySnapshot snapshot)
    {
        return entry is null ? null : snapshot.Jobs.LastOrDefault(job => job.Entry.Id == entry.Id && job.Entry.SourceId == entry.SourceId && (job.Entry.Version == entry.Version || entry.CompareVersion(job.Entry.Version) == 0)
            && job.Entry.Links.SequenceEqual(entry.Links) && job.Entry.Official?.Latest?.Artifact == entry.Official?.Latest?.Artifact && !job.IsHistory);
    }

    private static ModLibraryInstallation? LauncherManagedMod(RemoteModEntry? entry, ModLibrarySnapshot snapshot)
    {
        return entry is null ? null : snapshot.Installations.FirstOrDefault(item => item.Id == entry.Id && item.SourceId == entry.SourceId);
    }

    private static bool MatchesLauncherModStatus(LauncherModRow row, ModLibrarySnapshot snapshot, int filter)
    {
        ModLibraryInstallation? managed = LauncherManagedMod(row.Entry, snapshot);
        return filter switch
        {
            1 => row.Entry is not null && row.Job is null && row.Installed is null && managed is null && LauncherModDownloadAllowed(row.Entry, snapshot),
            2 => row.Installed is not null || managed is not null,
            3 => row.Job is not null,
            4 => row.Job is { Error: not null } or { VersionWarning: not null } || row.Installed?.NeedsAttention == true || managed?.Error is not null || managed?.LastChangeError is not null || row.Entry?.CompatibilityError is not null,
            5 => row.IsMemoria,
            _ => true
        };
    }

    internal static LauncherModRow[] GroupLauncherModRows(IReadOnlyList<LauncherModRow> rows, bool expanded)
    {
        LauncherModRow[] components = rows.Where(row => row.IsMemoria).ToArray();
        if (components.Length == 0)
        {
            return rows.ToArray();
        }
        LauncherModRow group = new(LauncherMemoriaGroupKey, "Memoria", Ui.Get("Mods.OfficialComponents"), "Memoria", null, null);
        return new[] { group }.Concat(expanded ? components : []).Concat(rows.Where(row => !row.IsMemoria)).ToArray();
    }

    private void UpdateLauncherMemoriaHeader(ListBoxItem item, bool expanded)
    {
        if (item.Content is not Grid header)
        {
            header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*"), ColumnSpacing = 8 };
            Button toggle = LauncherModButton("");
            toggle.Background = Brushes.Transparent;
            toggle.VerticalAlignment = VerticalAlignment.Center;
            toggle.Click += (_, _) => ToggleLauncherMemoriaGroup();
            header.Children.Add(toggle);
            Image crest = new() { Source = gameBranding[LauncherGame.Ff8].Emblem, Width = 30, Height = 32, Stretch = Stretch.Uniform };
            Grid.SetColumn(crest, 1);
            header.Children.Add(crest);
            StackPanel title = new() { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            title.Children.Add(new TextBlock { Text = "Memoria", FontWeight = FontWeight.SemiBold });
            title.Children.Add(new TextBlock { Foreground = LauncherMuted, FontSize = 12 });
            Grid.SetColumn(title, 2);
            header.Children.Add(title);
            item.Content = header;
        }
        Button button = (Button)header.Children[0];
        button.Content = expanded ? "\u25BE" : "\u25B8";
        AutomationProperties.SetName(button, expanded ? Ui.Get("Mods.CollapseComponents") : Ui.Get("Mods.ExpandComponents"));
        ((TextBlock)((StackPanel)header.Children[2]).Children[1]).Text = Ui.Get("Mods.ComponentCount", launcherMemoriaComponents.Length);
    }

    internal static IEnumerable<RemoteModEntry> LauncherKnownModEntries(ModLibrarySnapshot snapshot)
    {
        IEnumerable<RemoteModEntry> retained = snapshot.Jobs.Where(job => job.CanDeleteDownload || job.CanPause || job.CanResume || job.CanInstall || snapshot.Installations.Any(installed => installed.SourceId == job.Entry.SourceId && installed.Id == job.Entry.Id && installed.Available)).Select(job => job.Entry with { IsStale = true });
        return snapshot.Catalog.Entries.Concat(retained).Where(entry => !IsLauncherLanguageEntry(entry, snapshot)).DistinctBy(entry => (entry.SourceId, entry.Id));
    }

    private static bool IsLauncherLanguageEntry(RemoteModEntry entry, ModLibrarySnapshot snapshot)
    {
        return LanguagePackages.IsLanguage(entry) || entry.SourceId == RemoteModCatalogAdapter.SourceId && snapshot.LanguageEntries.Any(language => language.Id == entry.Id && language.SourceId == entry.SourceId);
    }

    internal static LauncherModCategory[] CreateLauncherModCategories(IEnumerable<string> categories)
    {
        string[] values = categories.ToArray();
        return new[] { new LauncherModCategory(null, values.Length) }.Concat(values.Where(value => value.Length > 0).GroupBy(value => value, StringComparer.OrdinalIgnoreCase).OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase).Select(group => new LauncherModCategory(group.Key, group.Count()))).ToArray();
    }

    internal static string? SelectLauncherModKey(IReadOnlyList<string> keys, string? selected)
    {
        return selected is not null && keys.Contains(selected) ? selected : keys.FirstOrDefault();
    }

    private static string LauncherModJobStatus(ModLibraryJob job)
    {
        string progress = job.ProgressFraction is { } fraction ? $" | {(int)(100 * fraction)}%"
            : job.Phase is "Downloading" or "Paused" && job.ReceivedBytes > 0 ? $" | {job.ReceivedBytes / (1024 * 1024)} MB" : "";
        string phase = job.Phase switch
        {
            "Queued" => Ui.Get("Mods.Queued"),
            "Resolving" => Ui.Get("Mods.Resolving"),
            "Downloading" => Ui.Get("Mods.Downloading"),
            "Paused" => Ui.Get("Mods.Paused"),
            "Failed" => Ui.Get("Mods.Failed"),
            "Cancelled" => Ui.Get("Mods.Cancelled"),
            "Needs attention" => Ui.Get("Mods.NeedsAttention"),
            "Installed" => Ui.Get("Mods.JobInstalled"),
            "Waiting to apply" => Ui.Get("Mods.WaitingToApply"),
            "Awaiting validation" => Ui.Get("Mods.AwaitingValidation"),
            "Preparing installation" => Ui.Get("Mods.PreparingInstallation"),
            "Ready to install" => Ui.Get("Mods.ReadyToInstall"),
            "Inspecting package" => job.InspectionProgress?.Stage switch
            {
                ModPackageInspectionStage.Extracting => Ui.Get("Mods.ExtractingPackage"),
                ModPackageInspectionStage.Hashing => Ui.Get("Mods.CalculatingChecksum"),
                _ => Ui.Get("Mods.InspectingPackage")
            },
            "Downloaded" => Ui.Get("Mods.Downloaded"),
            "Download cached" => Ui.Get("Mods.DownloadCached"),
            "Checking download" => Ui.Get("Mods.CheckingDownload"),
            "Waiting to retry" => Ui.Get("Mods.WaitingToRetry"),
            "Provider action required" => Ui.Get("Mods.ProviderActionRequired"),
            "Uninstall pending" => Ui.Get("Mods.UninstallPending"),
            "Refreshing catalog" => Ui.Get("Mods.CatalogRefreshing"),
            _ => job.Phase
        };
        return phase + progress + (job.VersionWarning is not null ? " · " + Ui.Get("Mods.VersionMismatch") : "");
    }

    private static string LauncherModStatusText(ModPackageView? installed, RemoteModEntry? entry, ModLibraryJob? job, ModLibraryInstallation? managed, ModLibrarySnapshot snapshot)
    {
        if (managed is { PendingRemoval: true })
        {
            return Ui.Get("Mods.WaitingToUninstall");
        }
        if (managed is { AwaitingValidation: true })
        {
            return Ui.Get("Mods.AwaitingValidation");
        }
        if (managed is { Pending: true })
        {
            return Ui.Get("Mods.WaitingToApply");
        }
        if (job is not null)
        {
            return LauncherModJobStatus(job);
        }
        if (managed is { Available: false, FailedInitialInstall: false })
        {
            return Ui.Get("Mods.RepairRequired");
        }
        if (entry is not null && managed?.ReplacementFor(entry) == ModPackageReplacement.Update && LauncherModDownloadAllowed(entry, snapshot))
        {
            return Ui.Get("Mods.UpdateAvailable");
        }
        if (installed is not null)
        {
            return LauncherInstalledStatus(installed);
        }
        return entry is not null && LauncherModDownloadAllowed(entry, snapshot) ? Ui.Get("Mods.CheckRequired") : Ui.Get("Mods.Unavailable");
    }

    private static string LauncherInstalledStatus(ModPackageView installed)
    {
        bool active = installed.CommittedStatus == ModEffectiveStatus.Active;
        string current = active ? Ui.Get("Mods.Active") : Ui.Get("Mods.Inactive");
        return installed.PresentationKind switch
        {
            ModPackagePresentationKind.Basic => active || installed.Package.RequestedEnabled ? current : Ui.Get("Mods.Disabled"),
            ModPackagePresentationKind.Incompatible => Ui.Get("Mods.IncompatibleEdition"),
            ModPackagePresentationKind.NoUsableEntries => active ? current + " · " + Ui.Get("Mods.NoUsableUpdate") : Ui.Get("Mods.NoUsableEntries"),
            ModPackagePresentationKind.JunctionCompatibilityBlocked => Ui.Get("Mods.Inactive") + " · " + Ui.Get("Mods.CompatibilityConflict"),
            ModPackagePresentationKind.LoadFailed => current + " · " + Ui.Get("Mods.LoadFailed"),
            ModPackagePresentationKind.SettingNotSaved => (active ? current : Ui.Get("Mods.Disabled")) + " · " + Ui.Get("Mods.SettingNotSaved"),
            ModPackagePresentationKind.ReviewRequired => current + " · " + Ui.Get("Mods.ReviewRequired"),
            ModPackagePresentationKind.ChangesBlocked => current + " · " + Ui.Get("Mods.ChangesBlocked"),
            ModPackagePresentationKind.DisableFailed => current + " · " + Ui.Get("Mods.DisableFailed"),
            ModPackagePresentationKind.UpdateFailed => current + " · " + Ui.Get("Mods.UpdateFailed"),
            ModPackagePresentationKind.EnableFailed => current + " · " + Ui.Get("Mods.EnableFailed"),
            ModPackagePresentationKind.ActiveUpdating => current + " · " + Ui.Get("Mods.Updating"),
            ModPackagePresentationKind.ActiveDisabling => current + " · " + Ui.Get("Mods.Disabling"),
            ModPackagePresentationKind.Enabling => Ui.Get("Mods.Enabling"),
            _ => installed.StatusText
        };
    }

    private void RenderLauncherModDetails()
    {
        if (DeferLauncherModView())
        {
            return;
        }
        launcherModPrevious.IsEnabled = launcherModRows.SelectedIndex > 0;
        launcherModNext.IsEnabled = launcherModRows.SelectedIndex >= 0 && launcherModRows.SelectedIndex + 1 < launcherModRows.ItemCount;
        LauncherModRow? selected = launcherModVisible.FirstOrDefault(row => row.Key == launcherModSelectedKey);
        ModLibrarySnapshot? snapshot = launcherModLibrary?.View;
        var previousCard = launcherModRenderedCard;
        // Keep the cancel button and progress bar attached while inspection advances.
        LauncherModRow? card = selected?.Job is { InspectionProgress: not null } inspecting ? selected with { Job = inspecting with { InspectionProgress = null } } : selected;
        launcherModRenderedCard = card is not null && card.Key != LauncherMemoriaGroupKey && snapshot is not null
            ? (card, LauncherManagedMod(card.Entry, snapshot), !LauncherModCommandsAvailable, snapshot.TargetSupported, snapshot.OfficialSupported, SelectedModLanguage)
            : null;
        if (launcherModRenderedCard.HasValue && launcherModRenderedCard.Equals(previousCard))
        {
            if (selected?.Job is { } current)
            {
                updateLauncherModInspection?.Invoke(current);
            }
            return;
        }
        updateLauncherModInspection = null;
        ContentControl? focused = FocusManager?.GetFocusedElement() as ContentControl;
        bool restoreFocus = focused is not null && selected?.Key == previousCard?.Row.Key && focused.GetLogicalAncestors().Contains(launcherModDetails);
        Vector offset = launcherModDetailScroll.Offset;
        launcherModDetails.Children.Clear();
        launcherModDetailText = "";
        if (selected is not null && snapshot is not null)
        {
            if (selected.Key == LauncherMemoriaGroupKey)
            {
                launcherModDetails.Children.Add(new TextBlock { Text = "Memoria", FontSize = 20, FontWeight = FontWeight.SemiBold });
                launcherModDetailText = "Memoria\n\n" + string.Join("\n", launcherMemoriaComponents.Select(component =>
                    component.Name + " · " + (component.Job is { } job ? LauncherModJobStatus(job) : component.Installed is { } installed ? LauncherInstalledStatus(installed) : component.Category)));
                foreach (LauncherModRow component in launcherMemoriaComponents)
                {
                    Button open = LauncherModButton(component.Name);
                    open.HorizontalAlignment = HorizontalAlignment.Stretch;
                    open.HorizontalContentAlignment = HorizontalAlignment.Left;
                    open.Click += (_, _) =>
                    {
                        launcherMemoriaExpanded = true;
                        launcherModSelectedKey = component.Key;
                        launcherModDetailScroll.Offset = default;
                        RenderLauncherMods();
                    };
                    launcherModDetails.Children.Add(open);
                }
            }
            else
            {
                launcherModDetails.Children.Add(CreateLauncherModCard(selected.Installed, selected.Entry, selected.Job, snapshot, out launcherModDetailText));
            }
        }
        else if (launcherModLibrary is not null)
        {
            launcherModDetails.Children.Add(LauncherDescription(launcherModTabs.SelectedIndex == 2 ? Ui.Get("Mods.NoMatchingDownloads") : Ui.Get("Mods.NoMatchingMods")));
        }
        launcherModExpand.IsEnabled = launcherModDetailText.Length > 0;
        launcherModDetailScroll.Offset = offset;
        if (restoreFocus)
        {
            var replacement = launcherModDetails.GetLogicalDescendants().OfType<ContentControl>().FirstOrDefault(control => control.GetType() == focused!.GetType() && Equals(control.Content, focused.Content) && control.IsEnabled);
            (replacement ?? launcherModExpand).Focus();
        }
    }

    private void QueueMissingLauncherMods(RemoteModEntry[] missing, ModLibrarySnapshot snapshot)
    {
        RemoteModEntry[] allowed = missing.Where(entry => LauncherModDownloadAllowed(entry, snapshot)).ToArray();
        foreach (RemoteModEntry entry in allowed)
        {
            launcherModLibrary?.Queue(entry);
        }
        int blocked = missing.Length - allowed.Length;
        launcherModActionStatus.IsVisible = true;
        launcherModActionStatus.Text = allowed.Length == 0
            ? Ui.Get("Mods.NoEligibleDownloads")
            : blocked > 0 ? Ui.Get("Mods.RequestedWithBlocked", allowed.Length, blocked) : Ui.Get("Mods.RequestedDownloads", allowed.Length);
        if (allowed.Length > 0)
        {
            launcherModChangingFilter = true;
            launcherModSearch.Text = "";
            launcherModCategory.SelectedIndex = 0;
            launcherModFilter.SelectedIndex = 0;
            launcherModTabs.SelectedIndex = 1;
            launcherModChangingFilter = false;
            launcherMemoriaExpanded = allowed[0].Official is not null || launcherMemoriaExpanded;
            launcherModSelectedKey = allowed[0].SourceId + ":" + allowed[0].Id;
        }
        RenderLauncherMods();
    }

    internal static bool MatchesLauncherModFilter(string name, string description, string category, string search, string? selectedCategory, RemoteModEntry? entry = null, ModPackage? installed = null)
    {
        return (selectedCategory is null || category.Equals(selectedCategory, StringComparison.OrdinalIgnoreCase)) && (search.Length == 0 || ModCatalogSource.MatchesSearch(search, name + " " + description, entry, installed));
    }

    private static ModPackageView? FindLauncherPackage(RemoteModEntry entry, IReadOnlyList<ModPackageView> packages)
    {
        return packages.FirstOrDefault(view => entry.Official is { } component
            ? OfficialModCatalog.SameComponent(view.Package.Official?.Id, component.Id) || OfficialModCatalog.SameComponent(view.Package.Descriptor?.Id, component.Id) || view.Package.Id == component.RuntimePackageId
            : view.Package.MatchesCatalogEntry(entry));
    }

    internal static bool IsLauncherDownloadComponent(RemoteModEntry entry)
    {
        return entry.Official?.Delivery == "download" && !LanguagePackages.IsLanguage(entry);
    }

    internal static string? LauncherModDownloadBlocker(RemoteModEntry entry, ModLibrarySnapshot snapshot)
    {
        if (IsLauncherLanguageEntry(entry, snapshot))
        {
            return Ui.Get("Mods.ManageInLanguage");
        }
        if (entry.IsStale)
        {
            return Ui.Get("Mods.RefreshStaleEntries");
        }
        if (entry.Official is { Delivery: "engine" })
        {
            return Ui.Get("Mods.IncludedWithEngine");
        }
        if (entry.CompatibilityError is not null)
        {
            return entry.CompatibilityError;
        }
        if (entry.Links.Count == 0)
        {
            return Ui.Get("Mods.DownloadUnpublished");
        }
        if (entry.Official is null ? !snapshot.TargetSupported && entry.SourceId is not (SeventhHeavenCatalog.SourceId or Ff9ModCatalog.SourceId) : !snapshot.OfficialSupported)
        {
            return Ui.Get("Mods.DownloadsUnsupported");
        }
        return null;
    }

    private static bool LauncherModDownloadAllowed(RemoteModEntry entry, ModLibrarySnapshot snapshot)
    {
        return LauncherModDownloadBlocker(entry, snapshot) is null;
    }

    private static string LauncherReplacementLabel(ModPackageReplacement replacement)
    {
        return Ui.Get(replacement is ModPackageReplacement.Update ? "Mods.UpdatePackage" : "Mods.ReinstallPackage");
    }

    private Control CreateLauncherModCard(ModPackageView? installed, RemoteModEntry? entry, ModLibraryJob? job, ModLibrarySnapshot snapshot, out string expandedDetails)
    {
        StackPanel body = new() { Spacing = 8 };
        string description = entry?.Description ?? installed?.Package.Descriptor?.DescriptionForLanguage(SelectedModLanguage) ?? Ui.Get("Mods.FallbackDescription", installed?.Package.Format);
        string title = entry?.Name ?? installed!.Package.Name;
        ModLibraryInstallation? managed = LauncherManagedMod(entry, snapshot);
        string state = LauncherModStatusText(installed, entry, job, managed, snapshot);
        TextBlock badge = LauncherDescription(state);
        badge.Foreground = installed?.Package.RequestedEnabled == true && installed.NeedsAttention == false && job is null ? LauncherSuccess : LauncherMuted;
        body.Children.Add(badge);
        List<string> details = [title];
        if (!string.IsNullOrWhiteSpace(entry?.Author))
        {
            details.Add(entry.Author);
        }
        int stateIndex = details.Count;
        details.Add(state);
        if (job is { CanPause: true } or { Phase: "Inspecting package" })
        {
            ProgressBar bar = new() { Minimum = 0, Maximum = 100, Height = 6 };
            body.Children.Add(bar);
            UpdateProgress(job);
            if (job.Phase == "Inspecting package")
            {
                updateLauncherModInspection = UpdateProgress;
            }

            void UpdateProgress(ModLibraryJob current)
            {
                double? percent = current.ProgressFraction * 100;
                bar.IsIndeterminate = !percent.HasValue;
                bar.Value = percent ?? 0;
                string status = LauncherModStatusText(installed, entry, current, managed, snapshot);
                if (badge.Text != status)
                {
                    badge.Text = status;
                    details[stateIndex] = status;
                    launcherModDetailText = string.Join("\n\n", details);
                }
            }
        }
        if (job?.VersionWarning is { } versionWarning)
        {
            TextBlock warning = LauncherDescription(versionWarning);
            warning.Foreground = LauncherWarning;
            body.Children.Add(warning);
            details.Add(versionWarning);
        }
        string? blocker = entry is null || installed is not null ? null : LauncherModDownloadBlocker(entry, snapshot);
        WrapPanel actions = new() { Orientation = Orientation.Horizontal };
        if (installed is not null)
        {
            ModLibraryService? library = launcherModLibrary;
            CheckBox enabled = new() { Content = Ui.Get("Mods.Enabled"), IsChecked = installed.Package.RequestedEnabled, IsEnabled = LauncherModCommandsAvailable && installed.CanToggle, Margin = new Thickness(0, 0, 16, 0) };
            enabled.IsCheckedChanged += async (_, _) =>
            {
                await launcherModWork;
                if (launcherMods is null || !ReferenceEquals(launcherModLibrary, library) || !LauncherModCommandsAvailable)
                {
                    return;
                }
                await FinishPreferenceAsync(launcherMods.SetEnabled(installed.Package.Id, enabled.IsChecked == true));
            };
            async Task FinishPreferenceAsync(ModOperationResult result)
            {
                if (!result.Success)
                {
                    await LauncherDialogs.ShowAsync(this, Ui.Get("Mods.ChangeModFailed"), result.Error ?? Ui.Get("Mods.SavePreferenceFailed"));
                }
                await PollLauncherModsAsync();
                RenderLauncherMods();
            }
            actions.Children.Add(enabled);
            if (!installed.Package.HasLocalization && installed.Package.JunctionMetadata is { } metadata)
            {
                foreach (var group in metadata.OptionValues.GroupBy(option => option.Setting, StringComparer.OrdinalIgnoreCase))
                {
                    JunctionOptionValue[] choices = group.ToArray();
                    int current = metadata.Options.GetValueOrDefault(group.Key);
                    ComboBox picker = new()
                    {
                        ItemsSource = choices.Select(option => option.Name).ToArray(),
                        SelectedIndex = Array.FindIndex(choices, option => option.Value == current),
                        IsEnabled = LauncherModCommandsAvailable,
                        HorizontalAlignment = HorizontalAlignment.Stretch
                    };
                    picker.SelectionChanged += async (_, _) =>
                    {
                        int index = picker.SelectedIndex;
                        await launcherModWork;
                        if (launcherMods is not null && ReferenceEquals(launcherModLibrary, library) && LauncherModCommandsAvailable && index >= 0 && index < choices.Length && choices[index].Value != current)
                        {
                            await FinishPreferenceAsync(launcherMods.SetPackageOption(installed.Package.Id, group.Key, choices[index].Value));
                        }
                    };
                    body.Children.Add(LauncherDescription(group.Key));
                    body.Children.Add(picker);
                }
            }
            if (installed.Package.Compatibility is { } compatibility && (compatibility.Support != CompatibilitySupport.Full || installed.CompatibilityAcquisition is not null))
            {
                AddAction(Ui.Get("Mods.Retry"), () => launcherModLibrary?.RetryCompatibility(installed.Package.Id));
            }
        }
        void AddAction(string label, Action action)
        {
            Button button = LauncherModButton(label);
            button.IsEnabled = LauncherModCommandsAvailable;
            button.Margin = new Thickness(0, 0, 6, 4);
            button.Click += (_, _) =>
            {
                action();
                launcherModActionStatus.IsVisible = true;
                launcherModActionStatus.Text = Ui.Get("Mods.ActionRequested", label);
            };
            actions.Children.Add(button);
        }
        if (entry is not null && job is null && managed is not { Pending: true } and not { PendingRemoval: true } && LauncherModDownloadAllowed(entry, snapshot))
        {
            if (managed?.ReplacementFor(entry) is { } replacement)
            {
                AddAction(LauncherReplacementLabel(replacement), () => launcherModLibrary?.QueueReplacement(entry, replacement));
            }
            else if (managed is { Available: false, FailedInitialInstall: false } or { Version.Length: 0 })
            {
                AddAction(Ui.Get("Mods.DownloadCheckRepair"), () => launcherModLibrary?.Queue(entry));
            }
            else if (managed is (null or { FailedInitialInstall: true }) && installed is null)
            {
                AddAction(Ui.Get("Mods.DownloadCheck"), () => launcherModLibrary?.Queue(entry));
            }
        }
        if (entry is not null && managed is { CanUninstall: true })
        {
            AddAction(Ui.Get("Mods.Uninstall"), () => launcherModLibrary?.Uninstall(entry));
        }
        else if (launcherModTabs.SelectedIndex == 0 && installed is not null && launcherMods is { } mods && mods.CanDeleteLocalPackage(installed.Package))
        {
            Button delete = LauncherModButton(Ui.Get("Mods.Delete"));
            delete.IsEnabled = LauncherModCommandsAvailable;
            delete.Margin = new Thickness(0, 0, 6, 4);
            delete.Click += async (_, _) => await DeleteLauncherLocalModAsync(mods, installed.Package);
            actions.Children.Add(delete);
        }
        if (job is not null)
        {
            if (job.CanDeleteDownload)
            {
                AddAction(Ui.Get("Mods.DeleteArchive"), () => launcherModLibrary?.DeleteDownload(job.Id));
            }
            if (job.CanPause)
            {
                AddAction(Ui.Get("Mods.Pause"), () => launcherModLibrary?.Pause(job.Id));
            }
            if (job.CanResume)
            {
                AddAction(Ui.Get("Mods.Resume"), () => launcherModLibrary?.Resume(job.Id));
            }
            if (job.CanInstall)
            {
                bool allowVersionMismatch = job.VersionWarning is not null;
                string label = allowVersionMismatch ? Ui.Get("Mods.InstallAnyway") : job.Replacement is { } replacement ? LauncherReplacementLabel(replacement) : Ui.Get("Mods.Install");
                AddAction(label, () => launcherModLibrary?.Install(job.Id, allowVersionMismatch));
            }
            if (job.CanRetry)
            {
                AddAction(Ui.Get("Mods.Retry"), () => launcherModLibrary?.Retry(job.Id));
            }
            if (job.CanOpenDownloadPage)
            {
                AddAction(Ui.Get("Mods.OpenDownloadPage"), () => launcherModLibrary?.OpenDownloadPage(job.Id));
            }
            if (job.CanCancel)
            {
                AddAction(Ui.Get("Mods.Cancel"), () => launcherModLibrary?.Cancel(job.Id));
            }
        }
        if (CreateLauncherModPreview(installed, job) is { } preview)
        {
            actions.Children.Add(preview);
        }
        if (actions.Children.Count > 0)
        {
            body.Children.Add(actions);
        }
        foreach (string problem in new[] { job?.Error, managed?.Error, managed?.LastChangeError, installed?.Problem, blocker }.OfType<string>().Where(problem => !string.IsNullOrWhiteSpace(problem)).Distinct())
        {
            TextBlock error = LauncherDescription(problem);
            error.Foreground = problem == blocker && entry?.Official is { Delivery: "engine" } ? LauncherMuted : LauncherProblem;
            body.Children.Add(error);
            details.Add(problem);
        }
        AddDetail(null, job?.Details);
        if (installed?.Package.Compatibility is not null && launcherMods is { } runtime)
        {
            AddLauncherCompatibilitySettings(body, details, runtime, installed.Package.Id);
        }
        AddDetail(null, description);
        if (entry is not null)
        {
            AddDetail(null, Ui.Get("Mods.EntryDetails", entry.Version, entry.Category, entry.Edition, entry.Language, ModCatalogSource.Label(entry.SourceId)));
            AddDetail(Ui.Get("Mods.PublishedSize"), entry.PublishedSize);
            AddDetail(Ui.Get("Mods.Requirements"), entry.Requirements);
            AddDetail(Ui.Get("Mods.ReleaseNotes"), entry.ReleaseNotes);
            AddDetail(Ui.Get("Mods.UnsupportedMetadata"), entry.UnsupportedMetadata);
        }
        expandedDetails = string.Join("\n\n", details);
        return LauncherCard(title, string.IsNullOrWhiteSpace(entry?.Author) ? null : entry.Author, body);

        void AddDetail(string? heading, string? content)
        {
            if (string.IsNullOrWhiteSpace(content))
            {
                return;
            }
            string text = heading is null ? content : heading + "\n" + content;
            body.Children.Add(LauncherDescription(text));
            details.Add(text);
        }
    }

    private void AddLauncherCompatibilitySettings(StackPanel body, List<string> details, ModRuntime runtime, string packageId)
    {
        IReadOnlyList<BehaviorModSetting> settings = runtime.ReadBehaviorSettings(packageId);
        if (settings.FirstOrDefault(setting => setting.Parameter == "status/summary") is { } summary)
        {
            body.Children.Add(LauncherDescription(summary.Label));
            body.Children.Add(LauncherDescription(summary.Description));
            details.Add(summary.Label + "\n" + summary.Description);
        }
        StackPanel rows = new() { Spacing = 6 };
        foreach (BehaviorModSetting setting in settings.Where(setting => setting.Parameter != "status/summary"))
        {
            string label = setting.LabelForLanguage(SelectedModLanguage);
            string description = setting.DescriptionForLanguage(SelectedModLanguage);
            if (setting.Control == "notice")
            {
                string text = label + "\n" + description;
                rows.Children.Add(LauncherDescription(text));
                details.Add(text);
                continue;
            }
            string? unavailable = runtime.GetBehaviorSettingLockReason(packageId, setting.Behavior, setting.Parameter);
            string help = unavailable is not null && !description.Contains(unavailable, StringComparison.Ordinal) ? description + "\n" + unavailable : description;
            CheckBox option = new() { Content = label, IsChecked = setting.Value != 0, IsEnabled = LauncherModCommandsAvailable && unavailable is null };
            ToolTip.SetTip(option, help);
            option.IsCheckedChanged += async (_, _) =>
            {
                await launcherModWork;
                if (!ReferenceEquals(launcherMods, runtime) || !LauncherModCommandsAvailable)
                {
                    return;
                }
                ModOperationResult result = runtime.SetBehaviorSetting(packageId, setting.Behavior, setting.Parameter, option.IsChecked == true ? 1 : 0);
                if (!result.Success)
                {
                    await LauncherDialogs.ShowAsync(this, Ui.Get("Mods.ChangeModFailed"), result.Error ?? Ui.Get("Mods.SavePreferenceFailed"));
                }
                await PollLauncherModsAsync();
            };
            rows.Children.Add(option);
            if (unavailable is not null)
            {
                rows.Children.Add(LauncherDescription(help));
            }
            details.Add(label + "\n" + help);
        }
        if (rows.Children.Count > 0)
        {
            Expander panel = new() { Header = "Compatibility", Content = rows, IsExpanded = expandedLauncherCompatibility.Contains(packageId) };
            panel.PropertyChanged += (_, change) =>
            {
                if (change.Property == Expander.IsExpandedProperty)
                {
                    if (panel.IsExpanded)
                    {
                        expandedLauncherCompatibility.Add(packageId);
                    }
                    else
                    {
                        expandedLauncherCompatibility.Remove(packageId);
                    }
                }
            };
            body.Children.Add(panel);
        }
    }

    private async Task DeleteLauncherLocalModAsync(ModRuntime mods, ModPackage package)
    {
        if (!LauncherModCommandsAvailable || !await LauncherDialogs.ConfirmAsync(this, Ui.Get("Mods.ConfirmDelete"), Ui.Get("Mods.ConfirmDeleteBody", package.Name, package.RootDirectory)))
        {
            return;
        }
        if (!LauncherModCommandsAvailable || !ReferenceEquals(launcherMods, mods))
        {
            return;
        }

        SetBusy(true);
        launcherModActionStatus.IsVisible = true;
        try
        {
            await Task.Run(() => mods.DeleteLocalPackage(package));
            launcherModActionStatus.Text = Ui.Get("Mods.Deleted", package.Name);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or System.Text.Json.JsonException)
        {
            launcherModActionStatus.Text = Ui.Get("Mods.DeleteFailed", package.Name, exception.Message);
        }
        finally
        {
            await launcherModWork;
            if (ReferenceEquals(launcherMods, mods))
            {
                mods.Refresh();
                await PollLauncherModsAsync();
            }
            SetBusy(false);
        }
    }

    private static void OpenLauncherModDownloadPage(Uri uri)
    {
        if (uri.Scheme is not ("https" or "http") || !string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new InvalidOperationException(Ui.Get("Mods.UnsupportedAddress"));
        }
        ProcessStartInfo start = OperatingSystem.IsWindows() ? new(uri.AbsoluteUri) { UseShellExecute = true } : new(OperatingSystem.IsMacOS() ? "open" : "xdg-open") { UseShellExecute = false, CreateNoWindow = true };
        if (!OperatingSystem.IsWindows())
        {
            start.ArgumentList.Add(uri.AbsoluteUri);
        }
        Process.Start(start)?.Dispose();
    }
}
