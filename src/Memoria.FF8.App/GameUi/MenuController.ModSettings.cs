using Memoria.FF8.Mods;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private string? modSettingsPackageId;
    private BehaviorModSetting[] modSettings = [];
    private readonly HashSet<string> modSettingsExpanded = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> modSettingsComponentExpansion = [];
    private float modSettingsScrollOffset;
    private string? focusedModSettingsId;
    private ModSettingsEditor? modSettingsEditor;

    private static bool IsMemoriaSettingsPackage(ModPackage package)
    {
        return package.IsSettingsGroup || IsBundledMemoriaMod(package) && package.Id.Equals(ModRuntime.MemoriaPackageId, StringComparison.OrdinalIgnoreCase);
    }

    private BehaviorModSetting[] ReadOrdinaryModSettings(string packageId)
    {
        if (modService is null || IsLanguagePackageId(packageId))
        {
            return [];
        }
        var hiddenComponents = modService.InstalledPackages.Where(package => IsInstalledLanguage(package) && package.Descriptor is not null)
            .SelectMany(package => new[] { package.Descriptor!.Name, package.Descriptor.Id, package.Official?.SettingsKey ?? "" }).Where(name => name.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        hiddenComponents.UnionWith(modScope.HiddenSettings(modService.InstalledPackages));
        return modService.ReadBehaviorSettings(packageId).Where(setting => setting.Descriptor is null || !hiddenComponents.Contains(setting.Descriptor.Id))
            .Where(setting => !hiddenComponents.Contains(setting.Parameter) && (setting.ParentComponent is null || !hiddenComponents.Contains(setting.ParentComponent)))
            .Select(setting => setting.Behavior == "component" && sessionModLocks?.GetBehaviorSettingLockReason(packageId, setting.Behavior, setting.Parameter) is not null ? setting with { Value = 1 } : setting).ToArray();
    }

    private string? ModSettingLockReason(BehaviorModSetting setting)
    {
        return modSettingsPackageId is null ? null : sessionModLocks?.GetBehaviorSettingLockReason(modSettingsPackageId, setting.Behavior, setting.Parameter)
            ?? modService?.GetBehaviorSettingLockReason(modSettingsPackageId, setting.Behavior, setting.Parameter);
    }

    private void RegisterModSettingsScreen()
    {
        ScreenOpened -= RefreshModSettingsOnOpen;
        ScreenOpened += RefreshModSettingsOnOpen;
        string? packageName = OrdinaryModViews.FirstOrDefault(view => view.Package.Id.Equals(modSettingsPackageId, StringComparison.OrdinalIgnoreCase))?.Package.Name
            ?? OrdinaryInstalledMods.FirstOrDefault(package => package.Id.Equals(modSettingsPackageId, StringComparison.OrdinalIgnoreCase))?.Name;
        Register(new MenuScreenDefinition
        {
            Id = "mod-settings",
            Title = packageName is null ? SystemText("mods.settings.screen-title", "Mods · Settings") : FormatSystemText("mods.settings.package-title", "Mods · {0} · Settings", packageName),
            Help = SystemText("mods.settings.auto-apply", "Changes are applied automatically."),
            Entries = _ => ModSettingsRows().Select(row => row.Entry).ToArray(),
            BuildContent = (_, root) =>
            {
                modSettingsEditor = new ModSettingsEditor(this);
                root.Children.Add(modSettingsEditor);
            }
        });
    }

    private string ModSettingLabel(BehaviorModSetting setting)
    {
        if (setting.Behavior == "compatibility")
        {
            return setting.LabelForLanguage(interfaceLanguage?.Invoke());
        }
        if (setting.Stat is { } stat)
        {
            return setting.LabelTranslations is null ? StatusStatLabel(stat) : setting.LabelForLanguage(interfaceLanguage?.Invoke());
        }
        return SystemText($"mods.behavior.{setting.Behavior}.{setting.Parameter}", setting.Label);
    }

    private string StatusStatLabel(Memoria.FF8.Runtime.BattleStatId stat)
    {
        string name = stat.ToString();
        return SystemText("stat." + name.ToLowerInvariant(), name);
    }

    private string ModSettingDescription(BehaviorModSetting setting)
    {
        if (setting.Behavior == "compatibility")
        {
            return setting.DescriptionForLanguage(interfaceLanguage?.Invoke());
        }
        if (setting.Descriptor is { } descriptor)
        {
            return descriptor.DescriptionForLanguage(interfaceLanguage?.Invoke());
        }
        if (setting.Stat is not null)
        {
            return setting.DescriptionForLanguage(interfaceLanguage?.Invoke());
        }
        if (modSettingsPackageId == ModRuntime.MemoriaPackageId && setting is { Behavior: "component", Parameter: "Level-Based Stat Bonuses" })
        {
            return SystemText("mods.level-based-stat-bonuses.description", SystemTextCatalog.LevelBasedStatBonusesDescriptionForLanguage(interfaceLanguage?.Invoke()));
        }
        string description = setting is { Behavior: "component", Parameter: OfficialModCatalog.LegacyGirlNextDoorSettingsKey }
            ? LocalizedOfficialDescription(OfficialModCatalog.GirlNextDoor, setting.Description)
            : SystemText($"mods.behavior.{setting.Behavior}.{setting.Parameter}.description", setting.Description);
        if (setting.Control == "toggle")
        {
            return description;
        }
        string bounds = FormatSystemText("mods.settings.range", "Range: {0}{3}–{1}{3} · Step: {2}{3}", setting.Min, setting.Max, setting.Step, setting.Unit);
        return string.IsNullOrWhiteSpace(description) ? bounds : description + "\n" + bounds;
    }

    private IEnumerable<ModSettingsItem> ModSettingsItems()
    {
        bool memoria = modSettingsPackageId == ModRuntime.MemoriaPackageId;
        ModPackage[] installed = modSettings.Any(setting => setting.Behavior == "component") ? OrdinaryInstalledMods.ToArray() : [];
        RemoteModEntry[] entries = memoria ? OfficialSettingsEntries().ToArray() : [];
        OfficialModComponent[] components = memoria
            ? entries.Select(entry => entry.Official!).Append(OfficialModCatalog.GirlNextDoor).Concat(installed.Select(package => package.Official).OfType<OfficialModComponent>())
                .DistinctBy(component => component.CatalogId).ToArray()
            : [];
        var componentSettings = components.ToDictionary(component => component.CatalogId, FindOfficialComponentSettingIndex);
        var officialEntries = entries.ToDictionary(entry => entry.Official!.CatalogId);
        for (int index = 0; index < modSettings.Length; index++)
        {
            BehaviorModSetting setting = modSettings[index];
            if (setting.ParentComponent is not null)
            {
                continue;
            }
            OfficialModComponent? component = components.FirstOrDefault(component => MatchesOfficialComponent(setting, component));
            if (component is not null && componentSettings[component.CatalogId] != index)
            {
                continue;
            }
            RemoteModEntry? entry = component is not null ? officialEntries.GetValueOrDefault(component.CatalogId) : null;
            ModPackage? package = setting.Behavior == "component" ? installed.FirstOrDefault(package =>
                setting.Descriptor is { } descriptor ? package.Id == descriptor.RuntimePackageId
                : package.Official?.SettingsKey == setting.Parameter || package.Id == ModRuntime.MemoriaPackageId + "/" + setting.Parameter) : null;
            string category = (component ?? package?.Official) is { Category.Length: > 0 } metadata ? metadata.Category : setting.Category;
            if (category.Length == 0 && setting.Behavior == "component")
            {
                bool battle = package?.NativeGameplayContentOnly == true
                    || modSettings.Any(child => child.ParentComponent == setting.Parameter && child.Behavior == "status");
                category = battle ? "Battle" : "Other";
            }
            yield return new(category, index, component, entry, package);
        }
        foreach (RemoteModEntry entry in entries.Where(entry => componentSettings[entry.Official!.CatalogId] < 0))
        {
            yield return new(entry.Official!.Category, null, entry.Official, entry, null);
        }
    }

    private IReadOnlyList<ModSettingsRow> ModSettingsRows()
    {
        List<ModSettingsRow> rows = [];
        var children = Enumerable.Range(0, modSettings.Length).Where(index => modSettings[index].ParentComponent is not null)
            .ToLookup(index => modSettings[index].ParentComponent, StringComparer.Ordinal);
        foreach (var category in ModSettingsItems().GroupBy(item => item.Category, StringComparer.Ordinal))
        {
            if (category.Key.Length > 0)
            {
                bool expanded = modSettingsExpanded.Contains(category.Key);
                string label = SystemText("mods.settings.category." + category.Key.ToLowerInvariant(), category.Key);
                string help = ModSettingsExpansionLabel(expanded);
                rows.Add(new(new("mod-settings-category-" + category.Key, label, help, Action: new("mod-settings-category", category.Key))));
                if (!expanded)
                {
                    continue;
                }
            }
            int depth = category.Key.Length > 0 ? 1 : 0;
            foreach (ModSettingsItem item in category)
            {
                if (item.SettingIndex is not int settingIndex)
                {
                    rows.Add(OfficialComponentRow(item.Official!, depth));
                    continue;
                }
                BehaviorModSetting setting = modSettings[settingIndex];
                if (setting is { Behavior: "compatibility", Parameter: "status/summary" })
                {
                    ModPackage? package = CompatibilitySettingsPackage(modSettingsPackageId);
                    string label = CompatibilitySummaryLabel(package?.Compatibility, setting.Label);
                    string detail = setting.Description == setting.Label ? "" : setting.Description;
                    rows.Add(new(new("mod-compatibility-status", label, detail, Enabled: false), Depth: depth));
                    if (package is not null && CanRetryModCompatibility(package))
                    {
                        rows.Add(new(new("mod-compatibility-retry", RetryCompatibilityLabel, "", Action: new("mod-compatibility-retry", package.Id)), Depth: depth));
                    }
                    continue;
                }
                if (setting.Control == "notice")
                {
                    rows.Add(new(new(SettingId(setting), ModSettingLabel(setting), ModSettingDescription(setting), Enabled: false)));
                    continue;
                }
                bool? expanded = setting.Behavior == "component" && children.Contains(setting.Parameter)
                    ? modSettingsComponentExpansion.GetValueOrDefault(SettingId(setting), setting.Value != 0) : null;
                string? lockReason = ModSettingLockReason(setting);
                rows.Add(ModSettingRow(settingIndex, depth, lockReason, expanded, item));
                if (expanded == true)
                {
                    rows.AddRange(children[setting.Parameter].Select(childIndex => ModSettingRow(childIndex, depth + 1, parentLockReason: lockReason)));
                }
            }
        }
        if (modSettingsPackageId == ModRuntime.MemoriaPackageId)
        {
            AddBatchRow(rows, false);
            AddBatchRow(rows, true);
        }
        return rows;
    }

    private ModSettingsRow ModSettingRow(int index, int depth, string? lockReason = null, bool? expanded = null, ModSettingsItem? item = null, string? parentLockReason = null)
    {
        BehaviorModSetting setting = modSettings[index];
        lockReason ??= ModSettingLockReason(setting);
        string? warning = lockReason != parentLockReason ? LocalizedModSettingLockReason(lockReason) : null;
        string description = ModSettingDescription(setting);
        string id = item?.Component is { } component ? OfficialSettingsId(component) : SettingId(setting);
        return new(new(id, ModSettingLabel(setting), description, Action: new("mod-settings-value"), Enabled: lockReason is null), index, depth, expanded, item?.Official, warning, item?.LocalPackage);
    }

    private ModPackage? CompatibilitySettingsPackage(string? packageId)
    {
        return modService?.InstalledPackages.FirstOrDefault(package => package.Id.Equals(packageId, StringComparison.OrdinalIgnoreCase));
    }

    private bool CanRetryModCompatibility(ModPackage package)
    {
        return modLibrarySnapshot?.OfficialSupported == true && package.RequestedEnabled && package.JunctionHextDocuments.Count > 0
            && package.Status is ModEffectiveStatus.Active or ModEffectiveStatus.NoUsableEntries
            && package.Compatibility is { Support: CompatibilitySupport.FailedPreparation } or { Support: CompatibilitySupport.Partial, CompanionVersion: null };
    }

    private string RetryCompatibilityLabel => SystemText("mods.settings.compatibility.retry", "Retry compatibility");

    private string CompatibilitySummaryLabel(ModCompatibilityState? compatibility, string fallback)
    {
        string label = compatibility?.Support switch
        {
            CompatibilitySupport.Full => SystemText("mods.settings.compatibility.full", "Supported"),
            CompatibilitySupport.Partial => SystemText("mods.settings.compatibility.partial", "Partial compatibility"),
            CompatibilitySupport.FailedPreparation => SystemText("mods.settings.compatibility.failed", "Compatibility preparation failed"),
            _ => fallback
        };
        return compatibility?.CompanionVersion is { Length: > 0 } version ? label + " · " + version : label;
    }

    private string? LocalizedModSettingLockReason(string? reason)
    {
        if (reason is null)
        {
            return null;
        }
        return ModRuntime.HardcoreRequiredPackages.FirstOrDefault(requirement => requirement.Reason == reason)?.PackageId switch
        {
            "Memoria/memoria-meltdown" => SystemText("mods.settings.locked.meltdown", reason),
            "Memoria/Level-Based Stat Bonuses" => SystemText("mods.settings.locked.level-based-stat-bonuses", reason),
            _ => reason
        };
    }

    private string ModSettingsExpansionLabel(bool expanded)
    {
        return expanded ? SystemText("mods.settings.collapse", "Collapse") : SystemText("mods.settings.expand", "Expand");
    }

    private void FocusModSettingsRow(bool focused, int index)
    {
        if (!focused || ScreenId != "mod-settings")
        {
            return;
        }
        focusedModSettingsId = ModSettingsRows().ElementAtOrDefault(index)?.Entry.Id;
        modSettingsEditor?.SetSelectedRow(index);
        if (SelectedIndex != index)
        {
            _selections[ScreenId] = index;
            SoundRequested?.Invoke(MenuSound.Move);
        }
    }

    private void ApplyModSetting(int index, int value, bool expandable = false)
    {
        if (modService is null || modSettingsPackageId is null || RejectCatalogMutation())
        {
            return;
        }
        BehaviorModSetting setting = modSettings[index];
        if (setting.Value == value || ModSettingLockReason(setting) is not null)
        {
            return;
        }
        ModOperationResult result = modService.SetBehaviorSetting(modSettingsPackageId, setting.Behavior, setting.Parameter, value);
        if (!result.Success)
        {
            Message = result.Error ?? SystemText("mods.settings.save-failed", "The mod settings could not be saved.");
            _view = null;
            return;
        }
        modSettings[index] = setting with { Value = value };
        if (Message.Length > 0)
        {
            Message = "";
            _view = null;
        }
        if (expandable)
        {
            SetModSettingsComponentExpanded(index, value != 0);
        }
    }

    private void SetModSettingsComponentExpanded(int index, bool expanded)
    {
        modSettingsComponentExpansion[SettingId(modSettings[index])] = expanded;
        _view = null;
    }

    private bool NavigateModSettings(MenuInput input)
    {
        UiView view = BuildView();
        ModSettingsEditor editor = modSettingsEditor!;
        switch (input)
        {
            case MenuInput.Up:
            case MenuInput.Down:
            case MenuInput.Tab:
            case MenuInput.ReverseTab:
                bool tab = input is MenuInput.Tab or MenuInput.ReverseTab;
                UiElement[] controls = editor.NavigationControls.Where(control => control.Enabled && !control.Bounds.IsEmpty && (tab || !editor.IsComponentActionsControl(control))).ToArray();
                if (controls.Length > 0)
                {
                    UiElement? focused = view.FocusedElement;
                    int index = !tab && focused is not null && editor.IsComponentActionsControl(focused)
                        ? Array.FindIndex(controls, control => control.Id == SelectedEntry?.Id) : Array.IndexOf(controls, focused);
                    int direction = input is MenuInput.Up or MenuInput.ReverseTab ? -1 : 1;
                    int next = index < 0 ? direction < 0 ? controls.Length - 1 : 0 : index + direction;
                    next = tab ? (next + controls.Length) % controls.Length : Math.Clamp(next, 0, controls.Length - 1);
                    view.Focus(controls[next]);
                }
                break;
            case MenuInput.PageUp:
            case MenuInput.PageDown:
                if (ReferenceEquals(view.FocusedElement, editor.HelpScroll))
                {
                    editor.HelpScroll.Key(input == MenuInput.PageUp ? UiKey.PageUp : UiKey.PageDown);
                }
                else
                {
                    editor.Page(view, input == MenuInput.PageUp ? -1 : 1);
                }
                break;
            case MenuInput.FocusRight:
                if (editor.HelpScroll.MaximumOffset > 0)
                {
                    view.Focus(editor.HelpScroll);
                }
                break;
            case MenuInput.FocusLeft:
                view.Focus(editor.NavigationControls.FirstOrDefault(control => control.Enabled && control.Id == SelectedEntry?.Id));
                break;
            case MenuInput.Left:
            case MenuInput.Right:
                UiKey directionKey = input == MenuInput.Left ? UiKey.Left : UiKey.Right;
                if (SelectedEntry is { Action: { Kind: "mod-settings-category" } category } entry && view.FocusedElement?.Id == entry.Id)
                {
                    if (modSettingsExpanded.Contains(category.SubjectId) != (input == MenuInput.Right))
                    {
                        Activate(SelectedIndex);
                    }
                }
                else if (ModSettingsRows().ElementAtOrDefault(SelectedIndex) is { SettingIndex: int settingIndex, Expanded: bool expanded } component && view.FocusedElement?.Id == component.Entry.Id)
                {
                    bool expand = directionKey == UiKey.Right;
                    if (expanded != expand)
                    {
                        SetModSettingsComponentExpanded(settingIndex, expand);
                    }
                }
                else
                {
                    view.Key(directionKey);
                }
                break;
            case MenuInput.Confirm:
                view.Key(UiKey.Confirm);
                break;
            case MenuInput.Actions:
            case MenuInput.Alternate:
                if (ModSettingsRows().ElementAtOrDefault(SelectedIndex) is { HasComponentActions: true } row
                    && (view.FocusedElement?.Id == row.Entry.Id || view.FocusedElement?.Id == ComponentActionsControlId(row.Entry.Id)))
                {
                    OpenComponentActions(row);
                }
                break;
            case MenuInput.Cancel:
                Back();
                break;
        }
        return true;
    }

    private void HandleModSettingsWheel(int x, int y, int delta)
    {
        var point = BuildView().ToDesignPoint(x, y);
        if (modSettingsEditor is { } editor)
        {
            UiScrollPanel? scroll = new[] { editor.Scroll, editor.HelpScroll }.FirstOrDefault(candidate => candidate.Bounds.Contains(point.X, point.Y));
            scroll?.ScrollBy(-delta / 120f * 45 * TextScale);
        }
    }

    private static string ComponentActionsControlId(string rowId) => rowId + "-actions";

    private static string SettingId(BehaviorModSetting setting) => "mod-setting-" + setting.Behavior + "/" + setting.Parameter;

    private void RefreshModSettingsOnOpen(string screen)
    {
        if (screen == "mod-settings")
        {
            RefreshModSettingsRows();
        }
    }

    private void RefreshModSettingsRows()
    {
        if (ScreenId != "mod-settings" || modSettingsPackageId is null)
        {
            return;
        }
        string? selectedId = focusedModSettingsId ?? _view?.FocusedElement?.Id ?? SelectedEntry?.Id;
        modSettings = ReadOrdinaryModSettings(modSettingsPackageId);
        int selected = ModSettingsRows().ToList().FindIndex(row => row.Entry.Id == selectedId);
        _selections[ScreenId] = Math.Max(0, selected);
        focusedModSettingsId = selected >= 0 ? selectedId : null;
        _view = null;
    }

    private bool ExecuteModSettingsAction(MenuAction action)
    {
        if (ExecuteOfficialSettingsAction(action))
        {
            return true;
        }
        if (action.Kind == "official-component-actions")
        {
            if (ModSettingsRows().ElementAtOrDefault(SelectedIndex) is { } row)
            {
                OpenComponentActions(row);
            }
            return true;
        }
        if (action.Kind == "mod-compatibility-retry")
        {
            if (CompatibilitySettingsPackage(action.SubjectId) is { } package && CanRetryModCompatibility(package) && !RejectCatalogMutation())
            {
                modLibrary!.RetryCompatibility(package.Id);
            }
            return true;
        }
        if (action.Kind == "mod-settings-value")
        {
            return true;
        }
        if (action.Kind == "mod-settings-category")
        {
            if (ScreenId == "mod-settings")
            {
                string? selectedId = SelectedEntry?.Id;
                if (!modSettingsExpanded.Add(action.SubjectId))
                {
                    modSettingsExpanded.Remove(action.SubjectId);
                }
                List<ModSettingsRow> rows = ModSettingsRows().ToList();
                int selected = rows.FindIndex(row => row.Entry.Id == selectedId);
                _selections[ScreenId] = selected >= 0 ? selected : rows.FindIndex(row => row.Entry.Action?.SubjectId == action.SubjectId);
                _view = null;
            }
            return true;
        }
        if (action.Kind == "mod-settings-open")
        {
            string? packageId = action.SubjectId.Length > 0 ? action.SubjectId : selectedModId;
            if (packageId is not null)
            {
                modSettings = ReadOrdinaryModSettings(packageId);
                if (modSettings.Length > 0 || packageId == ModRuntime.MemoriaPackageId && OfficialSettingsEntries().Any())
                {
                    modSettingsPackageId = packageId;
                    modSettingsExpanded.Clear();
                    if (modSettings.Any(setting => setting.Behavior == "compatibility"))
                    {
                        modSettingsExpanded.Add("Compatibility");
                    }
                    modSettingsComponentExpansion.Clear();
                    modSettingsScrollOffset = 0;
                    focusedModSettingsId = null;
                    RegisterModSettingsScreen();
                    Push("mod-settings");
                }
            }
            return true;
        }
        return false;
    }

    private sealed record ModSettingsItem(string Category, int? SettingIndex, OfficialModComponent? Component, RemoteModEntry? Official, ModPackage? LocalPackage);
    private sealed record ModSettingsRow(MenuEntry Entry, int? SettingIndex = null, int Depth = 0, bool? Expanded = null, RemoteModEntry? Official = null, string? Warning = null, ModPackage? LocalPackage = null)
    {
        public bool HasComponentActions => Official is not null || LocalPackage is not null;
    }
}
