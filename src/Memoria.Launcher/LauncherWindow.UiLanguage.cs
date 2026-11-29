using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Memoria.FF8.Platform;

namespace Memoria.Launcher;

internal sealed partial class LauncherWindow
{
    private readonly ComboBox interfaceLanguage = new() { MinHeight = 36, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Button restartForLanguage = new() { HorizontalAlignment = HorizontalAlignment.Left, IsVisible = false };
    private bool restartAfterClose;

    private sealed record LanguageOption(string? Tag, string Label)
    {
        public override string ToString() => Label;
    }

    private Control CreateInterfaceLanguageSelection()
    {
        string? activeLanguagePreference = Ui.NormalizePreference(LauncherSettings.Load(LauncherSettings.DefaultPath).InterfaceLanguage);
        LanguageOption[] options =
        [
            new(null, Ui.Get("Core.SystemLanguage")),
            .. Ui.Languages.Select(tag => new LanguageOption(tag, Ui.Get(CultureInfo.GetCultureInfo(tag), "Core.LanguageEndonym")))
        ];
        interfaceLanguage.ItemsSource = options;
        LanguageOption lastSavedOption = options.Single(option => option.Tag == activeLanguagePreference);
        interfaceLanguage.SelectedItem = lastSavedOption;
        AutomationProperties.SetName(interfaceLanguage, Ui.Get("Core.InterfaceLanguage"));
        restartForLanguage.Content = Ui.Get("Core.RestartLauncher");
        TextBlock description = LauncherDescription(Ui.Get("Core.InterfaceLanguageHelp"));
        TextBlock pending = LauncherDescription(Ui.Get("Core.LanguagePending"));
        pending.IsVisible = false;
        bool restoringSelection = false;
        interfaceLanguage.SelectionChanged += (_, _) =>
        {
            if (restoringSelection || interfaceLanguage.SelectedItem is not LanguageOption option)
            {
                return;
            }

            try
            {
                LauncherSettings settings = LauncherSettings.Load(LauncherSettings.DefaultPath);
                (settings with { InterfaceLanguage = option.Tag }).Save(LauncherSettings.DefaultPath);
                lastSavedOption = option;
                pending.IsVisible = option.Tag != activeLanguagePreference;
                restartForLanguage.IsVisible = pending.IsVisible;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                restoringSelection = true;
                interfaceLanguage.SelectedItem = lastSavedOption;
                restoringSelection = false;
                _ = LauncherDialogs.ShowAsync(this, Ui.Get("Core.InterfaceLanguage"), Ui.Get("Core.SaveSettingsError", exception.Message));
            }
        };
        restartForLanguage.Click += (_, _) =>
        {
            if (!busy && !maintenanceCleaning && restartForLanguage.IsVisible)
            {
                restartAfterClose = true;
                Close();
            }
        };
        Closed += (_, _) =>
        {
            if (restartAfterClose)
            {
                Program.RestartRequested = true;
            }
        };

        return new StackPanel { Spacing = 8, Children = { description, interfaceLanguage, pending, restartForLanguage } };
    }
}
