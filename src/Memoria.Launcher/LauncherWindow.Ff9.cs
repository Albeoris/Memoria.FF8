using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Memoria.FF8.Platform;

namespace Memoria.Launcher;

internal sealed partial class LauncherWindow
{
    private readonly ComboBox ff9Installations = new() { MinHeight = 32, HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = Ui.Get("Core.ChooseInstallation") };
    private readonly ComboBox ff9ResourceLanguage = new() { MinHeight = 32, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock ff9Status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button selectFf9 = new() { Content = Ui.Get("Core.Browse"), MinWidth = 100, Margin = new Thickness(10, 0, 0, 0) };
    private readonly Button startFf9 = new();
    private readonly CheckBox continueFf9 = new() { Content = Ui.Get("Ff9.Continue"), IsVisible = false };
    private bool updatingFf9Selection;
    private bool selectFf9WhenDiscovered;
    private int ff9SelectionVersion;
    private int ff9BrowseVersion;
    private bool ff9InstallationPlayable;
    private string? SelectedFf9Directory => (ff9Installations.SelectedItem as GameInstallation)?.Directory;
    private string SelectedFf9Language => (ff9ResourceLanguage.SelectedItem as LanguageOption)?.Tag ?? Ff9Launch.DefaultLanguage(Ui.Culture);

    private Control CreateFf9Selection()
    {
        StackPanel panel = new() { Spacing = 18 };
        panel.Children.Add(CreateGameHero(LauncherGame.Ff9, "FINAL FANTASY IX", Ui.Get("Ff9.Scope"), Ui.Get("Ff9.Experimental")));
        Grid selection = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        selection.Children.Add(ff9Installations);
        Grid.SetColumn(selectFf9, 1);
        selection.Children.Add(selectFf9);
        string label = Ui.Get("Ff9.NewGameLanguage");
        AutomationProperties.SetName(ff9ResourceLanguage, label);
        StackPanel resources = new() { Spacing = 10 };
        resources.Children.Add(selection);
        resources.Children.Add(ff9Status);
        resources.Children.Add(new StackPanel { Spacing = 5, Children = { LauncherDescription(label), ff9ResourceLanguage } });
        resources.Children.Add(continueFf9);
        resources.Children.Add(LauncherDescription(Ui.Get("Ff9.SaveHelp")));
        panel.Children.Add(LauncherCard(Ui.Get("Core.GameInstallation"), Ui.Get("Ff9.Requirements"), resources));

        ff9Installations.SelectionChanged += async (_, _) =>
        {
            if (!updatingFf9Selection && await ValidateFf9SelectionAsync())
            {
                SaveFf9Selection();
                QueueMaintenanceRefresh();
            }
        };
        ff9ResourceLanguage.SelectionChanged += (_, _) =>
        {
            if (!updatingFf9Selection && ff9ResourceLanguage.SelectedItem is LanguageOption)
            {
                SaveFf9Selection();
            }
        };
        selectFf9.Click += async (_, _) => await BrowseFf9Async();
        continueFf9.IsCheckedChanged += (_, _) => UpdateFf9Controls();
        startFf9.Click += async (_, _) => await PlayAsync(game: LauncherGame.Ff9);
        _ = ValidateFf9SelectionAsync();
        return panel;
    }

    internal void SetFf9Languages(string? preferredLanguage)
    {
        LanguageOption[] languages =
        [
            new("US", $"{LanguageName("en")} (US)"),
            new("UK", $"{LanguageName("en")} (UK)"),
            new("JP", LanguageName("ja")),
            new("FR", LanguageName("fr")),
            new("GR", LanguageName("de")),
            new("IT", LanguageName("it")),
            new("ES", LanguageName("es"))
        ];
        string defaultLanguage = Ff9Launch.DefaultLanguage(Ui.Culture);
        updatingFf9Selection = true;
        try
        {
            ff9ResourceLanguage.ItemsSource = languages;
            ff9ResourceLanguage.SelectedItem = languages.FirstOrDefault(language => string.Equals(language.Tag, preferredLanguage, StringComparison.OrdinalIgnoreCase))
                ?? languages.First(language => language.Tag == defaultLanguage);
        }
        finally
        {
            updatingFf9Selection = false;
        }
    }

    private async Task DiscoverFf9InstallationsAsync(string? previous)
    {
        CancellationToken token = discoveryLifetime.Token;
        List<string> warnings = [];
        GameInstallation[] Find()
        {
            string? directory = GameInstallationSelection.Normalize(Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR")) ?? previous;
            return InstallationChoices(directory, GameInstallationDiscovery.Find(warnings.Add, token, LauncherGame.Ff9));
        }

        try
        {
            if (!await PopulateFf9InstallationsAsync(Find, token))
            {
                return;
            }
            if (selectFf9WhenDiscovered && runningGame is null && !selectedInstallationPlayable && effectiveFf7ResourceLanguage is null && ff9InstallationPlayable)
            {
                selectedGame.SelectedIndex = (int)LauncherGame.Ff9;
            }
            if (warnings.Count > 0)
            {
                ff9Status.Text += Environment.NewLine + string.Join(Environment.NewLine, warnings);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            ff9Status.Text = Ui.Get("Core.ScanCancelled");
        }
        catch (Exception exception)
        {
            ff9Status.Text = Ui.Get("Core.ScanFailed") + Environment.NewLine + exception.Message;
        }
    }

    internal async Task<bool> PopulateFf9InstallationsAsync(Func<GameInstallation[]> find, CancellationToken cancellation = default)
    {
        int version = ++ff9SelectionVersion;
        GameInstallation[] choices = await Task.Run(find, cancellation);
        if (version != ff9SelectionVersion || cancellation.IsCancellationRequested || updateLifetime.IsCancellationRequested)
        {
            return false;
        }
        updatingFf9Selection = true;
        try
        {
            SetInstallationChoices(ff9Installations, choices);
        }
        finally
        {
            updatingFf9Selection = false;
        }
        return await ValidateFf9SelectionAsync(version, cancellation);
    }

    private Task<bool> ValidateFf9SelectionAsync() => ValidateFf9SelectionAsync(++ff9SelectionVersion, updateLifetime.Token);

    private async Task<bool> ValidateFf9SelectionAsync(int version, CancellationToken cancellation)
    {
        ff9InstallationPlayable = false;
        if (!OperatingSystem.IsWindows() || !HostPlatforms.IsSupportedArchitecture)
        {
            ff9Status.Text = Ui.Get("Ff9.Platform");
        }
        else if (SelectedFf9Directory is not string directory)
        {
            ff9Status.Text = Ui.Get("Core.SelectOrBrowse");
        }
        else
        {
            UpdateFf9Controls();
            ff9Status.Text = "…";
            string? missing = await Task.Run(() => Ff9Launch.MissingResource(directory));
            if (version != ff9SelectionVersion || cancellation.IsCancellationRequested || updateLifetime.IsCancellationRequested)
            {
                return false;
            }
            ff9InstallationPlayable = missing is null;
            ff9Status.Text = missing is null ? Ui.Get("Core.ReadyToPlay") : Ui.Get("Ff9.MissingResource", missing);
        }
        ff9Status.Foreground = ff9InstallationPlayable ? LauncherSuccess : LauncherMuted;
        UpdateFf9Controls();
        return true;
    }

    private void RefreshFf9QuickSave()
    {
        continueFf9.IsVisible = File.Exists(ApplicationPaths.Current.Ff9QuickSave);
        continueFf9.IsChecked = false;
        UpdateFf9Controls();
    }

    private void UpdateFf9Controls()
    {
        ff9Installations.IsEnabled = !busy;
        ff9ResourceLanguage.IsEnabled = !busy && continueFf9.IsChecked != true;
        selectFf9.IsEnabled = !busy;
        continueFf9.IsEnabled = !busy;
        startFf9.IsEnabled = !busy && ff9InstallationPlayable;
    }

    private void SaveFf9Selection()
    {
        if (SelectedGame == LauncherGame.Ff9)
        {
            _ = InitializeLauncherModsAsync();
        }
        try
        {
            LauncherSettings settings = LauncherSettings.Load(LauncherSettings.DefaultPath);
            (settings with { Ff9GameDirectory = SelectedFf9Directory ?? settings.Ff9GameDirectory, Ff9ResourceLanguage = SelectedFf9Language }).Save(LauncherSettings.DefaultPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ff9Status.Text = Ui.Get("Core.SaveSettingsError", exception.Message);
        }
    }

    private async Task BrowseFf9Async()
    {
        try
        {
            string? directory = await PickFolderAsync(Ui.Get("Ff9.BrowseTitle"), SelectedFf9Directory, Ui.Get("Core.LocalFolderRequired"));
            if (directory is null)
            {
                return;
            }
            int version = ff9SelectionVersion;
            int request = ++ff9BrowseVersion;
            string? missing = await Task.Run(() => Ff9Launch.MissingResource(directory));
            if (request != ff9BrowseVersion || version != ff9SelectionVersion || updateLifetime.IsCancellationRequested)
            {
                return;
            }
            if (missing is not null)
            {
                await LauncherDialogs.ShowAsync(this, Ui.Get("Core.PickFolderFailed"), Ui.Get("Ff9.MissingResource", missing));
                return;
            }
            GameInstallation[] known = ff9Installations.Items.Cast<GameInstallation>().ToArray();
            if (!await PopulateFf9InstallationsAsync(() => InstallationChoices(directory, known)))
            {
                return;
            }
            SaveFf9Selection();
            QueueMaintenanceRefresh();
        }
        catch (Exception exception)
        {
            await ShowErrorAsync(Ui.Get("Core.PickFolderFailed"), exception);
        }
    }
}
