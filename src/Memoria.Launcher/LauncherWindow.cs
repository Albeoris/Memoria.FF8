using System.Diagnostics;
using System.Net.Http;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.Media;
using Memoria.FF8;
using Memoria.FF8.Platform;
using Memoria.Launcher.Controller;

namespace Memoria.Launcher;

internal sealed partial class LauncherWindow : Window
{
    private readonly ComboBox installations = new() { MinHeight = 32, IsEditable = false };
    private string? SelectedResourceLanguage => EffectiveResourceLanguage;

    private readonly ComboBox graphicsBackend = new() { MinHeight = 32, MinWidth = 180 };
    private readonly TextBlock graphicsStatus = new() { TextWrapping = TextWrapping.Wrap, Foreground = LauncherMuted, Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBlock graphicsMigrationNotice = new() { TextWrapping = TextWrapping.Wrap, Foreground = LauncherText, IsVisible = false, Margin = new Thickness(20, 10, 20, 4) };
    private readonly Button tryAuto = new() { Content = Ui.Get("Core.TryAuto"), IsVisible = false, MinHeight = 30 };
    private GraphicsBackend requestedGraphicsBackend;
    private bool loadingGraphicsBackend;
    private bool savingGraphicsBackend;
    private GraphicsRestartRecovery? pendingGraphicsRecovery;
    private UpdateResume? pendingGraphicsRecoveryResume;
    private bool graphicsPreferenceReadFailed;
    private LauncherGame launchGame;
    private readonly Button browse = new() { Content = Ui.Get("Core.Browse"), MinWidth = 92, Margin = new Thickness(10, 0, 0, 0) };
    private readonly Button mediaSetup = new() { Content = Ui.Get("Core.SetUpFfmpeg"), MinWidth = 130, MinHeight = 32 };
    private readonly Button play = new() { Content = Ui.Get("Core.Play"), MinWidth = 130, MinHeight = 38, IsDefault = true };
    private readonly CheckBox closeAfterLaunch = new() { Content = Ui.Get("Core.CloseAfterLaunch"), VerticalAlignment = VerticalAlignment.Center };
    private readonly CheckBox achievementsLocalOnly = new() { Content = Ui.Get("Core.LocalAchievements"), Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBlock mediaStatus = new() { Text = Ui.Get("Core.CheckingFfmpeg"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
    private readonly ProgressBar mediaProgress = new() { Height = 8, Minimum = 0, Maximum = 100 };
    private readonly TextBlock mediaProgressText = new() { Margin = new Thickness(0, 6, 0, 0), Foreground = LauncherMuted };
    private readonly StackPanel mediaProgressPanel = new() { IsVisible = false, Margin = new Thickness(0, 10, 0, 0) };
    private readonly Button cancelMediaSetup = new() { Content = Ui.Get("Core.CancelSetup"), IsVisible = false, Margin = new Thickness(0, 8, 0, 0) };
    private CancellationTokenSource? mediaSetupLifetime;
    private bool closeAfterMediaSetup;
    private readonly TextBox status = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    private string mediaDirectory = MediaToolsInstallation.ResolveDirectory();
    private readonly Button cancel = new() { Content = Ui.Get("Core.CancelScan"), IsVisible = false };
    private readonly CancellationTokenSource discoveryLifetime = new();
    private bool busy;
    private bool updatingInstallationSelection;
    private Process? runningGame;
    private GameUpdateSession? gameUpdateSession;
    private string? runningGameDirectory;
    private bool runningAchievementsLocalOnly;
    private readonly UpdateResume? updateResume;
    private bool updating;
    private bool closingForUpdate;

    public LauncherWindow(UpdateResume? updateResume = null)
    {
        this.updateResume = updateResume;
        gameLanguage = new(OpenGameLanguagesAsync);
        ff7GameLanguage = new(OpenGameLanguagesAsync);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = FontFamily.Default;
        CreateLauncherLayout();
        InitializeLauncherAppearance();
        browse.Click += async (_, _) => await BrowseAsync();
        cancel.Click += (_, _) => discoveryLifetime.Cancel();
        installations.SelectionChanged += async (_, _) =>
        {
            if (updatingInstallationSelection)
            {
                return;
            }
            QueueMaintenanceRefresh();
            await RefreshResourceLanguagesAsync(updateLifetime.Token);
            await Task.WhenAll(ValidateSelectionAsync(), RecheckOfficialModSelectionAsync());
        };
        achievementsLocalOnly.IsCheckedChanged += (_, _) => SaveSelection();
        graphicsBackend.ItemsSource = GraphicsBackendSelection.Available(HostPlatforms.Current);
        graphicsBackend.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<GraphicsBackend>((backend, _) => new TextBlock { Text = GraphicsBackendLabel(backend) });
        graphicsBackend.SelectionChanged += async (_, _) => await SaveGraphicsBackendAsync();
        tryAuto.Click += async (_, _) => await TryAutoAsync();
        mediaSetup.Click += async (_, _) => await RunSetupAsync();
        cancelMediaSetup.Click += (_, _) => mediaSetupLifetime?.Cancel();
        play.Click += async (_, _) => await PlayAsync();
        Opened += InitializeOnOpen;
        Closing += OnClosing;
    }

    internal async void InitializeOnOpen(object? sender, EventArgs args)
    {
        await InitializeAsync();
        if (IsVisible)
        {
            await DiscoverErrorReportAsync();
        }
    }

    private static void Add(Grid grid, Control control, int row)
    {
        Grid.SetRow(control, row);
        grid.Children.Add(control);
    }

    internal static GameInstallation[] InstallationChoices(string? previous, IEnumerable<GameInstallation> found)
    {
        GameInstallation[] discovered = found.ToArray();
        IReadOnlyList<GameInstallation> choices = GameInstallationSelection.Order(previous, discovered);
        return choices.Select(choice => discovered.FirstOrDefault(candidate => LauncherCapabilities.PathComparer.Equals(GameInstallationSelection.Normalize(candidate.Directory), choice.Directory)) ?? choice).ToArray();
    }

    private static void SetInstallationChoices(ComboBox selector, GameInstallation[] choices)
    {
        selector.ItemsSource = choices;
        selector.SelectedIndex = choices.Length > 0 ? 0 : -1;
    }

    private async Task InitializeAsync()
    {
        SetBusy(true);
        try
        {
            cancel.IsVisible = true;
            List<string> warnings = [];
            if (Program.UpdateWarning is string updateWarning)
            {
                warnings.Add(updateWarning);
                ShowManualUpdate(null);
            }
            LauncherSettings settings = LauncherSettings.Load(LauncherSettings.DefaultPath);
            closeAfterLaunch.IsChecked = settings.CloseAfterLaunch;
            closeAfterLaunch.IsCheckedChanged += (_, _) => SaveSelection(includeWithoutInstallation: true);
            await LoadGraphicsBackendAsync();
            string? previous = settings.LastGameDirectory;
            string? ff7Directory = updateResume is { Ff7Debug: true } ? updateResume.GameDirectory : settings.Ff7GameDirectory;
            PopulateFf7Installations(ff7Directory, []);
            SetFf9Languages(settings.Ff9ResourceLanguage);
            SetModelSourceDirectory(settings.ModelSourceDirectory);
            achievementsLocalOnly.IsChecked = settings.AchievementsLocalOnly;
            IReadOnlyList<GameInstallation> found = await Task.Run(() => GameInstallationDiscovery.Find(warnings.Add, discoveryLifetime.Token), discoveryLifetime.Token);
            IReadOnlyList<GameInstallation> choices = GameInstallationSelection.Order(previous, found);
            GameInstallation? initial = choices.FirstOrDefault();
            if (!OperatingSystem.IsWindows() && GameInstallationSelection.Normalize(previous) is null)
            {
                IReadOnlyDictionary<GameInstallation, InstalledResourceLanguages> playable = await Task.Run(() => GameInstallationResourceLanguages.FindPlayable(choices, warnings.Add, discoveryLifetime.Token), discoveryLifetime.Token);
                foreach ((GameInstallation installation, InstalledResourceLanguages languages) in playable)
                {
                    installedResourceLanguages[installation.Directory] = Task.FromResult(languages);
                }
                initial = playable.Count == 1 ? playable.Keys.Single() : null;
                if (initial is null)
                {
                    installationProblem.Foreground = LauncherMuted;
                    installationProblem.Text = playable.Count == 0 ? Ui.Get("Core.NoFf8Installation") : Ui.Get("Core.ChooseFf8Installation");
                    installationProblem.IsVisible = true;
                }
            }
            updatingInstallationSelection = true;
            try
            {
                installations.ItemsSource = choices;
                installations.SelectedItem = initial;
            }
            finally
            {
                updatingInstallationSelection = false;
            }
            await RefreshResourceLanguagesAsync(discoveryLifetime.Token);
            await ValidateSelectionAsync();
            List<string> ff7Warnings = [];
            IReadOnlyList<GameInstallation> ff7Found = await Task.Run(() => GameInstallationDiscovery.Find(ff7Warnings.Add, discoveryLifetime.Token, LauncherGame.Ff7), discoveryLifetime.Token);
            PopulateFf7Installations(ff7Directory, ff7Found);
            if (updateResume?.Ff7Debug ?? (!selectedInstallationPlayable && effectiveFf7ResourceLanguage is not null))
            {
                selectedGame.SelectedIndex = (int)LauncherGame.Ff7;
            }
            selectFf9WhenDiscovered = updateResume is null && !selectedInstallationPlayable && effectiveFf7ResourceLanguage is null;
            _ = DiscoverFf9InstallationsAsync(settings.Ff9GameDirectory);
            QueueMaintenanceRefresh();
            if (ff7Warnings.Count > 0)
            {
                ff7Status.Text += Environment.NewLine + string.Join(Environment.NewLine, ff7Warnings);
            }
            status.Text = warnings.Count > 0 ? string.Join(Environment.NewLine, warnings) : Ui.Get("Core.ChooseAndPlay");
            await RefreshMediaStatusAsync();
        }
        catch (OperationCanceledException)
        {
            status.Text = Ui.Get("Core.ScanCancelled");
            if (installations.SelectedItem is null)
            {
                installations.PlaceholderText = status.Text;
            }
        }
        catch (Exception exception)
        {
            await ShowErrorAsync(Ui.Get("Core.ScanFailed"), exception);
        }
        finally
        {
            cancel.IsVisible = false;
            SetBusy(false);
        }
        if (!LauncherCapabilities.CanLaunchGame)
        {
            status.Text = LauncherCapabilities.GameStatus;
        }
        if (Program.MigrationWarning is string migrationWarning)
        {
            status.Text += Environment.NewLine + migrationWarning;
        }
        officialModChecksStarted = true;
        Task officialMods = CheckOfficialModsAsync();
        if (updateResume is not null)
        {
            await Task.WhenAll(PlayAsync(updateResume, game: updateResume.Ff7Debug ? LauncherGame.Ff7 : LauncherGame.Ff8), officialMods);
            return;
        }
        await Task.WhenAll(CheckUpdatesAsync(), officialMods);
    }

    internal async Task LoadGraphicsBackendAsync(string? settingsPath = null)
    {
        loadingGraphicsBackend = true;
        try
        {
            graphicsPreferenceReadFailed = false;
            (GraphicsBackend backend, bool migrated) = await Task.Run(() =>
            {
                GraphicsBackend selection = GraphicsBackendPreferences.Read(settingsPath ?? GraphicsBackendPreferences.DefaultPath, out bool didMigrate);
                return (selection, didMigrate);
            });
            requestedGraphicsBackend = backend;
            if (migrated)
            {
                graphicsMigrationNotice.Text = Ui.Get("Core.GraphicsMigrationNotice", GraphicsBackendLabel(backend));
                graphicsMigrationNotice.IsVisible = true;
            }
            if (HostPlatforms.Current != HostPlatform.Windows && requestedGraphicsBackend == GraphicsBackend.Auto)
            {
                requestedGraphicsBackend = GraphicsBackend.Vulkan;
            }
            graphicsBackend.SelectedItem = GraphicsBackendSelection.Available(HostPlatforms.Current).Contains(requestedGraphicsBackend) ? requestedGraphicsBackend : null;
            UpdateGraphicsStatus();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
        {
            graphicsPreferenceReadFailed = true;
            graphicsStatus.Text = Ui.Get("Core.ReadGraphicsError", exception.Message);
            tryAuto.IsVisible = true;
        }
        finally
        {
            loadingGraphicsBackend = false;
        }
    }

    private async Task SaveGraphicsBackendAsync()
    {
        if (loadingGraphicsBackend || savingGraphicsBackend || graphicsBackend.SelectedItem is not GraphicsBackend selected)
        {
            return;
        }
        savingGraphicsBackend = true;
        graphicsPreferenceReadFailed = false;
        requestedGraphicsBackend = selected;
        UpdateGraphicsStatus();
        SetBusy(true);
        try
        {
            await Task.Run(() => GraphicsBackendPreferences.Write(GraphicsBackendPreferences.DefaultPath, selected));
            if (runningGame is { HasExited: false } active && gameUpdateSession is { } control)
            {
                Window restartDialog = LauncherDialogs.Create(Ui.Get("Core.GraphicsRestartTitle"), Ui.Get("Core.GraphicsRestartPrompt"), true);
                if (restartDialog.Content is StackPanel panel && panel.Children.LastOrDefault() is StackPanel buttons)
                {
                    ((Button)buttons.Children[0]).Content = Ui.Get("Core.RestartNow");
                    ((Button)buttons.Children[1]).Content = Ui.Get("Core.Later");
                }
                if (await restartDialog.ShowDialog<bool>(this))
                {
                    await control.RequestAsync("graphics-restart", () => active.HasExited, name: selected.ToString());
                    graphicsStatus.Text = Ui.Get("Core.GraphicsRestarting", GraphicsBackendLabel(selected));
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException or InvalidOperationException or TimeoutException)
        {
            graphicsStatus.Text = Ui.Get("Core.GraphicsApplyError", exception.Message);
        }
        finally
        {
            savingGraphicsBackend = false;
            SetBusy(false);
        }
    }

    private void UpdateGraphicsStatus()
    {
        string? unavailable = LocalizedGraphicsUnavailable(requestedGraphicsBackend);
        graphicsStatus.Text = unavailable is null ? Ui.Get("Core.GraphicsRequested", GraphicsBackendLabel(requestedGraphicsBackend)) : Ui.Get("Core.GraphicsUnavailable", GraphicsBackendLabel(requestedGraphicsBackend), unavailable);
        tryAuto.IsVisible = unavailable is not null;
    }

    private static string GraphicsBackendLabel(GraphicsBackend backend)
    {
        return backend == GraphicsBackend.Auto ? Ui.Get("Core.AutoBackend") : backend.ToString();
    }

    private static string? LocalizedGraphicsUnavailable(GraphicsBackend backend)
    {
        if (GraphicsBackendSelection.UnavailableReason(backend, HostPlatforms.Current) is null)
        {
            return null;
        }

        if (!Enum.IsDefined(backend))
        {
            return Ui.Get("Core.GraphicsUnknown");
        }
        return HostPlatforms.Current == HostPlatform.Windows ? Ui.Get("Core.GraphicsRequiresDirect3D12Runtime") : Ui.Get("Core.GraphicsRequiresWindows", GraphicsBackendLabel(backend));
    }

    private async Task BrowseAsync()
    {
        try
        {
            string? folder = await PickFolderAsync(Ui.Get("Core.PickFf8Folder"), (installations.SelectedItem as GameInstallation)?.Directory, Ui.Get("Core.LocalFolderRequired"));
            if (folder is null)
            {
                return;
            }
            List<GameInstallation> items = installations.Items.Cast<GameInstallation>().ToList();
            GameInstallation? existing = items.FirstOrDefault(item => LauncherCapabilities.PathComparer.Equals(item.Directory, folder));
            if (existing is null)
            {
                existing = new GameInstallation(folder, Ui.Get("Core.SelectedFolder"));
                items.Add(existing);
            }
            installations.ItemsSource = items;
            installations.SelectedItem = existing;
            await ValidateSelectionAsync();
        }
        catch (Exception exception)
        {
            await ShowErrorAsync(Ui.Get("Core.PickFolderFailed"), exception);
        }
    }

    private async Task<string?> PickFolderAsync(string title, string? suggestedDirectory, string localPathError)
    {
        if (ControllerNavigation.IsControllerMode(this))
        {
            return await ControllerFilePicker.PickFolderAsync(this, title, suggestedDirectory);
        }

        IReadOnlyList<IStorageFolder> folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        if (folders.Count == 0)
        {
            return null;
        }

        using IStorageFolder chosen = folders[0];
        return chosen.TryGetLocalPath() ?? throw new IOException(localPathError);
    }

    private async Task ValidateSelectionAsync()
    {
        if (installations.SelectedItem is not GameInstallation selected)
        {
            return;
        }
        string? error = await Task.Run(() => GameInstallationSelection.ValidateForEngine(selected.Directory));
        if (!Equals(installations.SelectedItem, selected))
        {
            return;
        }
        error ??= SelectedResourceLanguage is null ? Ui.Get("Core.NoTextResources") : null;
        installationProblem.Foreground = LauncherProblem;
        installationProblem.Text = error;
        installationProblem.IsVisible = error is not null;
        status.Foreground = error is null ? LauncherSuccess : LauncherProblem;
        status.Text = error ?? (LauncherCapabilities.CanLaunchGame ? Ui.Get("Core.ReadyToPlay") : LauncherCapabilities.GameStatus);
        SaveSelection();
    }

    private void SaveSelection(bool includeWithoutInstallation = false)
    {
        GameInstallation? selected = installations.SelectedItem as GameInstallation;
        if (selected is null && !includeWithoutInstallation)
        {
            return;
        }
        try
        {
            ReadSelectionSettings(selected?.Directory).Save(LauncherSettings.DefaultPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            status.Text = Ui.Get("Core.SaveSettingsError", exception.Message);
        }
    }

    private LauncherSettings ReadSelectionSettings(string? directory)
    {
        LauncherSettings settings = LauncherSettings.Load(LauncherSettings.DefaultPath) with
        {
            CloseAfterLaunch = closeAfterLaunch.IsChecked == true,
            Ff7GameDirectory = selectedFf7GameDirectory,
            Appearance = SelectedLauncherAppearance
        };
        if (directory is not null)
        {
            bool sameInstallation = ApplicationInstallation.ModPathComparer.Equals(settings.LastGameDirectory, directory);
            settings = settings with
            {
                LastGameDirectory = directory,
                AchievementsLocalOnly = achievementsLocalOnly.IsChecked == true,
                LanguageChoice = settings.LanguageChoice is { InstallationDirectory: null } legacyChoice
                    ? legacyChoice with { InstallationDirectory = settings.LastGameDirectory }
                    : settings.LanguageChoice,
                ResourceLanguage = settings.LanguageChoice is not null || sameInstallation ? settings.ResourceLanguage : null,
                ModelSourceDirectory = selectedModelSourceDirectory
            };
        }
        return settings;
    }

    private async Task RunSetupAsync()
    {
        SetBusy(true);
        try
        {
            await EnsureMediaAsync();
        }
        catch (Exception exception)
        {
            await ShowErrorAsync(Ui.Get("Core.FfmpegFailed"), exception);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task<bool> EnsureMediaAsync()
    {
        IProgress<string> discoveryReport = new Progress<string>(message => status.Text = message);
        mediaDirectory = await MediaToolsInstallation.ResolveDirectoryAsync(report: discoveryReport.Report, cancellationToken: updateLifetime.Token, localize: Ui.GetMediaMessage);
        if (await MediaToolsInstallation.ValidateAsync(mediaDirectory, discoveryReport.Report, updateLifetime.Token, Ui.GetMediaMessage))
        {
            mediaStatus.Text = Ui.Get("Core.FfmpegReady");
            return true;
        }
        // Only the configured or managed destination may receive an installation, never a PATH discovery result.
        mediaDirectory = MediaToolsInstallation.ResolveDirectory();
        using HttpClient client = new() { Timeout = Timeout.InfiniteTimeSpan };
        FfmpegDownloadOptions options = FfmpegDownloadOptions.FromEnvironment();
        MediaToolsInstallation installation = new(client, options);
        try
        {
            if (OperatingSystem.IsMacOS() && !await MediaToolsInstallation.ValidateAsync(mediaDirectory))
            {
                return await InstallMacFfmpegAsync(client, installation);
            }
            if (!OperatingSystem.IsMacOS() && !await MediaToolsInstallation.ValidateAsync(mediaDirectory) && !await LauncherDialogs.ConfirmAsync(this, Ui.Get("Core.FfmpegTitle"), Ui.Get("Core.FfmpegDownloadPrompt", options.ArchiveName, options.ReleaseUrl, mediaDirectory)))
            {
                return false;
            }
            bool ready = false;
            if (!await RunMediaSetupAsync(async token => ready = await installation.EnsureAsync(mediaDirectory, _ => true, message => status.Text = message, UpdateMediaProgress, token, Ui.GetMediaMessage)))
            {
                return false;
            }
            await RefreshMediaStatusAsync();
            if (ready)
            {
                status.Text = Ui.Get("Core.FfmpegValidated");
            }
            return ready;
        }
        finally
        {
            mediaProgressPanel.IsVisible = false;
            mediaProgress.IsIndeterminate = false;
        }
    }

    /// <summary>Offers the pinned prebuilt package first; if it cannot be downloaded or validated, offers the local source build.</summary>
    private async Task<bool> InstallMacFfmpegAsync(HttpClient client, MediaToolsInstallation installation)
    {
        if (!await LauncherDialogs.ConfirmAsync(this, Ui.Get("Core.FfmpegTitle"), MacFfmpegPrebuiltInstall.Prompt(mediaDirectory, RuntimeInformation.ProcessArchitecture)))
        {
            // Declining keeps the manual LGPL instructions.
            return await installation.EnsureAsync(mediaDirectory, _ => false, message => status.Text = message, cancellationToken: updateLifetime.Token, localize: Ui.GetMediaMessage);
        }
        string failure;
        try
        {
            if (!await RunMediaSetupAsync(token => MacFfmpegPrebuiltInstall.InstallAsync(client, mediaDirectory, UpdateMediaProgress, token)))
            {
                return false;
            }
            await RefreshMediaStatusAsync();
            status.Text = Ui.Get("Core.FfmpegPrebuiltReady", MacFfmpegPrebuiltInstall.Version);
            return true;
        }
        catch (Exception exception) when (exception is HttpRequestException or TimeoutException or InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException or PlatformNotSupportedException or System.ComponentModel.Win32Exception)
        {
            failure = exception.Message;
            mediaProgressPanel.IsVisible = false;
            status.Text = Ui.Get("Core.FfmpegPrebuiltError", failure);
        }
        if (!await LauncherDialogs.ConfirmAsync(this, Ui.Get("Core.FfmpegTitle"), MacFfmpegSourceBuild.Prompt(mediaDirectory, failure)))
        {
            return await installation.EnsureAsync(mediaDirectory, _ => false, message => status.Text = message, cancellationToken: updateLifetime.Token, localize: Ui.GetMediaMessage);
        }
        if (!await RunMediaSetupAsync(token => MacFfmpegSourceBuild.InstallAsync(client, mediaDirectory, UpdateMediaProgress, token)))
        {
            return false;
        }
        await RefreshMediaStatusAsync();
        status.Text = Ui.Get("Core.FfmpegSourceReady", MacFfmpegSourceBuild.Version);
        return true;
    }

    /// <summary>Runs a cancellable FFmpeg setup step; returns false when the user cancelled it or closed the launcher.</summary>
    private async Task<bool> RunMediaSetupAsync(Func<CancellationToken, Task> install)
    {
        using CancellationTokenSource setup = CancellationTokenSource.CreateLinkedTokenSource(updateLifetime.Token);
        mediaSetupLifetime = setup;
        cancelMediaSetup.IsVisible = true;
        try
        {
            await install(setup.Token);
            setup.Token.ThrowIfCancellationRequested();
            return true;
        }
        catch (OperationCanceledException) when (setup.IsCancellationRequested)
        {
            mediaStatus.Text = Ui.Get("Core.FfmpegCancelled");
            status.Text = Ui.Get("Core.FfmpegCancelledHelp");
            return false;
        }
        finally
        {
            mediaSetupLifetime = null;
            cancelMediaSetup.IsVisible = false;
        }
    }

    private void UpdateMediaProgress(MediaToolsProgress progress)
    {
        mediaStatus.Text = Ui.Get("Core.FfmpegSettingUp");
        mediaProgressPanel.IsVisible = true;
        mediaProgress.IsIndeterminate = progress.Stage != MediaToolsStage.Complete && (progress.Stage != MediaToolsStage.Downloading || progress.TotalBytes is not > 0);
        mediaProgress.Value = progress.Stage == MediaToolsStage.Complete ? 100 : progress.TotalBytes is > 0 ? Math.Clamp(100d * progress.BytesReceived / progress.TotalBytes.Value, 0, 100) : 0;
        mediaProgressText.Text = progress.Stage switch
        {
            _ when progress.IsStalled => Ui.Get("Core.FfmpegStalled"),
            MediaToolsStage.FetchingChecksums => Ui.Get("Core.FfmpegChecksums"),
            MediaToolsStage.Downloading when progress.TotalBytes is > 0 => Ui.Get("Core.FfmpegDownloadingTotal", mediaProgress.Value / 100, progress.BytesReceived / 1048576d, progress.TotalBytes.Value / 1048576d),
            MediaToolsStage.Downloading => Ui.Get("Core.FfmpegDownloading", progress.BytesReceived / 1048576d),
            MediaToolsStage.Verifying => Ui.Get("Core.FfmpegVerifying"),
            MediaToolsStage.Extracting => Ui.Get("Core.FfmpegExtracting"),
            MediaToolsStage.Configuring => Ui.Get("Core.FfmpegConfiguring"),
            MediaToolsStage.Compiling => Ui.Get("Core.FfmpegCompiling"),
            MediaToolsStage.Validating => Ui.Get("Core.FfmpegValidating"),
            MediaToolsStage.Complete => Ui.Get("Core.FfmpegComplete"),
            _ => throw new ArgumentOutOfRangeException(nameof(progress))
        };
        status.Text = string.Empty;
    }

    private async Task RefreshMediaStatusAsync()
    {
        IProgress<string> report = new Progress<string>(message => status.Text = message);
        mediaDirectory = await MediaToolsInstallation.ResolveDirectoryAsync(report: report.Report, cancellationToken: updateLifetime.Token, localize: Ui.GetMediaMessage);
        List<string> diagnostics = [];
        bool ready = await MediaToolsInstallation.ValidateAsync(mediaDirectory, diagnostics.Add, updateLifetime.Token, Ui.GetMediaMessage);
        mediaStatus.Text = ready ? Ui.Get("Core.FfmpegReady") : Ui.Get("Core.FfmpegUnavailable");
        if (!ready && diagnostics.Count > 0)
        {
            status.Text = string.Join(Environment.NewLine, diagnostics);
        }
    }

    private async Task TryAutoAsync()
    {
        if (runningGame is not null)
        {
            return;
        }
        try
        {
            await Task.Run(() => GraphicsBackendPreferences.Write(GraphicsBackendPreferences.DefaultPath, GraphicsBackend.Auto));
            await PlayAsync(pendingGraphicsRecoveryResume, pendingGraphicsRecovery, pendingGraphicsRecovery is null ? SelectedGame : launchGame);
        }
        catch (Exception exception)
        {
            await ShowErrorAsync(Ui.Get("Core.ResumeAutoFailed"), exception);
        }
    }

    private async Task PlayAsync(UpdateResume? resume = null, GraphicsRestartRecovery? graphicsRecovery = null, LauncherGame game = LauncherGame.Ff8, bool openModManager = false)
    {
        if (busy || !IsVisible)
        {
            return;
        }
        launchGame = game;
        if (graphicsRecovery is null)
        {
            pendingGraphicsRecovery = null;
            pendingGraphicsRecoveryResume = null;
        }
        if (!LauncherCapabilities.CanLaunchGame)
        {
            status.Text = LauncherCapabilities.GameStatus;
            return;
        }
        if (game == LauncherGame.Ff9)
        {
            if (!await ValidateFf9SelectionAsync() || busy || !IsVisible || SelectedGame != LauncherGame.Ff9)
            {
                return;
            }
            if (!ff9InstallationPlayable)
            {
                status.Text = ff9Status.Text;
                return;
            }
        }
        else if (game == LauncherGame.Ff7)
        {
            ValidateFf7Selection();
            if (resume is not null && !LauncherCapabilities.PathComparer.Equals(selectedFf7GameDirectory, resume.GameDirectory))
            {
                status.Text = Ui.Get("Ff7.Unavailable", resume.GameDirectory);
                await LauncherDialogs.ShowAsync(this, Ui.Get("Core.ResourcesUnavailable"), status.Text);
                return;
            }
            if (selectedFf7GameDirectory is null || effectiveFf7ResourceLanguage is null)
            {
                status.Text = ff7Status.Text;
                return;
            }
        }
        else if (ResourceLanguageDiscoveryPending || SelectedResourceLanguage is null)
        {
            await LauncherDialogs.ShowAsync(this, Ui.Get("Core.ResourcesUnavailable"), Ui.Get("Core.ResourcesUnavailableHelp"));
            return;
        }
        string? gameDirectory = game switch
        {
            LauncherGame.Ff7 => selectedFf7GameDirectory,
            LauncherGame.Ff9 => SelectedFf9Directory,
            _ => resume?.GameDirectory ?? (installations.SelectedItem as GameInstallation)?.Directory
        };
        if (gameDirectory is null)
        {
            status.Text = Ui.Get("Core.SelectOrBrowse");
            return;
        }
        SetBusy(true);
        bool closeLauncher = false;
        bool gameStarted = false;
        try
        {
            if (game == LauncherGame.Ff8 && await Task.Run(() => GameInstallationSelection.ValidateForEngine(gameDirectory)) is string validationError)
            {
                status.Text = validationError;
                return;
            }
            await LoadGraphicsBackendAsync();
            if (graphicsPreferenceReadFailed)
            {
                return;
            }
            if (LocalizedGraphicsUnavailable(requestedGraphicsBackend) is string unavailable)
            {
                graphicsStatus.Text = unavailable;
                tryAuto.IsVisible = true;
                return;
            }
            bool localOnly = resume?.AchievementsLocalOnly ?? achievementsLocalOnly.IsChecked == true;
            string? ff8Directory = null;
            string? launchLanguage = null;
            Ff9Launch? ff9 = null;
            if (game == LauncherGame.Ff9)
            {
                ff8Directory = await ResolveFf8ForCrossoverAsync();
                launchLanguage = ff8Directory is null ? null : SelectedResourceLanguage;
                string? resumePath = continueFf9.IsChecked == true ? ApplicationPaths.Current.Ff9QuickSave : null;
                string newGameLanguage = SelectedFf9Language;
                try
                {
                    ff9 = await Task.Run(() => Ff9Launch.Prepare(gameDirectory, newGameLanguage, resumePath));
                }
                catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
                {
                    await LauncherDialogs.ShowAsync(this, Ui.Get("Core.StartError"), Ui.Get("Ff9.SaveError") + Environment.NewLine + exception.Message);
                    return;
                }
            }
            else if (game == LauncherGame.Ff7)
            {
                ff8Directory = await ResolveFf8ForCrossoverAsync();
                launchLanguage = ff8Directory is null ? null : SelectedResourceLanguage;
            }
            else
            {
                ff8Directory = gameDirectory;
                InstalledResourceLanguages resources = LauncherCapabilities.PathComparer.Equals(resourceLanguageInstallationDirectory, gameDirectory)
                    ? selectedResourceLanguages
                    : await Task.Run(() => GameInstallationResourceLanguages.Discover(gameDirectory));
                launchLanguage = resources.Resolve(LauncherSettings.Load(LauncherSettings.DefaultPath), gameDirectory);
            }
            achievementsLocalOnly.IsChecked = localOnly;
            runningAchievementsLocalOnly = localOnly;
            ProcessStartInfo StartInfo(bool detached)
            {
                if (ff9 is not null)
                {
                    return GameInstallationSelection.CreateFf9StartInfo(AppContext.BaseDirectory, ff9, mediaDirectory, requestedGraphicsBackend, redirectOutput: !detached, ff7GameDirectory: selectedFf7GameDirectory, ff7ResourceLanguage: effectiveFf7ResourceLanguage, ff8GameDirectory: ff8Directory, resourceLanguage: launchLanguage, achievementsLocalOnly: localOnly);
                }
                return GameInstallationSelection.CreateStartInfo(AppContext.BaseDirectory, ff8Directory, localOnly, mediaDirectory, requestedGraphicsBackend, resourceLanguage: launchLanguage, modelSourceDirectory: selectedModelSourceDirectory, redirectOutput: !detached, ff7GameDirectory: selectedFf7GameDirectory, ff7Debug: game == LauncherGame.Ff7, openModManager: openModManager, ff7ResourceLanguage: effectiveFf7ResourceLanguage, ff9GameDirectory: SelectedFf9Directory, ff9ResourceLanguage: SelectedFf9Language);
            }

            ProcessStartInfo start = StartInfo(detached: false);
            if (!File.Exists(start.FileName))
            {
                throw new FileNotFoundException(Ui.Get("Core.MissingEngine"), start.FileName);
            }
            if (!await EnsureMediaAsync())
            {
                return;
            }
            bool detached = !RecompLauncherEnvironment.IsActive && closeAfterLaunch.IsChecked == true && resume is null && graphicsRecovery is null;
            start = StartInfo(detached);
            if (openModManager && await Task.Run(IsAnotherGameRunning))
            {
                SetBusy(false);
                launcherPages.SelectedIndex = 1;
                await InitializeLauncherModsAsync();
                return;
            }
            if (detached)
            {
                await StopLauncherModLibraryAsync();
                using Process detachedGame = Process.Start(start) ?? throw new InvalidOperationException(Ui.Get("Core.GameStartFailed"));
                if (game == LauncherGame.Ff8)
                {
                    SaveSelection();
                }
                else
                {
                    Remember(gameDirectory, game);
                }
                closeLauncher = true;
                return;
            }
            status.Text = Ui.Get("Core.StartingGame");
            GameUpdateSession? control = null;
            if (game != LauncherGame.Ff9)
            {
                control = new GameUpdateSession();
                start.ArgumentList.Add("--update-control-dir");
                start.ArgumentList.Add(control.ControlDirectory);
                if (graphicsRecovery is not null)
                {
                    graphicsRecovery.ApplyTo(start);
                }
                else if (resume is not null)
                {
                    start.ArgumentList.Add("--state");
                    start.ArgumentList.Add(resume.SavePath);
                }
            }
            using TextWriter? console = GameConsole.Open();
            using GameProcessDiagnostics diagnostics = new(console: console);
            string reportLaunchId = Guid.NewGuid().ToString("N");
            start.Environment["MEMORIA_FF8_REPORT_LAUNCH_ID"] = reportLaunchId;
            if (diagnostics.LogPath is not null)
            {
                start.Environment["MEMORIA_FF8_REPORT_LOG_PATH"] = diagnostics.LogPath;
            }
            using Process process = Process.Start(start) ?? throw new InvalidOperationException(Ui.Get("Core.GameStartFailed"));
            gameStarted = true;
            runningGame = process;
            runningGameDirectory = gameDirectory;
            gameUpdateSession = control;
            SetBusy(true);
            _ = InitializeLauncherModsAsync();
            Task capture = diagnostics.CaptureAsync(process);
            bool remembered = false;
            while (!process.HasExited)
            {
                process.Refresh();
                if (diagnostics.GraphicsReady is string currentReady)
                {
                    graphicsStatus.Text = currentReady;
                }
                else if (diagnostics.RestartRecovery is not null)
                {
                    graphicsStatus.Text = Ui.Get("Core.WaitingForGraphics");
                }
                if (!remembered && diagnostics.GraphicsReady is string ready)
                {
                    graphicsStatus.Text = ready;
                    Remember(gameDirectory, game);
                    remembered = true;
                    if (resume is not null && graphicsRecovery is null)
                    {
                        if (UpdateResume.TryDelete(AppContext.BaseDirectory) is string warning)
                        {
                            status.Text = warning;
                        }
                    }
                }
                await Task.Delay(200);
            }
            await process.WaitForExitAsync();
            await capture;
            string completion = diagnostics.Complete(process.ExitCode);
            pendingGraphicsRecovery = diagnostics.RestartRecovery ?? (diagnostics.GraphicsReady is null ? graphicsRecovery : null);
            pendingGraphicsRecoveryResume = pendingGraphicsRecovery is null ? null : new UpdateResume(gameDirectory, pendingGraphicsRecovery.StatePath, localOnly, game == LauncherGame.Ff7);
            if (pendingGraphicsRecovery is not null)
            {
                graphicsStatus.Text = Ui.Get("Core.GraphicsRecoveryFailed");
                completion += Environment.NewLine + Ui.Get("Core.GraphicsRecoveryHelp", pendingGraphicsRecovery.StatePath);
            }
            if (!updating)
            {
                WindowState = WindowState.Normal;
                Activate();
            }
            if (process.ExitCode == 0)
            {
                if (!remembered && diagnostics.GraphicsReady is string ready)
                {
                    graphicsStatus.Text = ready;
                    Remember(gameDirectory, game);
                }
                if (diagnostics.GraphicsReady is null)
                {
                    tryAuto.IsVisible = pendingGraphicsRecovery is not null || requestedGraphicsBackend != GraphicsBackend.Auto;
                    status.Text = Ui.Get("Core.GraphicsNotConfirmed") + Environment.NewLine + completion;
                }
                else
                {
                    status.Text = completion;
                }
            }
            else
            {
                tryAuto.IsVisible = pendingGraphicsRecovery is not null || diagnostics.GraphicsReady is null && requestedGraphicsBackend != GraphicsBackend.Auto;
                status.Text = completion + (resume is null ? string.Empty : Environment.NewLine + Ui.Get("Core.UpdateSaveRetained", resume.SavePath));
                ErrorIncident incident = await Task.Run(() => diagnostics.CaptureFailure(process.ExitCode, reportLaunchId));
                await ShowReportAsync(status.Text, incident);
            }
        }
        catch (Exception exception)
        {
            WindowState = WindowState.Normal;
            tryAuto.IsVisible = requestedGraphicsBackend != GraphicsBackend.Auto;
            await ShowErrorAsync(Ui.Get("Core.StartError"), exception);
        }
        finally
        {
            runningGame = null;
            runningGameDirectory = null;
            gameUpdateSession = null;
            if (game == LauncherGame.Ff9 && gameStarted)
            {
                RefreshFf9QuickSave();
            }
            ReadSelectedLanguage();
            SetBusy(false);
            if (closeLauncher)
            {
                Close();
            }
            else if (gameStarted)
            {
                _ = CheckOfficialModsAsync();
            }
        }
    }

    private void Remember(string directory, LauncherGame game)
    {
        if (game == LauncherGame.Ff9)
        {
            SaveFf9Selection();
            return;
        }
        if (game == LauncherGame.Ff7)
        {
            SaveFf7Selection();
            return;
        }
        try
        {
            ReadSelectionSettings(directory).Save(LauncherSettings.DefaultPath);
            installations.ItemsSource = GameInstallationSelection.Order(directory, installations.Items.Cast<GameInstallation>());
            installations.SelectedIndex = 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            status.Text = Ui.Get("Core.RememberError", exception.Message);
        }
    }

    private async Task ShowErrorAsync(string message, Exception exception)
    {
        ErrorIncident incident = ErrorIncident.Capture(exception, "Launcher", environment: new { RequestedBackend = requestedGraphicsBackend.ToString(), ResourceLanguage = SelectedResourceLanguage }, saveUnavailableReason: "Launcher failure; no running game snapshot was captured.");
        status.Foreground = LauncherProblem;
        status.Text = $"{message}{Environment.NewLine}{exception.Message}";
        await ShowReportAsync(status.Text, incident);
    }

    private async Task ShowReportAsync(string message, ErrorIncident incident)
    {
        try
        {
            await Task.Run(() => incident.Persist());
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            message += Environment.NewLine + Ui.Get("Core.ReportSaveError", exception.Message);
        }
        IReadOnlyList<ErrorIncident> saved = await Task.Run(() => ErrorIncident.DiscoverAll());
        ErrorIncident[] incidents = saved.Where(entry => entry.Id != incident.Id).Prepend(incident).OrderByDescending(entry => entry.Timestamp).ToArray();
        await new ErrorReportDialog(message, incidents, incident.Id) { RequestedThemeVariant = ActualThemeVariant }.ShowDialog(this);
    }

    private async Task DiscoverErrorReportAsync()
    {
        try
        {
            ErrorIncident? incident = await Task.Run(() => ErrorIncident.DiscoverLatest(pendingOnly: true));
            if (incident is not null && IsVisible)
            {
                IReadOnlyList<ErrorIncident> incidents = await Task.Run(() => ErrorIncident.DiscoverAll());
                await new ErrorReportDialog(Ui.Get("Core.SavedReports"), incidents, incident.Id) { RequestedThemeVariant = ActualThemeVariant }.ShowDialog(this);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            status.Text += Environment.NewLine + Ui.Get("Core.ReportReadError", exception.Message);
        }
    }

    private void SetBusy(bool value)
    {
        busy = value || updating || runningGame is not null;
        selectedGame.IsEnabled = !busy;
        interfaceLanguage.IsEnabled = restartForLanguage.IsEnabled = !busy;
        installations.IsEnabled = !busy;
        browse.IsEnabled = !busy;
        achievementsLocalOnly.IsEnabled = !busy;
        closeAfterLaunch.IsEnabled = !busy;
        browseModelSource.IsEnabled = !busy;
        resetModelSource.IsEnabled = !busy;
        graphicsBackend.IsEnabled = !savingGraphicsBackend && !updating && !loadingGraphicsBackend && (!busy || runningGame is not null) && HostPlatforms.Current == HostPlatform.Windows;
        tryAuto.IsEnabled = !busy;
        mediaSetup.IsEnabled = !busy;
        play.IsEnabled = !busy && selectedInstallationPlayable && !ResourceLanguageDiscoveryPending && SelectedResourceLanguage is not null && LauncherCapabilities.CanLaunchGame;
        UpdateFf7Controls();
        UpdateFf9Controls();
        selectOtherRelease.IsEnabled = !busy && !checkingUpdates && LauncherCapabilities.CanUpdate;
        releaseChoices.IsEnabled = !busy && !checkingUpdates && LauncherCapabilities.CanUpdate;
        RefreshReleaseSelection();
        UpdateMaintenanceControls();
        RenderLauncherMods();
        if (!busy && closeAfterMediaSetup)
        {
            closeAfterMediaSetup = false;
            Avalonia.Threading.Dispatcher.UIThread.Post(() => Close());
        }
    }

    private void UpdateManageModsAvailability()
    {
        manageOfficialMods.IsEnabled = SelectedGame != LauncherGame.Ff9 && LauncherCapabilities.CanLaunchGame && (runningGame is not null || !busy && SelectedModProfile is not null);
    }

    private bool stoppingLauncherMods;
    private bool launcherModsStopped;

    private async void OnClosing(object? sender, WindowClosingEventArgs args)
    {
        if (mediaSetupLifetime is not null && !closingForUpdate)
        {
            // Stop the download or build, let it remove its staging directory, then close once the launcher is idle.
            args.Cancel = true;
            closeAfterMediaSetup = true;
            mediaSetupLifetime.Cancel();
            status.Text = Ui.Get("Core.FfmpegCancelling");
        }
        else if ((busy || maintenanceCleaning) && !closingForUpdate)
        {
            args.Cancel = true;
            status.Text = Ui.Get("Core.CloseBusy");
        }
        else if (!launcherModsStopped)
        {
            args.Cancel = true;
            if (stoppingLauncherMods)
            {
                return;
            }
            stoppingLauncherMods = true;
            updateLifetime.Cancel();
            discoveryLifetime.Cancel();
            try
            {
                await StopLauncherModLibraryAsync();
                launcherModsStopped = true;
                Avalonia.Threading.Dispatcher.UIThread.Post(() => Close());
            }
            catch (Exception exception)
            {
                stoppingLauncherMods = false;
                restartAfterClose = false;
                status.Text = Ui.Get("Core.StopModDownloadError", exception.Message);
                status.Foreground = LauncherProblem;
            }
        }
    }
}
