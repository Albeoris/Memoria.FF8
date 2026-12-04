using Memoria.FF8.Mods;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private bool installedModNarrow;
    private bool installedSearchEditing;
    private readonly UiMultilineEditor installedSearchEditor = new() { Id = "mod-search" };
    private readonly Dictionary<string, string> modWorkspaceFocus = new(StringComparer.Ordinal);

    private string modFocusedControlId
    {
        get => modWorkspaceFocus.GetValueOrDefault(ScreenId, "commands");
        set => modWorkspaceFocus[ScreenId] = value;
    }

    private string InstalledDescription(ModPackage package, RemoteModEntry? entry)
    {
        string? local = package.Descriptor?.DescriptionForLanguage(interfaceLanguage?.Invoke());
        return string.IsNullOrWhiteSpace(local) ? entry?.Description ?? "" : local;
    }

    private bool MatchesInstalledSearch(ModPackage package)
    {
        if (modSearch.Length == 0 || package.Name.Contains(modSearch, StringComparison.OrdinalIgnoreCase) || package.Id.Contains(modSearch, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        RemoteModEntry? entry = InstalledCatalogEntry(package);
        return InstalledDescription(package, entry).Contains(modSearch, StringComparison.OrdinalIgnoreCase)
            || (entry?.Author ?? package.JunctionMetadata?.Author)?.Contains(modSearch, StringComparison.OrdinalIgnoreCase) == true;
    }

    private void OpenInstalledActions()
    {
        _selections["mods-actions"] = 0;
        Push("mods-actions");
    }

    private void OpenInstalledCard()
    {
        if (SelectedModView is not { } view)
        {
            return;
        }
        modInspectorOpen = true;
        modFocusedControlId = IsMemoriaSettingsPackage(view.Package) ? "mod-settings" : view.CanToggle && modService?.GetPackageLockReason(view.Package.Id) is null ? "mod-selected-toggle" : "installed-mod-description";
        _view = null;
    }

    internal void ConnectModSearchClipboard(Func<string> paste, Action<string> copy)
    {
        ConnectCatalogClipboard(paste, copy);
        installedSearchEditor.ReadClipboard = () => string.Concat(paste().Where(character => !char.IsControl(character)).Take(100 - installedSearchEditor.Text.Length + installedSearchEditor.SelectionLength));
        installedSearchEditor.WriteClipboard = copy;
    }

    internal bool TryBeginModSearch()
    {
        if (ScreenId == "mods")
        {
            BeginInstalledSearch();
            return true;
        }
        return TryBeginCatalogSearch();
    }

    private void BeginInstalledSearch()
    {
        modInspectorOpen = false;
        modFocusedControlId = "mod-search";
        if (CurrentControlDevice == ControlDevice.Controller)
        {
            Push("mods-search");
            return;
        }
        installedSearchEditor.SetText(modSearch);
        installedSearchEditor.Select(modSearch.Length, 0);
        installedSearchEditor.Changed = () =>
        {
            modSearch = installedSearchEditor.Text;
            RestoreModSelection(true);
        };
        installedSearchEditing = true;
        _view = null;
    }

    internal void EditModSearch(UiEditCommand command, bool extend)
    {
        if (ScreenId == "mods" && installedSearchEditing)
        {
            installedSearchEditor.Command(command, extend);
        }
        else if (IsCatalogSearchEditing)
        {
            EditCatalogSearch(command, extend);
        }
        else if (IsModSearchEditing && command == UiEditCommand.Backspace)
        {
            EnterModSearchCharacter('\b');
        }
    }

    private IReadOnlyList<MenuEntry> InstalledSearchEntries()
    {
        return CatalogSearchEntries().Select(entry => entry.Action?.Kind switch
        {
            "mod-catalog-letter" => entry with { Action = new("mod-search-letter", Value: entry.Action.Value) },
            "mod-catalog-delete" => entry with { Action = new("mod-search-delete") },
            "mod-catalog-clear-search" => entry with { Action = new("mod-search-clear") },
            _ => entry
        }).ToArray();
    }

    private string? EditableWorkshopFamily(ModPackage package)
    {
        if (package.IsBundled || package.Official is not null)
        {
            return null;
        }
        if (package.HasLighting && lightingAuthoringAction is not null)
        {
            return "lighting";
        }
        if (package.HasFieldScene3D && Scene3DAction is not null)
        {
            return "scene";
        }
        if (package.HasLocalization && OpenWorkshopLocalization is not null)
        {
            return "localization";
        }
        return readGuardianEditor is not null && GuardianEditorEditionSupported && package.Format == ModFormat.Memoria && File.Exists(Path.Combine(package.RootDirectory, GuardianForceAbilityMods.PayloadPath)) ? "gf" : null;
    }
}
