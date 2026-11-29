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
    private readonly Button tryAuto = new() { Content = "Try Auto", IsVisible = false, MinHeight = 30 };
    private GraphicsBackend requestedGraphicsBackend;
    private bool loadingGraphicsBackend;
    private bool savingGraphicsBackend;
    private GraphicsRestartRecovery? pendingGraphicsRecovery;
    private UpdateResume? pendingGraphicsRecoveryResume;
    private bool graphicsPreferenceReadFailed;
    private bool launchFf7Debug;
    private readonly Button browse = new() { Content = "Browse…", MinWidth = 92, Margin = new Thickness(10, 0, 0, 0) };
    private readonly Button mediaSetup = new() { Content = "Set up FFmpeg", MinWidth = 130, MinHeight = 32 };
    private readonly Button play = new() { Content = "Play", MinWidth = 130, MinHeight = 38, IsDefault = true };
    private readonly CheckBox closeAfterLaunch = new() { Content = "Close launcher after starting the game", VerticalAlignment = VerticalAlignment.Center };
    private readonly CheckBox achievementsLocalOnly = new() { Content = "Keep achievements local (disable platform connection)", Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBlock mediaStatus = new() { Text = "Checking FFmpeg…", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
    private readonly ProgressBar mediaProgress = new() { Height = 8, Minimum = 0, Maximum = 100 };
    private readonly TextBlock mediaProgressText = new() { Margin = new Thickness(0, 6, 0, 0), Foreground = LauncherMuted };
    private readonly StackPanel mediaProgressPanel = new() { IsVisible = false, Margin = new Thickness(0, 10, 0, 0) };
    private readonly Button cancelMediaSetup = new() { Content = "Cancel setup", IsVisible = false, Margin = new Thickness(0, 8, 0, 0) };
    private CancellationTokenSource? mediaSetupLifetime;
    private bool closeAfterMediaSetup;
    private readonly TextBox status = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    private string mediaDirectory = MediaToolsInstallation.ResolveDirectory();
    private readonly Button cancel = new() { Content = "Cancel scan", IsVisible = false };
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
        Title = "Memoria — FINAL FANTASY VIII";
        using (Stream icon = typeof(LauncherWindow).Assembly.GetManifestResourceStream("Memoria.Application.ico") ?? throw new InvalidOperationException("The application icon is missing."))
        {
            Icon = new WindowIcon(icon);
        }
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
        graphicsBackend.SelectionChanged += async (_, _) => await SaveGraphicsBackendAsync();
        tryAuto.Click += async (_, _) => await TryAutoAsync();
        mediaSetup.Click += async (_, _) => await RunSetupAsync();
        cancelMediaSetup.Click += (_, _) => mediaSetupLifetime?.Cancel();
        play.Click += async (_, _) => await PlayAsync();
        Opened += async (_, _) =>
        {
            await InitializeAsync();
            if (IsVisible)
            {
                await DiscoverErrorReportAsync();
            }
        };
        Closing += OnClosing;
    }

    private static void Add(Grid grid, Control control, int row)
    {
        Grid.SetRow(control, row);
        grid.Children.Add(control);
    }

    private async Task InitializeAsync()
    {
        SetBusy(true);
        try
        {
            cancel.IsVisible = true;
            List<string> warnings = [];
            LauncherSettings settings = LauncherSettings.Load(LauncherSettings.DefaultPath);
            closeAfterLaunch.IsChecked = settings.CloseAfterLaunch;
            closeAfterLaunch.IsCheckedChanged += (_, _) => SaveSelection(includeWithoutInstallation: true);
            await LoadGraphicsBackendAsync();
            string? previous = settings.LastGameDirectory;
            PopulateFf7Installations(settings.Ff7GameDirectory, []);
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
                    installationProblem.Text = playable.Count == 0 ? "No compatible FINAL FANTASY VIII installation was found. Use Browse to select your game folder." : "Choose the FINAL FANTASY VIII installation you want to play.";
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
            IReadOnlyList<GameInstallation> ff7Found = await Task.Run(() => GameInstallationDiscovery.Find(ff7Warnings.Add, discoveryLifetime.Token, ff7: true), discoveryLifetime.Token);
            PopulateFf7Installations(settings.Ff7GameDirectory, ff7Found);
            QueueMaintenanceRefresh();
            if (ff7Warnings.Count > 0)
            {
                ff7Status.Text += Environment.NewLine + string.Join(Environment.NewLine, ff7Warnings);
            }
            status.Text = warnings.Count > 0 ? string.Join(Environment.NewLine, warnings) : "Choose your installed game folder, then press Play. Browse to select a folder manually.";
            await RefreshMediaStatusAsync();
        }
        catch (OperationCanceledException)
        {
            status.Text = "Discovery cancelled. Browse to select your game folder.";
            if (installations.SelectedItem is null)
            {
                installations.PlaceholderText = status.Text;
            }
        }
        catch (Exception exception)
        {
            await ShowErrorAsync("Game discovery failed. You can still select a folder with Browse.", exception);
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
            await Task.WhenAll(PlayAsync(updateResume), officialMods);
            return;
        }
        await Task.WhenAll(CheckUpdatesAsync(), officialMods);
    }

    private async Task LoadGraphicsBackendAsync()
    {
        loadingGraphicsBackend = true;
        try
        {
            graphicsPreferenceReadFailed = false;
            requestedGraphicsBackend = await Task.Run(() => GraphicsBackendPreferences.Read(GraphicsBackendPreferences.DefaultPath));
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
            graphicsStatus.Text = "Could not read graphics preference: " + exception.Message + " Try Auto to save a new preference.";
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
                Window restartDialog = LauncherDialogs.Create("Graphics backend - requires restart", "Restart game now to apply?\n\nMemoria will preserve your current game in a separate standalone save and resume it. Choose Later to keep playing.", true);
                if (restartDialog.Content is StackPanel panel && panel.Children.LastOrDefault() is StackPanel buttons)
                {
                    ((Button)buttons.Children[0]).Content = "Restart now";
                    ((Button)buttons.Children[1]).Content = "Later";
                }
                if (await restartDialog.ShowDialog<bool>(this))
                {
                    await control.RequestAsync("graphics-restart", () => active.HasExited, name: selected.ToString());
                    graphicsStatus.Text = $"Restarting with requested backend: {selected}. The standalone save is retained if startup fails.";
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException or InvalidOperationException or TimeoutException)
        {
            graphicsStatus.Text = "Could not apply the graphics preference or restart safely: " + exception.Message;
        }
        finally
        {
            savingGraphicsBackend = false;
            SetBusy(false);
        }
    }

    private void UpdateGraphicsStatus()
    {
        string? unavailable = GraphicsBackendSelection.UnavailableReason(requestedGraphicsBackend, HostPlatforms.Current);
        graphicsStatus.Text = unavailable is null ? $"Requested: {requestedGraphicsBackend}. Applies on the next start. Actual backend is reported after graphics initialization." : $"Requested: {requestedGraphicsBackend}. {unavailable}";
        tryAuto.IsVisible = unavailable is not null;
    }

    private async Task BrowseAsync()
    {
        try
        {
            string? folder = await PickFolderAsync("Select the installed FINAL FANTASY VIII folder", (installations.SelectedItem as GameInstallation)?.Directory, "Select a local game folder.");
            if (folder is null)
            {
                return;
            }
            List<GameInstallation> items = installations.Items.Cast<GameInstallation>().ToList();
            GameInstallation? existing = items.FirstOrDefault(item => LauncherCapabilities.PathComparer.Equals(item.Directory, folder));
            if (existing is null)
            {
                existing = new GameInstallation(folder, "Selected folder");
                items.Add(existing);
            }
            installations.ItemsSource = items;
            installations.SelectedItem = existing;
            await ValidateSelectionAsync();
        }
        catch (Exception exception)
        {
            await ShowErrorAsync("Could not select the game folder.", exception);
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
        error ??= SelectedResourceLanguage is null ? "No supported text resources were found in the selected installation." : null;
        installationProblem.Foreground = LauncherProblem;
        installationProblem.Text = error;
        installationProblem.IsVisible = error is not null;
        status.Foreground = error is null ? LauncherSuccess : LauncherProblem;
        status.Text = error ?? (LauncherCapabilities.CanLaunchGame ? "Game files found. Ready to play. Offline play is available without checking for updates." : LauncherCapabilities.GameStatus);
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
            status.Text = "Could not save launcher settings: " + exception.Message;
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
            await ShowErrorAsync("FFmpeg setup failed.", exception);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task<bool> EnsureMediaAsync()
    {
        IProgress<string> discoveryReport = new Progress<string>(message => status.Text = message);
        mediaDirectory = await MediaToolsInstallation.ResolveDirectoryAsync(report: discoveryReport.Report, cancellationToken: updateLifetime.Token);
        if (await MediaToolsInstallation.ValidateAsync(mediaDirectory, discoveryReport.Report, updateLifetime.Token))
        {
            mediaStatus.Text = "FFmpeg is ready for video and audio playback.";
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
            if (!OperatingSystem.IsMacOS() && !await MediaToolsInstallation.ValidateAsync(mediaDirectory) && !await LauncherDialogs.ConfirmAsync(this, "Memoria — FFmpeg setup", $"Download and verify {options.ArchiveName} for video and replacement audio playback?\n\nSource: {options.ReleaseUrl}\nInstall to: {mediaDirectory}\n\nFFmpeg is a separate third-party LGPL dependency. License notices are kept with the tools. Cancel to stay in the launcher."))
            {
                return false;
            }
            bool ready = false;
            if (!await RunMediaSetupAsync(async token => ready = await installation.EnsureAsync(mediaDirectory, _ => true, message => status.Text = message, UpdateMediaProgress, token)))
            {
                return false;
            }
            await RefreshMediaStatusAsync();
            if (ready)
            {
                status.Text = "FFmpeg tools are installed and validated.";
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
        if (!await LauncherDialogs.ConfirmAsync(this, "Memoria — FFmpeg setup", MacFfmpegPrebuiltInstall.Prompt(mediaDirectory, RuntimeInformation.ProcessArchitecture)))
        {
            // Declining keeps the manual LGPL instructions.
            return await installation.EnsureAsync(mediaDirectory, _ => false, message => status.Text = message);
        }
        string failure;
        try
        {
            if (!await RunMediaSetupAsync(token => MacFfmpegPrebuiltInstall.InstallAsync(client, mediaDirectory, UpdateMediaProgress, token)))
            {
                return false;
            }
            await RefreshMediaStatusAsync();
            status.Text = $"Prebuilt FFmpeg {MacFfmpegPrebuiltInstall.Version} was downloaded and validated.";
            return true;
        }
        catch (Exception exception) when (exception is HttpRequestException or TimeoutException or InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException or PlatformNotSupportedException or System.ComponentModel.Win32Exception)
        {
            failure = exception.Message;
            mediaProgressPanel.IsVisible = false;
            status.Text = "The prebuilt FFmpeg package could not be installed: " + failure;
        }
        if (!await LauncherDialogs.ConfirmAsync(this, "Memoria — FFmpeg setup", MacFfmpegSourceBuild.Prompt(mediaDirectory, failure)))
        {
            return await installation.EnsureAsync(mediaDirectory, _ => false, message => status.Text = message);
        }
        if (!await RunMediaSetupAsync(token => MacFfmpegSourceBuild.InstallAsync(client, mediaDirectory, UpdateMediaProgress, token)))
        {
            return false;
        }
        await RefreshMediaStatusAsync();
        status.Text = $"FFmpeg {MacFfmpegSourceBuild.Version} was built from source and validated.";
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
            mediaStatus.Text = "FFmpeg setup was cancelled.";
            status.Text = "FFmpeg setup was cancelled. Start setup again when ready.";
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
        mediaStatus.Text = "Setting up FFmpeg…";
        mediaProgressPanel.IsVisible = true;
        mediaProgress.IsIndeterminate = progress.Stage != MediaToolsStage.Complete && (progress.Stage != MediaToolsStage.Downloading || progress.TotalBytes is not > 0);
        mediaProgress.Value = progress.Stage == MediaToolsStage.Complete ? 100 : progress.TotalBytes is > 0 ? Math.Clamp(100d * progress.BytesReceived / progress.TotalBytes.Value, 0, 100) : 0;
        mediaProgressText.Text = progress.Stage switch
        {
            _ when progress.IsStalled => "No FFmpeg download data for 60 seconds; the transfer may be stalled. Still waiting. Use Cancel setup to stop.",
            MediaToolsStage.FetchingChecksums => "Fetching FFmpeg checksums…",
            MediaToolsStage.Downloading when progress.TotalBytes is > 0 => $"Downloading FFmpeg — {mediaProgress.Value:F0}% · {progress.BytesReceived / 1048576d:F1} / {progress.TotalBytes.Value / 1048576d:F1} MiB",
            MediaToolsStage.Downloading => $"Downloading FFmpeg — {progress.BytesReceived / 1048576d:F1} MiB received",
            MediaToolsStage.Verifying => "Verifying FFmpeg checksum…",
            MediaToolsStage.Extracting => "Extracting FFmpeg…",
            MediaToolsStage.Configuring => "Configuring the FFmpeg LGPL build…",
            MediaToolsStage.Compiling => "Compiling FFmpeg — this takes several minutes…",
            MediaToolsStage.Validating => "Checking FFmpeg executables…",
            MediaToolsStage.Complete => "FFmpeg is installed and ready.",
            _ => throw new ArgumentOutOfRangeException(nameof(progress))
        };
        status.Text = string.Empty;
    }

    private async Task RefreshMediaStatusAsync()
    {
        IProgress<string> report = new Progress<string>(message => status.Text = message);
        mediaDirectory = await MediaToolsInstallation.ResolveDirectoryAsync(report: report.Report, cancellationToken: updateLifetime.Token);
        List<string> diagnostics = [];
        bool ready = await MediaToolsInstallation.ValidateAsync(mediaDirectory, diagnostics.Add, updateLifetime.Token);
        mediaStatus.Text = ready ? "FFmpeg is ready for video and audio playback." : "FFmpeg is unavailable. Use setup or select an LGPL tool pair.";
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
            await PlayAsync(pendingGraphicsRecoveryResume, pendingGraphicsRecovery, launchFf7Debug);
        }
        catch (Exception exception)
        {
            await ShowErrorAsync("Could not resume the preserved game with Auto.", exception);
        }
    }

    private async Task PlayAsync(UpdateResume? resume = null, GraphicsRestartRecovery? graphicsRecovery = null, bool ff7Debug = false, bool openModManager = false)
    {
        if (busy || !IsVisible)
        {
            return;
        }
        launchFf7Debug = ff7Debug;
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
        if (ResourceLanguageDiscoveryPending || SelectedResourceLanguage is null)
        {
            await LauncherDialogs.ShowAsync(this, "Game resources unavailable", "Wait for resource detection, or choose an installation containing supported text resources.");
            return;
        }
        GameInstallation? selected = resume is null ? installations.SelectedItem as GameInstallation : new GameInstallation(resume.GameDirectory, "Update resume");
        if (selected is null)
        {
            status.Text = "Select an installation, or use Browse to choose your game folder.";
            return;
        }
        SetBusy(true);
        bool closeLauncher = false;
        bool gameStarted = false;
        try
        {
            if (await Task.Run(() => GameInstallationSelection.ValidateForEngine(selected.Directory)) is string validationError)
            {
                status.Text = validationError;
                return;
            }
            await LoadGraphicsBackendAsync();
            if (graphicsPreferenceReadFailed)
            {
                return;
            }
            if (GraphicsBackendSelection.UnavailableReason(requestedGraphicsBackend, HostPlatforms.Current) is string unavailable)
            {
                graphicsStatus.Text = unavailable;
                tryAuto.IsVisible = true;
                return;
            }
            bool localOnly = resume?.AchievementsLocalOnly ?? achievementsLocalOnly.IsChecked == true;
            string? launchLanguage = selectedResourceLanguages.Resolve(LauncherSettings.Load(LauncherSettings.DefaultPath), selected.Directory);
            if (!LauncherCapabilities.PathComparer.Equals(resourceLanguageInstallationDirectory, selected.Directory))
            {
                InstalledResourceLanguages resources = await Task.Run(() => GameInstallationResourceLanguages.Discover(selected.Directory));
                launchLanguage = resources.Resolve(LauncherSettings.Load(LauncherSettings.DefaultPath), selected.Directory);
            }
            achievementsLocalOnly.IsChecked = localOnly;
            runningAchievementsLocalOnly = localOnly;
            ProcessStartInfo start = GameInstallationSelection.CreateStartInfo(AppContext.BaseDirectory, selected.Directory, localOnly, graphicsBackend: requestedGraphicsBackend, resourceLanguage: launchLanguage, modelSourceDirectory: selectedModelSourceDirectory, ff7GameDirectory: selectedFf7GameDirectory, ff7Debug: ff7Debug);
            if (!File.Exists(start.FileName))
            {
                throw new FileNotFoundException("The engine is missing. Extract the complete Memoria package, keeping its Data folder beside the launcher executable.", start.FileName);
            }
            if (!await EnsureMediaAsync())
            {
                return;
            }
            bool detached = closeAfterLaunch.IsChecked == true && resume is null && graphicsRecovery is null;
            start = GameInstallationSelection.CreateStartInfo(AppContext.BaseDirectory, selected.Directory, localOnly, mediaDirectory, requestedGraphicsBackend, resourceLanguage: launchLanguage, modelSourceDirectory: selectedModelSourceDirectory, redirectOutput: !detached, ff7GameDirectory: selectedFf7GameDirectory, ff7Debug: ff7Debug, openModManager: openModManager);
            if (openModManager && await Task.Run(IsAnotherGameRunning))
            {
                await ShowRunningGameModInstructionsAsync();
                return;
            }
            await StopLauncherModLibraryAsync();
            if (detached)
            {
                using Process game = Process.Start(start) ?? throw new InvalidOperationException("The game process could not be started.");
                SaveSelection();
                closeLauncher = true;
                return;
            }
            status.Text = "Starting the game…";
            GameUpdateSession control = new();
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
            using TextWriter? console = GameConsole.Open();
            using GameProcessDiagnostics diagnostics = new(console: console);
            string reportLaunchId = Guid.NewGuid().ToString("N");
            start.Environment["MEMORIA_FF8_REPORT_LAUNCH_ID"] = reportLaunchId;
            if (diagnostics.LogPath is not null)
            {
                start.Environment["MEMORIA_FF8_REPORT_LOG_PATH"] = diagnostics.LogPath;
            }
            using Process process = Process.Start(start) ?? throw new InvalidOperationException("The game process could not be started.");
            gameStarted = true;
            runningGame = process;
            runningGameDirectory = selected.Directory;
            gameUpdateSession = control;
            SetBusy(true);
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
                    graphicsStatus.Text = "Waiting for the restarted graphics host. The current game has been preserved.";
                }
                if (!remembered && diagnostics.GraphicsReady is string ready)
                {
                    graphicsStatus.Text = ready;
                    Remember(selected.Directory);
                    remembered = true;
                    WindowState = WindowState.Minimized;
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
            pendingGraphicsRecoveryResume = pendingGraphicsRecovery is null ? null : new UpdateResume(selected.Directory, pendingGraphicsRecovery.StatePath, localOnly);
            if (pendingGraphicsRecovery is not null)
            {
                graphicsStatus.Text = "The restarted graphics host did not initialize. Select Try Auto to resume the preserved game.";
                completion += Environment.NewLine + "Preserved game: " + pendingGraphicsRecovery.StatePath + Environment.NewLine + "Select Try Auto to resume this exact game with an available graphics backend.";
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
                    Remember(selected.Directory);
                }
                if (diagnostics.GraphicsReady is null)
                {
                    tryAuto.IsVisible = pendingGraphicsRecovery is not null || requestedGraphicsBackend != GraphicsBackend.Auto;
                    status.Text = "The host exited without confirming graphics initialization." + Environment.NewLine + completion;
                }
                else
                {
                    status.Text = completion;
                }
            }
            else
            {
                tryAuto.IsVisible = pendingGraphicsRecovery is not null || diagnostics.GraphicsReady is null && requestedGraphicsBackend != GraphicsBackend.Auto;
                status.Text = completion + (resume is null ? string.Empty : Environment.NewLine + "Automatic update save retained at: " + resume.SavePath);
                ErrorIncident incident = await Task.Run(() => diagnostics.CaptureFailure(process.ExitCode, reportLaunchId));
                await ShowReportAsync(status.Text, incident);
            }
        }
        catch (Exception exception)
        {
            WindowState = WindowState.Normal;
            tryAuto.IsVisible = requestedGraphicsBackend != GraphicsBackend.Auto;
            await ShowErrorAsync("Could not start the game.", exception);
        }
        finally
        {
            runningGame = null;
            runningGameDirectory = null;
            gameUpdateSession = null;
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

    private void Remember(string directory)
    {
        try
        {
            ReadSelectionSettings(directory).Save(LauncherSettings.DefaultPath);
            installations.ItemsSource = GameInstallationSelection.Order(directory, installations.Items.Cast<GameInstallation>());
            installations.SelectedIndex = 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            status.Text = $"The game started, but its folder could not be remembered: {exception.Message}";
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
            message += Environment.NewLine + "Could not preserve report evidence: " + exception.Message;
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
                await new ErrorReportDialog("Saved error reports are available. Select an incident to review its details or prepare a report for GitHub.", incidents, incident.Id) { RequestedThemeVariant = ActualThemeVariant }.ShowDialog(this);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            status.Text += Environment.NewLine + "Could not read preserved error evidence: " + exception.Message;
        }
    }

    private void SetBusy(bool value)
    {
        busy = value || updating || runningGame is not null;
        selectedGame.IsEnabled = !busy;
        installations.IsEnabled = !busy;
        browse.IsEnabled = !busy;
        achievementsLocalOnly.IsEnabled = !busy;
        closeAfterLaunch.IsEnabled = !busy;
        UpdateGameLanguageControl();
        browseModelSource.IsEnabled = !busy;
        resetModelSource.IsEnabled = !busy;
        graphicsBackend.IsEnabled = !savingGraphicsBackend && !updating && !loadingGraphicsBackend && (!busy || runningGame is not null) && HostPlatforms.Current == HostPlatform.Windows;
        tryAuto.IsEnabled = !busy;
        mediaSetup.IsEnabled = !busy;
        play.IsEnabled = !busy && selectedInstallationPlayable && !ResourceLanguageDiscoveryPending && SelectedResourceLanguage is not null && LauncherCapabilities.CanLaunchGame;
        UpdateFf7Controls();
        releaseUpdate.IsEnabled = (!busy || runningGame is not null) && !updating && !checkingUpdates && LauncherCapabilities.CanUpdate;
        selectOtherRelease.IsEnabled = !busy && !checkingUpdates && LauncherCapabilities.CanUpdate;
        releaseChoices.IsEnabled = !busy && !checkingUpdates && LauncherCapabilities.CanUpdate;
        RefreshReleaseSelection();
        UpdateMaintenanceControls();
        RenderLauncherMods();
        manageOfficialMods.IsEnabled = LauncherCapabilities.CanLaunchGame && (runningGame is not null || !busy && installations.SelectedItem is GameInstallation);
        if (!busy && closeAfterMediaSetup)
        {
            closeAfterMediaSetup = false;
            Avalonia.Threading.Dispatcher.UIThread.Post(() => Close());
        }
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
            status.Text = "Cancelling FFmpeg setup…";
        }
        else if ((busy || maintenanceCleaning) && !closingForUpdate)
        {
            args.Cancel = true;
            status.Text = "Wait for the current operation to finish, or close the game before closing the launcher.";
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
                status.Text = "Could not stop mod downloads: " + exception.Message;
                status.Foreground = LauncherProblem;
            }
        }
    }
}
