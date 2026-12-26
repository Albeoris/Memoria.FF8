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
    private bool ff9InstallationPlayable;
    private string? SelectedFf9Directory => (ff9Installations.SelectedItem as GameInstallation)?.Directory;
    private string SelectedFf9Language => (ff9ResourceLanguage.SelectedItem as LanguageOption)?.Tag ?? Ff9Launch.DefaultLanguage(Ui.Culture);

    private Control CreateFf9Selection()
    {
        StackPanel panel = new() { Spacing = 18 };
        panel.Children.Add(CreateGameHero("FINAL FANTASY IX", Ui.Get("Ff9.Scope"), Ui.Get("Ff9.Experimental")));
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

        ff9Installations.SelectionChanged += (_, _) =>
        {
            if (!updatingFf9Selection)
            {
                ValidateFf9Selection();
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
        ValidateFf9Selection();
        return panel;
    }

    internal void PopulateFf9Installations(string? previous, IEnumerable<GameInstallation> found, string? preferredLanguage)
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
            SetInstallationChoices(ff9Installations, previous, found);
            ff9ResourceLanguage.ItemsSource = languages;
            ff9ResourceLanguage.SelectedItem = languages.FirstOrDefault(language => string.Equals(language.Tag, preferredLanguage, StringComparison.OrdinalIgnoreCase))
                ?? languages.First(language => language.Tag == defaultLanguage);
        }
        finally
        {
            updatingFf9Selection = false;
        }
        ValidateFf9Selection();
    }

    private void ValidateFf9Selection()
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
        else if (Ff9Launch.MissingResource(directory) is string missing)
        {
            ff9Status.Text = Ui.Get("Ff9.MissingResource", missing);
        }
        else
        {
            ff9InstallationPlayable = true;
            ff9Status.Text = Ui.Get("Core.ReadyToPlay");
        }
        ff9Status.Foreground = ff9InstallationPlayable ? LauncherSuccess : LauncherMuted;
        UpdateFf9Controls();
    }

    private void RefreshFf9QuickSave()
    {
        continueFf9.IsVisible = File.Exists(ApplicationPaths.Current.Ff9QuickSave);
        continueFf9.IsChecked = continueFf9.IsVisible;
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
        try
        {
            LauncherSettings settings = LauncherSettings.Load(LauncherSettings.DefaultPath);
            (settings with { Ff9GameDirectory = SelectedFf9Directory, Ff9ResourceLanguage = SelectedFf9Language }).Save(LauncherSettings.DefaultPath);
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
            if (Ff9Launch.MissingResource(directory) is string missing)
            {
                await LauncherDialogs.ShowAsync(this, Ui.Get("Core.PickFolderFailed"), Ui.Get("Ff9.MissingResource", missing));
                return;
            }
            PopulateFf9Installations(directory, ff9Installations.Items.Cast<GameInstallation>().ToArray(), SelectedFf9Language);
            SaveFf9Selection();
            QueueMaintenanceRefresh();
        }
        catch (Exception exception)
        {
            await ShowErrorAsync(Ui.Get("Core.PickFolderFailed"), exception);
        }
    }
}
