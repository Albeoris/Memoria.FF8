using Memoria.FF8.Mods;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private const string InstalledActionsScreen = "mods-actions";
    private const string InstalledFiltersScreen = "mods-installed-filters";
    private const string InstalledDeleteScreen = "mods-confirm-delete";
    private IModService? modService;
    private IModService? sessionModLocks;
    private IDisposable? modSubscription;
    private string modSearch = "";
    private int modFilter;
    private int modFormat;
    private string? selectedModId;
    private int modSelectedOrdinal;
    private int modPageSize = 1;
    private bool modInspectorOpen;
    private UiScrollPanel? installedModInspectorScroll;
    private float installedModInspectorOffset;
    private UiRect modTableBounds;
    private int modWheelDelta;
    private Task? localModDeletion;
    private static readonly string[] ModFilters = ["All mods", "Enabled in settings", "Disabled in settings", "Needs attention"];
    private static readonly Dictionary<ModCatalogGame, ModFormat[]> FormatsByGame = Enum.GetValues<ModCatalogGame>().ToDictionary(game => game, game => Enum.GetValues<ModFormat>().Where(new ModCatalogScope(game, null).Includes).ToArray());
    private ModFormat[] ModFormats => FormatsByGame[modScope.Game];
    private IEnumerable<ModPackageView> OrdinaryModViews => modScope.VisiblePackages(modService?.View.Packages ?? []).Where(view => !IsInstalledLanguage(view.Package));
    private IEnumerable<ModPackage> OrdinaryInstalledMods => (modService?.InstalledPackages ?? []).Where(package => modScope.Includes(package) && !IsInstalledLanguage(package));
    private bool IsInstalledLanguage(ModPackage package) => LanguagePackages.IsLanguage(package, modLibrarySnapshot?.LanguageEntries ?? []);
    private bool IsLanguagePackageId(string? id) => id is not null && modService?.InstalledPackages.Any(package => package.Id.Equals(id, StringComparison.OrdinalIgnoreCase) && IsInstalledLanguage(package)) == true;
    private string? PackageLockReason(string id) => sessionModLocks?.GetPackageLockReason(id) ?? modService?.GetPackageLockReason(id);

    private bool IsInstalledCommandOverlay => ScreenId is InstalledActionsScreen or InstalledFiltersScreen or InstalledDeleteScreen;
    private string InstalledFiltersTitle => SystemText("mods.installed.filters-and-settings", "Filters & settings");

    internal void DisconnectMods()
    {
        ClearPreviewIndex();
        modSubscription?.Dispose();
        modSubscription = null;
        modService = null;
        sessionModLocks = null;
        ScreenOpened -= RefreshCatalogOnOpen;
        modLibrary = null;
        modLibrarySnapshot = null;
        readModGame = null;
    }

    internal void ConnectMods(IModService service, IModService? sessionLocks = null)
    {
        modScope = new(CurrentModGame(), modLibrarySnapshot?.TargetProfile);
        RegisterModSettingsScreen();
        modSubscription?.Dispose();
        modService = service;
        sessionModLocks = sessionLocks;
        modSubscription = service.Subscribe(_ =>
        {
            _liveData = null;
            _view = null;
            RestoreModSelection();
            RefreshModSettingsRows();
        });
        RegisterModWorkshop();
        Register(new MenuScreenDefinition { Id = "gf-mod-review", Title = "Mods · GF changes review", Help = "No gameplay editor is connected.", Entries = _ => [] });
        Register(new MenuScreenDefinition
        {
            Id = "mods-search",
            Title = "Mods · Search",
            Help = "Type a package name or ID. Confirm/Back finishes text entry; changes are kept.",
            Columns = 8,
            Entries = _ => InstalledSearchEntries(),
            Details = _ => [FormatSystemText("ui.connectmods.details.search.mods.template", "Search mods: {0}\u2502", modSearch), SystemText("ui.connectmods.details.matches.package.names.and.ids", "Matches package names and IDs.")],
            BuildContent = (c, panel) => panel.Children.Add(c.BuildModCharacterPage(c.modSearch + "│", "mod-search-characters"))
        });
        Register(new MenuScreenDefinition
        {
            Id = "mods",
            GalleryEligible = true,
            Title = "Mods",
            Help = "Requested settings are saved immediately. Status shows what is currently in use.",
            MainCommand = true,
            Entries = controller => controller.ModEntries(),
            Details = controller => controller.ModDetails(),
            BuildContent = (controller, panel) => panel.Children.Add(new ModListElement(controller))
        });
        Register(new MenuScreenDefinition
        {
            Id = InstalledFiltersScreen,
            Title = "Filters & settings",
            TitleText = _ => InstalledFiltersTitle,
            Help = "",
            Entries = _ => InstalledFilterActions(),
            BuildContent = (_, panel) => panel.Children.Add(BuildInstalledCommandOverlay())
        });
        Register(new MenuScreenDefinition
        {
            Id = InstalledActionsScreen, Title = "Mods · Actions", Help = "",
            TitleText = _ => InstalledActionView?.Package.Name ?? SystemText("mods.list.actions", "Actions"),
            Entries = _ => InstalledActionView is { } view ? ModActions(view) : [],
            Details = _ => InstalledActionView is { } view ? ModDetails(view) : [],
            BuildContent = (_, panel) => panel.Children.Add(BuildInstalledCommandOverlay())
        });
    }

    private CatalogOverlayElement BuildInstalledCommandOverlay()
    {
        MenuScreenDefinition screen = CurrentScreen;
        CatalogAction[] actions = Entries.Where(entry => entry.Action is not null).Select(entry =>
            new CatalogAction(entry.Id, entry.Label, () => ExecuteInstalledOverlayAction(entry.Action!), entry.Enabled)).ToArray();
        string title = screen.TitleText?.Invoke(this) ?? screen.Title;
        string help = Message.Length > 0 ? Message : ScreenId == InstalledDeleteScreen ? screen.Help : "";
        return new(this, new(title, help, actions), showBack: ScreenId != InstalledDeleteScreen, scrollTitle: true);
    }

    private void ExecuteInstalledOverlayAction(MenuAction action)
    {
        actionSound = null;
        Execute(action);
        if (action.Kind != "menu-back")
        {
            SoundRequested?.Invoke(actionSound ?? MenuSound.Confirm);
        }
    }

    private void OpenInstalledFilters()
    {
        _selections[InstalledFiltersScreen] = 0;
        OpenCatalogOverlay(InstalledFiltersScreen, "status");
    }

    private IReadOnlyList<MenuEntry> InstalledFilterActions()
    {
        return
        [
            new("status", FormatSystemText("ui.modactions.entry.label.status.template", "Status: {0}", ModFilterLabels()[modFilter]), SystemText("ui.modactions.entry.help.change.requested.state.filter", "Change requested-state filter."), Action: new("mod-filter")),
            new("format", FormatSystemText("ui.modactions.entry.label.format.template", "Format: {0}", ModFormatLabels()[modFormat]), SystemText("ui.modactions.entry.help.change.package.format.filter", "Change package format filter."), Action: new("mod-format")),
            new("clear", SystemText("ui.modactions.entry.label.clear.filters", "Clear filters"), SystemText("ui.modactions.entry.help.clear.search.status.and.format", "Clear search, status and format."), Action: new("mod-clear")),
            new("policy", (modService?.View.AutoEnableNewMods == true ? "☑ " : "☐ ") + SystemText("ui.modactions.entry.label.automatically.enable.new.mods", "Automatically enable new mods"), SystemText("ui.modactions.entry.help.explicit.choices.are.kept.turning.off.preserves.existing", "Explicit choices are kept. Turning off preserves existing packages."), Action: new("mod-auto"), Enabled: !IsFixtureContext)
        ];
    }

    private ModPackageView? InstalledActionView => InstalledModRows().Select(row => row.View).OfType<ModPackageView>()
        .Concat(OrdinaryModViews).Concat(InstalledPackageViews).FirstOrDefault(view => view.Package.Id.Equals(installedActionPackageId, StringComparison.OrdinalIgnoreCase));

    private IReadOnlyList<MenuEntry> ModActions(ModPackageView selected)
    {
        ModPackage package = selected.Package;
        if (IsMemoriaSettingsPackage(package))
        {
            return [];
        }
        List<MenuEntry> actions = [];
        if (CanToggleInstalled(selected))
        {
            string label = package.RequestedEnabled ? CatalogWorkspaceText("disable", "Disable") : CatalogWorkspaceText("enable", "Enable");
            actions.Add(new("selection", label, SystemText("ui.modactions.entry.help.save.the.selected.package.s.requested.setting", "Save the selected package's requested setting."), Action: new("mod-toggle", package.Id)));
        }
        if (ReadOrdinaryModSettings(package.Id).Length > 0)
        {
            actions.Add(new("mod-settings", SystemText("mods.settings.title", "Settings"), "", Action: new("mod-settings-open", package.Id)));
        }
        if (CanRetryModCompatibility(package))
        {
            actions.Add(new("mod-compatibility-retry", RetryCompatibilityLabel, "", Action: new("mod-compatibility-retry", package.Id)));
        }
        if (HasInstalledModPreview(package))
        {
            actions.Add(new("mod-preview", SystemText("mods.library.preview", "Preview changes"), "", Action: new("mod-preview-installed", package.Id)));
        }
        RemoteModEntry? owned = OwnedCatalogEntry(package);
        if (modLibrary is not null && owned is { } entry)
        {
            if (EntryJob(entry) is { CanInstall: true } job)
            {
                actions.Add(new("package-install", InstallJobLabel(job), job.Details ?? "", Action: new("mod-package-install", package.Id)));
            }
            else if (EntryJob(entry) is null && ReplacementFor(entry) is { } replacement)
            {
                actions.Add(new("package-replace", ReplacementLabel(replacement), SystemText("mods.package.replace-description", "Download and check this release before applying it."), Action: new("mod-package-replace", package.Id, Value: replacement.ToString())));
            }
            if (ManagedMod(entry) is { CanUninstall: true, Pending: false })
            {
                actions.Add(new("package-uninstall", SystemText("mods.package.uninstall", "Uninstall"), SystemText("mods.package.uninstall-description", "Schedule removal of this managed package."), Action: new("mod-package-uninstall", package.Id)));
            }
            foreach (CatalogAction transfer in InstalledTransferActions(package, entry))
            {
                actions.Add(new(transfer.Id, transfer.Label, "", Action: new("mod-installed-transfer", package.Id, Value: transfer.Id), Enabled: transfer.Enabled));
            }
        }
        if (OwnedCatalogReceipt(package) is null && !IsFixtureContext && localModDeletion is null && modService?.CanDeleteLocalPackage(package) == true)
        {
            actions.Add(new("delete-local", SystemText("mods.package.confirm-delete", "Delete local mod"), package.Name, Action: new("mod-delete-request", package.Id)));
        }
        if (EditableWorkshopFamily(package) is { } family)
        {
            actions.Add(new("edit-project", SystemText("mods.workspace.edit-project", "Edit in workshop"), package.Name, Action: new("mod-workshop-project", package.Id, Value: family)));
        }
        if (InstalledCatalogEntry(package) is { } comparable && CanCompareCatalogCards(comparable))
        {
            actions.Add(new("compare-cards", SystemText("mods.workspace.compare", "Compare mods"), package.Name, Action: new("mod-compare-installed", package.Id)));
        }
        return actions;
    }

    private IReadOnlyList<CatalogAction> InstalledTransferActions(ModPackage package, RemoteModEntry entry)
    {
        List<CatalogAction> actions = [];
        AddCatalogTransferActions(entry with { Name = package.Name }, EntryJob(entry), (id, label, execute, mutation) =>
            actions.Add(new(id, label, execute, !mutation || !IsFixtureContext)));
        return actions;
    }

    private RemoteModEntry? OwnedCatalogEntry(ModPackage package)
    {
        ModLibraryInstallation? receipt = OwnedCatalogReceipt(package);
        return receipt is null ? null : OrdinaryCatalogEntries.FirstOrDefault(entry => entry.SourceId == receipt.SourceId && entry.Id == receipt.Id) ?? receipt.Entry;
    }

    private ModLibraryInstallation? OwnedCatalogReceipt(ModPackage package) => modLibrarySnapshot?.Installations.FirstOrDefault(item => item.PackageId.Equals(package.Id, StringComparison.OrdinalIgnoreCase));

    private RemoteModEntry? InstalledCatalogEntry(ModPackage package)
    {
        return OwnedCatalogEntry(package) ?? OrdinaryCatalogEntries.FirstOrDefault(entry => entry.Official is { } official ? MatchesOfficialComponent(package, official) : package.MatchesCatalogEntry(entry));
    }

    private bool HasModReview => !Ff7Settings && modService!.View.Diagnostics.Any(diagnostic => diagnostic.Code == "Memoria.GuardianForceReview");

    internal void RefreshModView()
    {
        if (localModDeletion is { IsCompleted: true } deletion)
        {
            localModDeletion = null;
            SetSystemMessage(() => deletion.Exception?.GetBaseException().Message ?? SystemText("mods.package.deleted", "Mod removed."));
            _view = null;
        }
        RefreshLibraryView();
        PollModPreview();
    }

    private void ConfirmLocalModDeletion(ModPackage package)
    {
        if (IsFixtureContext || localModDeletion is not null || OwnedCatalogReceipt(package) is not null || modService?.CanDeleteLocalPackage(package) != true)
        {
            return;
        }
        Register(new MenuScreenDefinition
        {
            Id = InstalledDeleteScreen,
            Title = SystemText("mods.package.confirm-delete", "Delete local mod"),
            Help = FormatSystemText("mods.package.confirm-delete-description", "Permanently remove {0} from the Mods folder?", package.Name),
            Entries = _ =>
            [
                new("cancel", SystemText("mods.official.cancel", "Cancel"), "", Action: new("menu-back")),
                new("delete", SystemText("mods.package.delete", "Delete"), package.RootDirectory, Action: new("mod-delete-local", package.Id, Value: package.RootDirectory))
            ],
            BuildContent = (_, panel) => panel.Children.Add(BuildInstalledCommandOverlay())
        });
        _selections[InstalledDeleteScreen] = 0;
        OpenCatalogOverlay(InstalledDeleteScreen, "cancel");
    }

    private IReadOnlyList<MenuEntry> ModEntries()
    {
        List<MenuEntry> entries =
        [
            new("installed-tab", SystemText("ui.modentries.entry.label.installed.mods", "Installed Mods"), SystemText("ui.modentries.entry.help.installed.packages.and.status", "Installed packages and status."), Action: new("mod-installed-tab")),
            new("mod-search", SystemText("ui.modentries.entry.label.search.mods", "Search mods"), SystemText("ui.modentries.entry.help.search.names.and.ids", "Search names and IDs."), Destination: "mods-search"),
            new("mod-filter", InstalledFiltersTitle, "", Destination: InstalledFiltersScreen)
        ];
        if (!Ff7Settings)
        {
            entries.Insert(1, new("create-tab", SystemText("ui.modentries.entry.label.create.mods", "Create Mods"), SystemText("ui.modentries.entry.help.author.a.gameplay.mod.inside.the.game", "Author a gameplay mod inside the game."), Destination: "mods-create"));
        }
        if (modLibrary is not null)
        {
            entries.Insert(1, new("catalog-tab", "Catalog", "Browse the saved catalog.", Destination: "mods-catalog"));
            entries.Insert(2, new("downloads-tab", "Downloads", "Review pending downloads and installations.", Destination: "mods-downloads"));
        }
        entries.AddRange(InstalledModRows().Select(row => new MenuEntry(row.Id, row.Name, InstalledRowStatus(row), Action: new("mod-open-card", row.Id))));
        if (HasModReview)
        {
            entries.Add(new("gf-review", SystemText("ui.modentries.entry.label.review.gf.changes.pending", "Review GF changes · Pending"), SystemText("ui.modentries.entry.help.review.pending.gameplay.consequences", "Review pending gameplay consequences."), Destination: "gf-mod-review"));
        }
        return entries;
    }

    private InstalledModRow? SelectedInstalledRow => InstalledModRows().FirstOrDefault(row => row.Id.Equals(selectedModId, StringComparison.OrdinalIgnoreCase));
    private ModPackageView? SelectedModView => SelectedInstalledRow?.View;

    private void RestoreModSelection(bool firstWhenMissing = false)
    {
        InstalledModRow[] rows = InstalledModRows();
        int index = Array.FindIndex(rows, row => row.Id.Equals(selectedModId, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            index = firstWhenMissing ? 0 : Math.Clamp(modSelectedOrdinal, 0, Math.Max(0, rows.Length - 1));
            selectedModId = rows.ElementAtOrDefault(index)?.Id;
            installedModInspectorOffset = 0;
            if (!installedSearchEditing)
            {
                modWorkspaceFocus["mods"] = "commands";
                modInspectorOpen = false;
            }
        }
        modSelectedOrdinal = index;
        if (selectedModId is not null)
        {
            _selections["mods"] = Math.Max(0, ModEntries().ToList().FindIndex(entry => entry.Id.Equals(selectedModId, StringComparison.OrdinalIgnoreCase)));
        }
        _view = null;
    }

    private void SelectMod(string id)
    {
        if (InstalledPackageViews.Any(view => view.Package.Id.Equals(id, StringComparison.OrdinalIgnoreCase) && IsInstalledIncompatible(view)))
        {
            installedIncompatibleExpanded = true;
        }
        if (!string.Equals(selectedModId, id, StringComparison.OrdinalIgnoreCase))
        {
            installedModInspectorOffset = 0;
        }
        selectedModId = id;
        modSelectedOrdinal = Math.Max(0, Array.FindIndex(InstalledModRows(), row => row.Id.Equals(id, StringComparison.OrdinalIgnoreCase)));
        _selections["mods"] = Math.Max(0, ModEntries().ToList().FindIndex(entry => entry.Id.Equals(id, StringComparison.OrdinalIgnoreCase)));
    }

    private void MoveModSelection(int direction, bool page)
    {
        InstalledModRow[] rows = InstalledModRows();
        if (rows.Length == 0)
        {
            return;
        }
        int index = Math.Max(0, Array.FindIndex(rows, row => row.Id.Equals(selectedModId, StringComparison.OrdinalIgnoreCase)));
        int next = Math.Clamp(index + direction, 0, rows.Length - 1);
        if (page)
        {
            int lastPage = (rows.Length - 1) / modPageSize;
            int nextPage = Math.Clamp(index / modPageSize + direction, 0, lastPage);
            next = Math.Min(nextPage * modPageSize + index % modPageSize, rows.Length - 1);
        }
        SelectMod(rows[next].Id);
        _view = null;
    }

    internal void HandleModsWheel(int x, int y, int delta)
    {
        if (ScreenId == "mods-preview")
        {
            ScrollModPreview(x, y, delta);
            return;
        }
        if (ScreenId == "mods-library-details")
        {
            BuildView();
            catalogDetailsScroll?.ScrollBy(-delta / 120f * 48 * TextScale);
            return;
        }
        if (ScreenId == "mod-settings")
        {
            HandleModSettingsWheel(x, y, delta);
            return;
        }
        var point = BuildView().ToDesignPoint(x, y);
        UiScrollPanel? activeInspector = IsLibraryScreen ? catalogInspectorScroll : ScreenId == "mods" ? installedModInspectorScroll : null;
        if (activeInspector is { Visible: true } details && details.Bounds.Contains(point.X, point.Y))
        {
            details.ScrollBy(-delta / 120f * 48 * TextScale);
            return;
        }
        if (!modTableBounds.Contains(point.X, point.Y))
        {
            modWheelDelta = 0;
            return;
        }
        modWheelDelta += delta;
        while (Math.Abs(modWheelDelta) >= 120)
        {
            int direction = modWheelDelta > 0 ? -1 : 1;
            if (IsLibraryScreen)
            {
                FocusableDescendants(BuildView().Root).FirstOrDefault(element => element.Id == "commands")?.Key(direction < 0 ? UiKey.PageUp : UiKey.PageDown);
            }
            else
            {
                MoveModSelection(direction, true);
            }
            modWheelDelta += direction * 120;
        }
    }

    public bool EnterModSearchCharacter(char character)
    {
        if (IsOpen && EnterCatalogSearchCharacter(character))
        {
            return true;
        }
        if (IsOpen && ScreenId == "mods" && installedSearchEditing)
        {
            if (character == '\b')
            {
                installedSearchEditor.Command(UiEditCommand.Backspace);
            }
            else if (!char.IsControl(character) && modSearch.Length - installedSearchEditor.SelectionLength < 100)
            {
                installedSearchEditor.Insert(character.ToString());
            }
            return true;
        }
        if (!IsOpen || ScreenId != "mods-search")
        {
            return false;
        }
        if (character == '\b')
        {
            int[] characters = System.Globalization.StringInfo.ParseCombiningCharacters(modSearch);
            SetInstalledSearch(characters.Length == 0 ? "" : modSearch[..characters[^1]]);
        }
        else if (!char.IsControl(character) && modSearch.Length < 100)
        {
            SetInstalledSearch(modSearch + character);
        }
        return true;
    }

    private IReadOnlyList<string> ModDetails()
    {
        return SelectedInstalledRow switch
        {
            { View: { } view } => ModDetails(view),
            { } group => [group.Name, InstalledRowStatus(group)],
            _ => [SystemText("ui.moddetails.details.select.a.mod.to.view.details", "Select a mod to view details.")]
        };
    }

    private IReadOnlyList<string> ModDetails(ModPackageView view)
    {
        if (IsMemoriaSettingsPackage(view.Package))
        {
            return [view.Package.Name, InstalledGroupSummary(view)];
        }
        List<string> details = [];
        details.Add(view.Package.Name);
        RemoteModEntry? entry = InstalledCatalogEntry(view.Package);
        string description = InstalledDescription(view.Package, entry);
        if (description.Length > 0)
        {
            details.Add(description);
        }
        string? author = entry?.Author is { Length: > 0 } catalogAuthor ? catalogAuthor : view.Package.JunctionMetadata?.Author;
        if (!string.IsNullOrWhiteSpace(author))
        {
            details.Add(author);
        }
        details.Add(ModCatalogSource.FormatLabel(view.Package.Format));
        if (view.NeedsAttention || view.PresentationKind != ModPackagePresentationKind.Basic || view.Package.RequestedEnabled != (view.CommittedStatus == ModEffectiveStatus.Active))
        {
            details.Add(FormatSystemText("ui.moddetails.details.in.use.template", "In use: {0}", ModStatusText(view)));
        }
        if (OwnedCatalogEntry(view.Package) is { } owned && ManagedMod(owned) is { } managed)
        {
            if (managed.Pending)
            {
                details.Add(ManagedPendingStatus(managed));
            }
            if (managed.LastChangeError is { } failure)
            {
                details.Add(failure);
            }
        }
        if (view.Package.IsBundled && view.Package.Id.Equals(GameplayTuningPolicy.ExtendedRosterPackageId, StringComparison.OrdinalIgnoreCase))
        {
            details.Add(SystemText("mods.extended-roster.description", "Adds Laguna, Kiros, Ward, Edea and Seifer to Switch Member when party changes are available."));
        }
        if (PackageLockReason(view.Package.Id) is { } lockReason)
        {
            details.Add(lockReason);
        }
        if (view.Package.JunctionMetadata?.Behaviors.Contains(JunctionBehavior.InstantManualSkip) == true)
        {
            details.Add(SystemText("ui.moddetails.details.instant.manual.skip.is.built.into.the.engine", "Instant manual skip is built into the engine and is always enabled."));
        }
        if (ModProblemText(view) is { Length: > 0 } problem)
        {
            details.Add(problem);
        }
        if (view.CompatibilityAcquisition is { Length: > 0 } progress)
        {
            details.Add(progress);
        }
        return details;
    }

    private bool ExecuteModAction(MenuAction action)
    {
        if (ExecuteModSettingsAction(action))
        {
            return true;
        }
        if (!action.Kind.StartsWith("mod-", StringComparison.Ordinal))
        {
            return false;
        }
        switch (action.Kind)
        {
            case "mod-catalog-letter":
                foreach (char letter in action.Value)
                {
                    EnterCatalogSearchCharacter(letter);
                }
                return true;
            case "mod-catalog-alphabet":
                return ChangeModSearchAlphabet(1);
            case "mod-catalog-delete":
                EnterCatalogSearchCharacter('\b');
                return true;
            case "mod-catalog-clear-search":
                ChangeCatalogSearch("");
                return true;
            case "mod-diagnostics-open":
                OpenModDiagnosticDetails(action.SubjectId);
                return true;
            case "mod-installed-tab":
                return true;
            case "mod-search-letter":
                foreach (char letter in action.Value)
                {
                    EnterModSearchCharacter(letter);
                }
                return true;
            case "mod-search-delete":
                EnterModSearchCharacter('\b');
                return true;
            case "mod-search-clear":
                SetInstalledSearch("");
                return true;
            case "mod-clear":
                modSearch = "";
                installedIncompatibleExpanded = null;
                modFilter = 0;
                modFormat = 0;
                RestoreModSelection();
                return true;
            case "mod-filter":
                modFilter = (modFilter + 1) % ModFilters.Length;
                RestoreModSelection(true);
                return true;
            case "mod-format":
                modFormat = (modFormat + 1) % (ModFormats.Length + 1);
                RestoreModSelection(true);
                return true;
            case "mod-workshop-project":
                Back();
                OpenModWorkshop(action.Value, action.SubjectId);
                return true;
            case "mod-delete-request":
                if (InstalledActionView is { } localView && localView.Package.Id == action.SubjectId)
                {
                    Back();
                    ConfirmLocalModDeletion(localView.Package);
                }
                return true;
            case "mod-compare-installed":
                if (InstalledActionView is { } installed && installed.Package.Id == action.SubjectId && InstalledCatalogEntry(installed.Package) is { } first)
                {
                    Back();
                    StartCatalogCardComparison(first);
                }
                return true;
            case "mod-preview-installed":
                if (InstalledActionView is { } preview && preview.Package.Id == action.SubjectId && HasInstalledModPreview(preview.Package))
                {
                    Back();
                    OpenModPreview(null, preview.Package);
                }
                return true;
            case "mod-open-card":
                SelectMod(action.SubjectId);
                OpenInstalledCard();
                return true;
        }
        if (IsFixtureContext)
        {
            SetSystemMessage(() => SystemText("ui.executemodaction.message.preview.fixture.live.mod.changes.are.unavailable", "Preview / Fixture: live mod changes are unavailable."));
            return true;
        }
        if (action.Kind == "mod-installed-transfer")
        {
            if (ScreenId == InstalledActionsScreen && modLibrary is not null && InstalledActionView is { } view && view.Package.Id == action.SubjectId
                && OwnedCatalogEntry(view.Package) is { } entry && InstalledTransferActions(view.Package, entry).FirstOrDefault(candidate => candidate.Id == action.Value && candidate.Enabled) is { } transfer)
            {
                Back();
                transfer.Execute();
            }
            return true;
        }
        if (action.Kind is "mod-package-install" or "mod-package-replace" or "mod-package-uninstall")
        {
            if (modLibrary is not null && InstalledActionView is { } view && view.Package.Id == action.SubjectId && OwnedCatalogEntry(view.Package) is { } entry)
            {
                if (action.Kind == "mod-package-install" && EntryJob(entry) is { CanInstall: true } job)
                {
                    Back();
                    ConfirmCheckedInstall(job);
                }
                else if (action.Kind == "mod-package-replace" && EntryJob(entry) is null && ReplacementFor(entry) is { } replacement && replacement.ToString() == action.Value)
                {
                    modLibrary.QueueReplacementAndInstall(entry, replacement);
                }
                else if (action.Kind == "mod-package-uninstall" && ManagedMod(entry) is { CanUninstall: true, Pending: false })
                {
                    Back();
                    ConfirmManagedUninstall(entry);
                }
            }
            return true;
        }
        if (action.Kind == "mod-delete-local" && ScreenId == InstalledDeleteScreen)
        {
            Back();
            if (localModDeletion is null && modService is { } current &&
                current.InstalledPackages.FirstOrDefault(package => package.Id == action.SubjectId && package.RootDirectory == action.Value) is { } target &&
                OwnedCatalogReceipt(target) is null && current.CanDeleteLocalPackage(target))
            {
                localModDeletion = Task.Run(() => current.DeleteLocalPackage(target));
            }
            return true;
        }
        IModService service = modService ?? throw new InvalidOperationException("The mod service is not connected.");
        ModOperationResult result;
        switch (action.Kind)
        {
            case "mod-auto":
                result = service.SetAutoEnableNewMods(!service.View.AutoEnableNewMods);
                break;
            case "mod-toggle":
                selectedModId = action.SubjectId;
                ModPackageView? view = InstalledPackageViews.FirstOrDefault(view => view.Package.Id.Equals(action.SubjectId, StringComparison.OrdinalIgnoreCase));
                if (view is null || !CanToggleInstalled(view))
                {
                    SetSystemMessage(() => (view is null ? null : PackageLockReason(view.Package.Id) ?? ModProblemText(view)) ?? SystemText("ui.executemodaction.message.this.package.is.unavailable.or.incompatible.with.the", "This package is unavailable or incompatible with the current edition."));
                    _view = null;
                    return true;
                }
                bool enabled = action.Value is "1" or "0" ? action.Value == "1" : !view.Package.RequestedEnabled;
                result = service.SetEnabled(view.Package.Id, enabled);
                break;
            case "mod-refresh":
                if (service.View.Outcome != ModUpdateOutcome.Updating)
                {
                    service.Refresh();
                }
                result = ModOperationResult.Completed;
                break;
            default:
                throw new NotSupportedException($"Unknown mod action {action.Kind}.");
        }
        SetSystemMessage(() => result.Success ? "" : result.Error ?? SystemText("ui.executemodaction.message.the.change.could.not.be.saved", "The change could not be saved."));
        RestoreModSelection();
        return true;
    }
}
