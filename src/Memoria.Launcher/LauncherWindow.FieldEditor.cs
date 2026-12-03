using System.Diagnostics;
using Memoria.FF8.Platform;

namespace Memoria.Launcher;

internal sealed partial class LauncherWindow
{
    private async Task OpenFieldEditorAsync()
    {
        if (installations.SelectedItem is not GameInstallation selected)
        {
            status.Text = Ui.Get("Core.SelectOrBrowse");
            return;
        }
        if (ResourceLanguageDiscoveryPending || SelectedResourceLanguage is null)
        {
            await LauncherDialogs.ShowAsync(this, Ui.Get("Core.ResourcesUnavailable"), Ui.Get("Core.ResourcesUnavailableHelp"));
            return;
        }
        try
        {
            if (await Task.Run(() => GameInstallationSelection.ValidateForEngine(selected.Directory)) is string issue)
            {
                status.Text = issue;
                return;
            }
            await LoadGraphicsBackendAsync();
            if (graphicsPreferenceReadFailed)
            {
                return;
            }
            string? language = selectedResourceLanguages.Resolve(LauncherSettings.Load(LauncherSettings.DefaultPath), selected.Directory);
            ProcessStartInfo start = GameInstallationSelection.CreateFieldEditorStartInfo(AppContext.BaseDirectory, selected.Directory, requestedGraphicsBackend, language, selectedModelSourceDirectory, mediaDirectory, Ui.Culture.Name);
            if (!File.Exists(start.FileName))
            {
                await LauncherDialogs.ShowAsync(this, Ui.Get("Core.FieldEditor"), Ui.Get("Core.FieldEditorMissing"));
                return;
            }
            if (!File.Exists(start.ArgumentList[1]))
            {
                await LauncherDialogs.ShowAsync(this, Ui.Get("Core.FieldEditor"), Ui.Get("Core.MissingEngine"));
                return;
            }
            using Process process = Process.Start(start) ?? throw new InvalidOperationException(Ui.Get("Core.FieldEditorStartFailed"));
        }
        catch (Exception exception) when (exception is IOException or ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            await LauncherDialogs.ShowAsync(this, Ui.Get("Core.FieldEditorStartFailed"), exception.Message);
        }
    }
}
