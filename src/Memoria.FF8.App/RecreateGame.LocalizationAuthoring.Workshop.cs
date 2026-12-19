using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Mods.Localization;
using Memoria.FF8.Resources.Localization;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private string? workshopTranslationPath;
    private string? pendingWorkshopTranslationPath;
    private DebugToolMenuReturn? workshopTranslationRowReturn;
    private bool workshopTranslationPreviousEnabled;
    private bool workshopTranslationPreviousPicking;

    private void OpenWorkshopTranslation(string path)
    {
        if (gameMenus is null || resourceHost is null)
        {
            return;
        }
        path = Ff7Localization.ProjectDirectory(path);
        if (localizationWorkbench.IsEditing)
        {
            pendingWorkshopTranslationPath = path;
            localizationWorkbench.RequestDisable();
            return;
        }
        if (workshopTranslationPath is null || !MenuController.SameWorkshopPackagePath(workshopTranslationPath, path))
        {
            authoringCatalogPage = 0;
            authoringCatalogCategory = null;
        }
        workshopTranslationPath = path;
        ModPackage? installed = resourceHost.Mods.Catalog.Packages.FirstOrDefault(package => package.HasLocalization && MenuController.SameWorkshopPackagePath(package.RootDirectory, path));
        if (installed is null)
        {
            ModPackage package = new("external-localization", Path.GetFileName(Path.TrimEndingDirectorySeparator(path)), ModFormat.Memoria, false, false, ModEffectiveStatus.Disabled, path) { HasLocalization = true };
            StartAuthoringSelection(package, enableWhenReady: false, external: true);
        }
        else
        {
            StartAuthoringSelection(installed, enableWhenReady: false);
        }
        gameMenus.Push("localization-catalog");
    }

    private AuthoringSelection ReadExternalTranslation(ModPackage package)
    {
        LocalizationProject project = LocalizationProjectIO.Read(package.RootDirectory);
        package = package with { Id = project.Manifest.ProjectId };
        return new(package, project, LocalizationCatalog.Empty, project.Entries.ToDictionary(row => row.Key, StringComparer.Ordinal), "", null, External: true);
    }

    private bool ReturnToWorkshopTranslationRows(bool restoreAuthoringMode = true)
    {
        if (workshopTranslationRowReturn is not { } destination)
        {
            return false;
        }
        workshopTranslationRowReturn = null;
        if (localizationWorkbench.IsEditing)
        {
            localizationWorkbench.Session!.Cancel();
        }
        localizationWorkbench.Enabled = restoreAuthoringMode && workshopTranslationPreviousEnabled && authoringSelection?.External != true;
        localizationWorkbench.PickText = localizationWorkbench.Enabled && workshopTranslationPreviousPicking;
        PublishAuthoringPreview();
        RestoreDebugToolMenu(destination);
        return true;
    }
}
