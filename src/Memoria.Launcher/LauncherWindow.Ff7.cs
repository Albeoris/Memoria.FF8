using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Memoria.FF7.Resources;
using Memoria.FF8.Platform;

namespace Memoria.Launcher;

internal sealed partial class LauncherWindow
{
    private readonly ComboBox ff7Installations = new() { MinHeight = 32, HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = Ui.Get("Ff7.SelectInstallation") };
    private readonly TextBlock ff7Status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button selectFf7 = new() { Content = Ui.Get("Ff7.Browse"), MinWidth = 100 };
    private readonly Button clearFf7 = new() { Content = Ui.Get("Ff7.Clear"), MinWidth = 100 };
    private readonly Button startFf7 = new() { Content = Ui.Get("Ff7.StartDebug"), MinHeight = 38, MinWidth = 180 };
    private string? selectedFf7GameDirectory;
    private bool ff7ResourcesAvailable;
    private bool updatingFf7Installations;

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
        resources.Children.Add(ff7Status);
        panel.Children.Add(LauncherCard(Ui.Get("Ff7.Installation"), Ui.Get("Ff7.SteamRequirements"), resources));
        panel.Children.Add(LauncherDescription(Ui.Get("Ff7.SharedEngineRequirements")));
        panel.Children.Add(LauncherDescription(Ui.Get("Ff7.Scope")));
        panel.Children.Add(LauncherDescription(Ui.Get("Ff7.WorldSwitch")));
        ff7Installations.SelectionChanged += (_, _) =>
        {
            if (updatingFf7Installations)
            {
                return;
            }
            SetFf7GameDirectory((ff7Installations.SelectedItem as GameInstallation)?.Directory);
            QueueMaintenanceRefresh();
            if (!busy)
            {
                SaveFf7Selection();
            }
        };
        selectFf7.Click += async (_, _) => await BrowseFf7Async();
        clearFf7.Click += (_, _) =>
        {
            ff7Installations.SelectedIndex = -1;
        };
        startFf7.Click += async (_, _) =>
        {
            if (installations.SelectedItem is not GameInstallation)
            {
                ff7Status.Text = Ui.Get("Ff7.SelectFf8First");
                status.Text = ff7Status.Text;
                return;
            }
            await PlayAsync(ff7Debug: true);
        };
        SetFf7GameDirectory(null);
        return panel;
    }

    private void PopulateFf7Installations(string? previous, IEnumerable<GameInstallation> found)
    {
        GameInstallation[] discovered = found.ToArray();
        IReadOnlyList<GameInstallation> choices = GameInstallationSelection.Order(previous, discovered);
        updatingFf7Installations = true;
        try
        {
            ff7Installations.ItemsSource = choices.Select(choice => discovered.FirstOrDefault(candidate => LauncherCapabilities.PathComparer.Equals(GameInstallationSelection.Normalize(candidate.Directory), choice.Directory)) ?? choice).ToArray();
            ff7Installations.SelectedIndex = choices.Count > 0 ? 0 : -1;
        }
        finally
        {
            updatingFf7Installations = false;
        }
        SetFf7GameDirectory((ff7Installations.SelectedItem as GameInstallation)?.Directory);
    }

    private void SetFf7GameDirectory(string? directory)
    {
        selectedFf7GameDirectory = string.IsNullOrWhiteSpace(directory) ? null : directory;
        ff7ResourcesAvailable = false;
        UpdateFf7Controls();
        if (selectedFf7GameDirectory is null)
        {
            ff7Status.Text = Ui.Get("Ff7.NoInstallation");
            return;
        }
        try
        {
            Ff7Installation installation = Ff7Installation.Discover(selectedFf7GameDirectory);
            Ff7PcExecutableData.LoadForPlay(installation);
            selectedFf7GameDirectory = installation.RootDirectory;
            ff7ResourcesAvailable = true;
            UpdateFf7Controls();
            ff7Status.Text = Ui.Get("Ff7.LayoutReady", installation.Layout);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            ff7Status.Text = Ui.Get("Ff7.Unavailable", exception.Message);
        }
    }

    private void UpdateFf7Controls()
    {
        ff7Installations.IsEnabled = !busy;
        selectFf7.IsEnabled = !busy;
        clearFf7.IsEnabled = !busy && selectedFf7GameDirectory is not null;
        startFf7.IsEnabled = !busy && selectedInstallationPlayable && !ResourceLanguageDiscoveryPending && SelectedResourceLanguage is not null && ff7ResourcesAvailable && LauncherCapabilities.CanLaunchGame;
    }

    private void SaveFf7Selection()
    {
        try
        {
            LauncherSettings settings = LauncherSettings.Load(LauncherSettings.DefaultPath);
            (settings with { Ff7GameDirectory = selectedFf7GameDirectory }).Save(LauncherSettings.DefaultPath);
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
            Ff7Installation installation = Ff7Installation.Discover(directory);
            Ff7PcExecutableData.LoadForPlay(installation);
            PopulateFf7Installations(installation.RootDirectory, ff7Installations.Items.Cast<GameInstallation>().ToArray());
            SaveFf7Selection();
        }
        catch (Exception exception)
        {
            await ShowErrorAsync(Ui.Get("Ff7.BrowseFailed"), exception);
        }
    }
}
