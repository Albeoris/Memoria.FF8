using Memoria.FF8.Mods;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private const string InstalledIncompatibleGroup = "installed-incompatible-group";
    private sealed record InstalledModRow(string Id, string Name, ModPackageView? View, int IncompatibleCount = 0, bool IsGroupMember = false);

    private bool installedModNarrow;
    private bool installedSearchEditing;
    private bool? installedIncompatibleExpanded;
    private string? installedActionPackageId;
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
        if (modSearch.Length == 0)
        {
            return true;
        }
        RemoteModEntry? entry = InstalledCatalogEntry(package);
        string text = $"{package.Name} {package.Id} {InstalledDescription(package, entry)} {entry?.Author ?? package.JunctionMetadata?.Author}";
        if (package.IsSettingsGroup)
        {
            return text.Contains(modSearch, StringComparison.OrdinalIgnoreCase)
                || package.Id == ModRuntime.MemoriaPackageId && OfficialEntries.Any(item => ModCatalogSource.MatchesSearch(modSearch, item.Name, item));
        }
        return ModCatalogSource.MatchesSearch(modSearch, text, entry, package);
    }

    private IEnumerable<ModPackageView> InstalledPackageViews => OrdinaryModViews.SelectMany(view => view.Package.IsSettingsGroup ? view.Components : [view]).Where(view => !IsInstalledLanguage(view.Package));

    private static bool IsInstalledIncompatible(ModPackageView view) => view.CommittedStatus != ModEffectiveStatus.Active
        && (view.PresentationKind is ModPackagePresentationKind.Incompatible or ModPackagePresentationKind.NoUsableEntries
            || view.Package.Status is ModEffectiveStatus.IncompatibleEdition or ModEffectiveStatus.NoUsableEntries
            || view.PresentationKind == ModPackagePresentationKind.JunctionCompatibilityBlocked && view.CompatibilityAcquisition is null);

    private static bool IsInstalledUnavailable(ModPackageView view) => view.CommittedStatus != ModEffectiveStatus.Active
        && (IsInstalledIncompatible(view) || view.PresentationKind is ModPackagePresentationKind.NoUsableEntries or ModPackagePresentationKind.LoadFailed or ModPackagePresentationKind.JunctionCompatibilityBlocked);

    private bool ShowIncompatibleChildren => installedIncompatibleExpanded ?? modSearch.Length > 0;

    private bool MatchesInstalledFilters(ModPackageView view)
    {
        return (modFilter switch
        {
            1 => view.Package.RequestedEnabled,
            2 => !view.Package.RequestedEnabled,
            3 => view.NeedsAttention,
            _ => true
        }) && (modFormat == 0 || view.Package.Format == ModFormats[modFormat - 1]);
    }

    private InstalledModRow[] InstalledModRows()
    {
        ModPackageView[] packages = OrdinaryModViews.ToArray();
        if (!packages.Any(view => view.Package.Id == ModRuntime.MemoriaPackageId) && OfficialEntries.Any())
        {
            ModPackage group = new(ModRuntime.MemoriaPackageId, ModRuntime.MemoriaPackageId, ModFormat.Memoria, null, false, ModEffectiveStatus.Disabled, "") { IsSettingsGroup = true };
            packages = [new(group, null, "", null, false, false), ..packages];
        }
        List<InstalledModRow> rows = [];
        foreach (ModPackageView view in packages.OrderByDescending(view => IsBundledMemoriaMod(view.Package)))
        {
            if (!IsInstalledIncompatible(view) && (MatchesInstalledFilters(view) && MatchesInstalledSearch(view.Package)
                || view.Components.Any(component => !IsInstalledLanguage(component.Package) && !IsInstalledIncompatible(component) && MatchesInstalledFilters(component) && MatchesInstalledSearch(component.Package))))
            {
                rows.Add(new(view.Package.Id, view.Package.Name, view));
            }
        }
        ModPackageView[] incompatible = packages.SelectMany(view => view.Package.IsSettingsGroup ? view.Components : [view])
            .Where(view => !IsInstalledLanguage(view.Package) && IsInstalledIncompatible(view) && MatchesInstalledFilters(view) && MatchesInstalledSearch(view.Package)).ToArray();
        if (incompatible.Length > 0)
        {
            string title = SystemText("mods.installed.incompatible-group", "Incompatible mods");
            rows.Add(new(InstalledIncompatibleGroup, title, null, incompatible.Length));
            if (ShowIncompatibleChildren)
            {
                rows.AddRange(incompatible.Select(view => new InstalledModRow(view.Package.Id, view.Package.Name, view, IsGroupMember: true)));
            }
        }
        return rows.ToArray();
    }

    private string InstalledGroupSummary(ModPackageView view)
    {
        OfficialModComponent girlNextDoor = OfficialModCatalog.GirlNextDoor;
        ModPackageView[] components = view.Components.Where(component => !IsInstalledLanguage(component.Package))
            .GroupBy(component => MatchesOfficialComponent(component.Package, girlNextDoor) ? girlNextDoor.RuntimePackageId : component.Package.Id, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderByDescending(component => component.Package.Descriptor?.RuntimePackageId == group.Key)
                .ThenByDescending(component => component.Package.Descriptor is not null)
                .ThenByDescending(component => component.CommittedStatus == ModEffectiveStatus.Active).First()).ToArray();
        return FormatSystemText("mods.installed.component-count", "Components: {0} · Unavailable: {1}", components.Length, components.Count(IsInstalledUnavailable));
    }

    private string InstalledRowStatus(InstalledModRow row) => row.View is { } view
        ? IsMemoriaSettingsPackage(view.Package) ? InstalledGroupSummary(view) : ModStatusText(view)
        : FormatSystemText("mods.installed.incompatible-count", "Packages: {0}", row.IncompatibleCount);

    private bool CanToggleInstalled(ModPackageView view) => !IsMemoriaSettingsPackage(view.Package) && view.CanToggle && PackageLockReason(view.Package.Id) is null;

    private void OpenInstalledActions()
    {
        if (ScreenId != "mods" || SelectedModView is not { } view || ModActions(view).Count == 0)
        {
            return;
        }
        installedActionPackageId = view.Package.Id;
        _selections[InstalledActionsScreen] = 0;
        OpenCatalogOverlay(InstalledActionsScreen);
    }

    private void OpenInstalledCard()
    {
        if (selectedModId == InstalledIncompatibleGroup)
        {
            installedIncompatibleExpanded = !ShowIncompatibleChildren;
            modFocusedControlId = "commands";
            _view = null;
            return;
        }
        if (SelectedModView is not { } view)
        {
            return;
        }
        modInspectorOpen = true;
        modFocusedControlId = IsMemoriaSettingsPackage(view.Package) ? "mod-settings"
            : !installedModNarrow ? "commands"
            : CanToggleInstalled(view) ? "mod-card-toggle" : "installed-mod-description";
        _view = null;
    }

    private void SetInstalledSearch(string query)
    {
        if (modSearch != query)
        {
            modSearch = query;
            installedIncompatibleExpanded = null;
            RestoreModSelection(true);
        }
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
        installedSearchEditor.Changed = () => SetInstalledSearch(installedSearchEditor.Text);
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
        if ((package.HasLocalization || package.HasFf7Localization) && OpenWorkshopLocalization is not null)
        {
            return "localization";
        }
        return readGuardianEditor is not null && GuardianEditorEditionSupported && package.Format == ModFormat.Memoria && File.Exists(Path.Combine(package.RootDirectory, GuardianForceAbilityMods.PayloadPath)) ? "gf" : null;
    }
}
