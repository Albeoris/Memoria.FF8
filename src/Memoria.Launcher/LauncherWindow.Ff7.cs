using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Memoria.FF7.Resources;
using Memoria.FF8.Platform;

namespace Memoria.Launcher;

internal sealed partial class LauncherWindow
{
    private readonly ComboBox ff7Installations = new() { MinHeight = 32, HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = Ui.Get("Ff7.SelectInstallation") };
    private readonly ComboBox ff7ResourceLanguage = new() { MinHeight = 32, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock ff7Status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button selectFf7 = new() { Content = Ui.Get("Ff7.Browse"), MinWidth = 100 };
    private readonly Button clearFf7 = new() { Content = Ui.Get("Ff7.Clear"), MinWidth = 100 };
    private readonly Button startFf7 = new() { Content = Ui.Get("Ff7.StartDebug"), MinHeight = 38, MinWidth = 180 };
    private string? selectedFf7GameDirectory;
    private string? automaticFf7ResourceLanguage;
    private string? effectiveFf7ResourceLanguage;
    private bool updatingFf7Selection;
    private string? SelectedFf8ForCrossover => selectedInstallationPlayable && SelectedResourceLanguage is not null ? (installations.SelectedItem as GameInstallation)?.Directory : null;

    internal async Task<string?> ResolveFf8ForCrossoverAsync()
    {
        string? directory = SelectedFf8ForCrossover;
        if (directory is not null && await Task.Run(() => GameInstallationSelection.ValidateForEngine(directory)) is not null)
        {
            selectedInstallationPlayable = false;
            return null;
        }
        return directory;
    }

    private Control CreateFf7Selection()
    {
        StackPanel panel = new() { Spacing = 18 };
        panel.Children.Add(CreateGameHero("FINAL FANTASY VII", Ui.Get("Ff7.ExperimentalField"), Ui.Get("Ff7.NewWorld"), ff7: true));
        StackPanel resources = new() { Spacing = 12 };
        resources.Children.Add(ff7Installations);
        WrapPanel actions = new();
        selectFf7.Margin = new Thickness(0, 0, 8, 0);
        actions.Children.Add(selectFf7);
        actions.Children.Add(clearFf7);
        resources.Children.Add(actions);
        string languageLabel = Ui.Get("Ff7.ResourceLanguage");
        AutomationProperties.SetName(ff7ResourceLanguage, languageLabel);
        resources.Children.Add(new StackPanel { Spacing = 5, Children = { LauncherDescription(languageLabel), ff7ResourceLanguage } });
        resources.Children.Add(ff7Status);
        panel.Children.Add(LauncherCard(Ui.Get("Ff7.Installation"), Ui.Get("Ff7.SteamRequirements"), resources));
        panel.Children.Add(LauncherDescription(Ui.Get("Ff7.Scope")));
        panel.Children.Add(LauncherDescription(Ui.Get("Ff7.WorldSwitch")));
        ff7Installations.SelectionChanged += async (_, _) =>
        {
            if (updatingFf7Selection)
            {
                return;
            }
            SetFf7GameDirectory((ff7Installations.SelectedItem as GameInstallation)?.Directory);
            QueueMaintenanceRefresh();
            if (!busy)
            {
                SaveFf7Selection();
                await RecheckOfficialModSelectionAsync();
            }
        };
        ff7ResourceLanguage.SelectionChanged += async (_, _) =>
        {
            if (updatingFf7Selection || ff7ResourceLanguage.SelectedItem is not LanguageOption)
            {
                return;
            }
            ValidateFf7Selection();
            SaveFf7Selection();
            await RecheckOfficialModSelectionAsync();
        };
        selectFf7.Click += async (_, _) => await BrowseFf7Async();
        clearFf7.Click += (_, _) =>
        {
            ff7Installations.SelectedIndex = -1;
        };
        startFf7.Click += async (_, _) => await PlayAsync(ff7Debug: true);
        SetFf7GameDirectory(null);
        return panel;
    }

    private void PopulateFf7Installations(string? previous, IEnumerable<GameInstallation> found)
    {
        GameInstallation[] discovered = found.ToArray();
        IReadOnlyList<GameInstallation> choices = GameInstallationSelection.Order(previous, discovered);
        updatingFf7Selection = true;
        try
        {
            ff7Installations.ItemsSource = choices.Select(choice => discovered.FirstOrDefault(candidate => LauncherCapabilities.PathComparer.Equals(GameInstallationSelection.Normalize(candidate.Directory), choice.Directory)) ?? choice).ToArray();
            ff7Installations.SelectedIndex = choices.Count > 0 ? 0 : -1;
        }
        finally
        {
            updatingFf7Selection = false;
        }
        SetFf7GameDirectory((ff7Installations.SelectedItem as GameInstallation)?.Directory);
    }

    private void SetFf7GameDirectory(string? directory)
    {
        selectedFf7GameDirectory = string.IsNullOrWhiteSpace(directory) ? null : directory;
        try
        {
            IReadOnlyList<string> languages = selectedFf7GameDirectory is null ? [] : Ff7Installation.AvailableLanguages(selectedFf7GameDirectory);
            LauncherSettings settings = LauncherSettings.Load(LauncherSettings.DefaultPath);
            string? preferred = LauncherCapabilities.PathComparer.Equals(GameInstallationSelection.Normalize(settings.Ff7GameDirectory), selectedFf7GameDirectory) ? settings.Ff7ResourceLanguage : null;
            SetFf7LanguageOptions(languages, preferred);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            SetFf7LanguageOptions([], null);
            effectiveFf7ResourceLanguage = null;
            ff7Status.Text = Ui.Get("Ff7.Unavailable", exception.Message);
            UpdateFf7Controls();
            return;
        }
        ValidateFf7Selection();
    }

    private void SetFf7LanguageOptions(IReadOnlyList<string> languages, string? preferred)
    {
        automaticFf7ResourceLanguage = languages.FirstOrDefault();
        LanguageOption[] options = automaticFf7ResourceLanguage is null ? [] :
        [
            new(null, Ui.Get("Ff7.AutomaticResourceLanguage", LanguageName(automaticFf7ResourceLanguage))),
            .. languages.Select(language => new LanguageOption(language, LanguageName(language)))
        ];
        updatingFf7Selection = true;
        try
        {
            ff7ResourceLanguage.ItemsSource = options;
            ff7ResourceLanguage.SelectedItem = options.FirstOrDefault(option => string.Equals(option.Tag, preferred, StringComparison.OrdinalIgnoreCase)) ?? options.FirstOrDefault();
        }
        finally
        {
            updatingFf7Selection = false;
        }
    }

    private void ValidateFf7Selection()
    {
        effectiveFf7ResourceLanguage = null;
        string? language = (ff7ResourceLanguage.SelectedItem as LanguageOption)?.Tag ?? automaticFf7ResourceLanguage;
        if (selectedFf7GameDirectory is null)
        {
            ff7Status.Text = Ui.Get("Ff7.NoInstallation");
        }
        else if (language is null)
        {
            ff7Status.Text = Ui.Get("Ff7.NoResourceLanguages");
        }
        else
        {
            try
            {
                Ff7Installation installation = Ff7Installation.Discover(selectedFf7GameDirectory, language);
                Ff7PcExecutableData.LoadForPlay(installation);
                selectedFf7GameDirectory = installation.RootDirectory;
                effectiveFf7ResourceLanguage = installation.Language;
                ff7Status.Text = Ui.Get("Ff7.LayoutReady", installation.Language);
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                ff7Status.Text = Ui.Get("Ff7.Unavailable", exception.Message);
            }
        }
        UpdateFf7Controls();
    }

    private void UpdateFf7Controls()
    {
        ff7Installations.IsEnabled = !busy;
        ff7ResourceLanguage.IsEnabled = !busy && automaticFf7ResourceLanguage is not null;
        selectFf7.IsEnabled = !busy;
        clearFf7.IsEnabled = !busy && selectedFf7GameDirectory is not null;
        startFf7.IsEnabled = !busy && selectedFf7GameDirectory is not null && effectiveFf7ResourceLanguage is not null && LauncherCapabilities.CanLaunchGame;
        UpdateManageModsAvailability();
    }

    private void SaveFf7Selection()
    {
        try
        {
            LauncherSettings settings = LauncherSettings.Load(LauncherSettings.DefaultPath);
            string? language = (ff7ResourceLanguage.SelectedItem as LanguageOption)?.Tag;
            (settings with { Ff7GameDirectory = selectedFf7GameDirectory, Ff7ResourceLanguage = language }).Save(LauncherSettings.DefaultPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ff7Status.Text = Ui.Get("Ff7.SaveFailed", exception.Message);
        }
    }

    private async Task BrowseFf7Async()
    {
        try
        {
            string? directory = await PickFolderAsync(Ui.Get("Ff7.BrowseTitle"), selectedFf7GameDirectory, Ui.Get("Ff7.BrowseHint"));
            if (directory is null)
            {
                return;
            }
            string language = Ff7Installation.AvailableLanguages(directory).FirstOrDefault() ?? throw new InvalidDataException(Ui.Get("Ff7.NoResourceLanguages"));
            Ff7Installation installation = Ff7Installation.Discover(directory, language);
            Ff7PcExecutableData.LoadForPlay(installation);
            PopulateFf7Installations(installation.RootDirectory, ff7Installations.Items.Cast<GameInstallation>().ToArray());
            SaveFf7Selection();
            QueueMaintenanceRefresh();
            await RecheckOfficialModSelectionAsync();
        }
        catch (Exception exception)
        {
            await ShowErrorAsync(Ui.Get("Ff7.BrowseFailed"), exception);
        }
    }
}
