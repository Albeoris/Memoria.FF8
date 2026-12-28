using Memoria.FF8.Mods;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private const string CatalogActionsScreen = "mods-library-actions";
    private const string CatalogConfirmationScreen = "mods-library-confirm";
    private const string CatalogFiltersScreen = "mods-library-filters";
    private const string CatalogCompareSelectScreen = "mods-compare-select";
    private const string CatalogCompareCardsScreen = "mods-compare-cards";
    private const string CatalogChoiceListId = "library-overlay-options";

    private CatalogActionMenu? catalogActionMenu;
    private Func<CatalogActionMenu>? buildCatalogActions;
    private CatalogDownloadComparison? pendingCatalogComparison;
    private RemoteModEntry? catalogCompareFirst;
    private RemoteModEntry? catalogCompareSecond;
    private int catalogCompareIndex;
    private string? catalogOverlayFocus;
    private UiScrollPanel[] catalogOverlayScrolls = [];

    private sealed record CatalogAction(string Id, string Label, Action Execute, bool Enabled = true);
    private sealed record CatalogActionMenu(string Title, string Description, IReadOnlyList<CatalogAction> Actions);
    private sealed record CatalogDownloadComparison(string Screen, RemoteModEntry Entry, ModLibraryJob[] ExistingJobs);

    private bool IsCatalogOverlayScreen => IsInstalledCommandOverlay || ScreenId is CatalogActionsScreen or CatalogConfirmationScreen or CatalogFiltersScreen or CatalogCompareSelectScreen or CatalogCompareCardsScreen;
    private string CatalogWorkspaceText(string id, string fallback) => SystemText("mods.catalog-workspace." + id, fallback);
    private string FormatCatalogWorkspaceText(string id, string fallback, params object[] arguments) => FormatSystemText("mods.catalog-workspace." + id, fallback, arguments);

    private bool RejectCatalogMutation()
    {
        if (!IsFixtureContext)
        {
            return false;
        }
        SetSystemMessage(() => SystemText("ui.executemodaction.message.preview.fixture.live.mod.changes.are.unavailable", "Preview / Fixture: live mod changes are unavailable."));
        return true;
    }

    private void MutateCatalog(Action action)
    {
        if (!RejectCatalogMutation())
        {
            action();
        }
    }

    private void RegisterCatalogWorkspaceScreens()
    {
        Register(new()
        {
            Id = CatalogActionsScreen, Title = "Mod actions", Help = "", Entries = _ => [],
            BuildContent = (_, panel) => panel.Children.Add(new CatalogOverlayElement(this, buildCatalogActions?.Invoke() ?? catalogActionMenu))
        });
        Register(new()
        {
            Id = CatalogConfirmationScreen, Title = "Confirm package action", Help = "", Entries = _ => [],
            BuildContent = (_, panel) => panel.Children.Add(new CatalogOverlayElement(this, catalogActionMenu, showBack: false))
        });
        Register(new()
        {
            Id = CatalogFiltersScreen, Title = "Catalog filters", Help = "", Entries = _ => [],
            BuildContent = (_, panel) => panel.Children.Add(new CatalogOverlayElement(this, CatalogFilterMenu(), filters: true))
        });
        Register(new()
        {
            Id = CatalogCompareSelectScreen, Title = "Choose a mod to compare", Help = "", Entries = _ => [],
            BuildContent = (_, panel) => panel.Children.Add(new CatalogCompareSelectElement(this))
        });
        Register(new()
        {
            Id = CatalogCompareCardsScreen, Title = "Compare mods", Help = "", Entries = _ => [],
            BuildContent = (_, panel) => panel.Children.Add(new CatalogCompareCardsElement(this))
        });
    }

    internal bool TryBeginCatalogSearch()
    {
        if (!IsOpen || ScreenId != "mods-catalog")
        {
            return false;
        }
        if (!catalogSearchEditing)
        {
            BeginCatalogSearch();
        }
        return true;
    }

    private void CloseCatalogInspector()
    {
        CancelPendingCatalogComparison();
        catalogInspectorOpen = false;
        modFocusedControlId = "commands";
        _view = null;
    }

    private void OpenCatalogOverlay(string screen, string? focus = null, Func<CatalogActionMenu>? buildActions = null)
    {
        if (screen == CatalogActionsScreen)
        {
            buildCatalogActions = buildActions;
        }
        catalogOverlayFocus = focus;
        Push(screen);
    }

    private CatalogAction CatalogPrimaryAction(RemoteModEntry? entry, ModLibraryJob? job, bool memoria, bool downloads)
    {
        string Caption(string id, string fallback) => SystemText("mods.library." + id, fallback);
        CatalogAction Action(string id, string label, Action click, bool enabled = true) => new(id, label, click, enabled);
        CatalogAction Mutation(string id, string label, Action click) => Action(id, label, () => MutateCatalog(click), !IsFixtureContext);
        if (memoria)
        {
            return Action("library-components", CatalogWorkspaceText("components", "Components"), OpenCatalogMemoriaComponents);
        }
        if (job is { IsHistory: false })
        {
            if (job.CanInstall)
            {
                return Mutation("library-install", InstallJobLabel(job), () => ConfirmCheckedInstall(job));
            }
            if (job.CanOpenDownloadPage)
            {
                return Mutation("library-open-provider", Caption("open-download-page", "Open download page"), () => modLibrary!.OpenDownloadPage(job.Id));
            }
            if (job.CanRetry)
            {
                return Mutation("library-retry", Caption("retry", "Retry"), () => modLibrary!.Retry(job.Id));
            }
            if (job.CanResume)
            {
                return Mutation("library-resume", Caption("resume", "Resume"), () => modLibrary!.Resume(job.Id));
            }
            if (job.CanPause)
            {
                return Mutation("library-pause", Caption("pause", "Pause"), () => modLibrary!.Pause(job.Id));
            }
            return Action("library-phase", LibraryJobPhase(job), OpenLibraryDetails, false);
        }
        if (entry is not null)
        {
            if (ManagedMod(entry) is { Pending: true })
            {
                return Action("library-pending", Caption("view-pending", "View pending change"), OpenLibraryDetails);
            }
            if (CanRequestCatalogDownload(entry, null) && (ManagedRepairNeeded(entry) || ManagedMod(entry) is { Version.Length: 0 }))
            {
                return Mutation("library-repair", Caption("repair", "Download & check repair"), () => QueueCatalogForReview(entry));
            }
            if (ReplacementFor(entry) is ModPackageReplacement.Update)
            {
                return Mutation("library-update", ReplacementLabel(ModPackageReplacement.Update), () => modLibrary!.QueueReplacementAndInstall(entry, ModPackageReplacement.Update));
            }
            if (AssociatedMod(entry) is { } local)
            {
                if (CanToggleInstalled(local))
                {
                    string label = local.Package.RequestedEnabled ? CatalogWorkspaceText("disable", "Disable") : CatalogWorkspaceText("enable", "Enable");
                    return Mutation("library-toggle", label, () => ExecuteModAction(new("mod-toggle", local.Package.Id)));
                }
                return Action("library-open-installed", Caption("view-installed", "View installed mod"), () => OpenInstalledCatalogMod(local.Package.Id));
            }
            if (ReplacementFor(entry) is ModPackageReplacement.Reinstall)
            {
                return Mutation("library-reinstall", ReplacementLabel(ModPackageReplacement.Reinstall), () => modLibrary!.QueueReplacementAndInstall(entry, ModPackageReplacement.Reinstall));
            }
            if (ManagedMod(entry) is { FailedInitialInstall: false } || downloads)
            {
                return Action("library-more", Caption("full-details", "Full details"), OpenLibraryDetails);
            }
            if (CanRequestCatalogDownload(entry, null))
            {
                return Mutation("library-install", SystemText("mods.package.install", "Install"), () => modLibrary!.DownloadAndInstall(entry));
            }
            return Action("library-more", Caption("full-details", "Full details"), OpenLibraryDetails);
        }
        return Action("library-more", Caption("full-details", "Full details"), OpenLibraryDetails, false);
    }

    private void OpenCatalogActions()
    {
        if (!IsLibraryScreen)
        {
            return;
        }
        BuildView();
        if (IsDownloads)
        {
            ModLibraryJob? job = SelectedDownload;
            OpenCatalogActions(job?.Entry, job, false);
        }
        else
        {
            CatalogRow? row = CatalogRows().FirstOrDefault(candidate => candidate.Id == selectedCatalogId);
            RemoteModEntry? entry = row?.Entry ?? RetainedUnlistedCatalogEntry;
            OpenCatalogActions(entry, entry is null ? null : CatalogCardJob(entry), row?.Id == CatalogMemoriaId);
        }
    }

    private void OpenCatalogActions(RemoteModEntry? entry, ModLibraryJob? job, bool memoria)
    {
        if (entry is null && !memoria)
        {
            return;
        }
        bool downloads = IsDownloads;
        OpenCatalogOverlay(CatalogActionsScreen, buildActions: () =>
        {
            ModLibraryJob? currentJob = downloads ? OrdinaryJobs.FirstOrDefault(candidate => candidate.Id == job?.Id) : entry is null ? null : CatalogCardJob(entry);
            return CatalogActions(entry, currentJob, memoria, downloads);
        });
    }

    private CatalogActionMenu CatalogActions(RemoteModEntry? entry, ModLibraryJob? job, bool memoria, bool downloads)
    {
        var actions = new List<CatalogAction>();
        CatalogAction primary = CatalogPrimaryAction(entry, job, memoria, downloads);
        if (primary.Id != "library-phase")
        {
            actions.Add(primary with { Execute = () =>
            {
                Back();
                primary.Execute();
            } });
        }
        void Add(string id, string label, Action action, bool mutation = false) => AddWhenMissing(new(id, label, () =>
        {
            Back();
            if (!mutation || !RejectCatalogMutation())
            {
                action();
            }
        }, !mutation || !IsFixtureContext));

        void AddWhenMissing(CatalogAction action)
        {
            if (actions.All(existing => existing.Id != action.Id))
            {
                actions.Add(action);
            }
        }

        if (entry is not null)
        {
            AddCatalogTransferActions(entry, job, Add);
            if (ManagedMod(entry) is { CanUninstall: true, Pending: false, PendingRemoval: false })
            {
                Add("library-uninstall", CatalogWorkspaceText("uninstall", "Remove installed mod…"), () => ConfirmManagedUninstall(entry), mutation: true);
            }
            if (CanRequestCatalogDownload(entry, job) && primary.Id != "library-repair")
            {
                Add("library-download-only", CatalogWorkspaceText("download-only", "Download without installing"), () => QueueCatalogForReview(entry), mutation: true);
                if (ReplacementFor(entry) is ModPackageReplacement.Reinstall && AssociatedMod(entry) is not null)
                {
                    Add("library-reinstall", ReplacementLabel(ModPackageReplacement.Reinstall), () => modLibrary!.QueueReplacementAndInstall(entry, ModPackageReplacement.Reinstall), mutation: true);
                }
            }
            if (HasModPreview(entry))
            {
                Add("library-compare-original", CatalogWorkspaceText("compare-original", "Compare with original"), () => CompareCatalogWithOriginal(entry, job));
            }
            else if (CanAcquireForComparison(entry, job))
            {
                Add("library-download-compare", CatalogWorkspaceText("download-and-compare", "Download and compare"), () => CompareCatalogWithOriginal(entry, job));
            }
            if (CanCompareCatalogCards(entry))
            {
                Add("library-compare-two", CatalogWorkspaceText("compare-two", "Compare two mods…"), () => StartCatalogCardComparison(entry));
            }
            if (AssociatedMod(entry) is { } local)
            {
                if (CanToggleInstalled(local))
                {
                    string label = local.Package.RequestedEnabled ? CatalogWorkspaceText("disable", "Disable") : CatalogWorkspaceText("enable", "Enable");
                    Add("library-toggle", label, () => ExecuteModAction(new("mod-toggle", local.Package.Id)), mutation: true);
                }
                if (ReadOrdinaryModSettings(local.Package.Id).Length > 0)
                {
                    Add("library-settings", SystemText("mods.settings.title", "Settings"), () => ExecuteModSettingsAction(new("mod-settings-open", local.Package.Id)));
                }
                if (ManagedMod(entry) is null && OwnedCatalogReceipt(local.Package) is null && modService?.CanDeleteLocalPackage(local.Package) == true)
                {
                    Add("library-delete-local", SystemText("mods.package.confirm-delete", "Delete local mod"), () => ConfirmLocalModDeletion(local.Package), mutation: true);
                }
            }
        }
        if (entry is not null && primary.Id != "library-pending")
        {
            Add("library-more", SystemText("mods.library.full-details", "Full details"), OpenLibraryDetails);
        }
        return new(entry?.Name ?? (memoria ? ModRuntime.MemoriaPackageId : CatalogWorkspaceText("actions", "Actions")),
            entry is not null ? job is not null ? LibraryJobPhase(job) : CatalogStatus(entry) : "", actions);
    }

    private void AddCatalogTransferActions(RemoteModEntry entry, ModLibraryJob? job, Action<string, string, Action, bool> add)
    {
        if (job?.CanOpenDownloadPage == true)
        {
            add("library-open-provider", SystemText("mods.library.open-download-page", "Open download page"), () => modLibrary!.OpenDownloadPage(job.Id), true);
        }
        if (job?.CanPause == true)
        {
            add("library-pause", SystemText("mods.library.pause", "Pause"), () => modLibrary!.Pause(job.Id), true);
        }
        if (job?.CanResume == true)
        {
            add("library-resume", SystemText("mods.library.resume", "Resume"), () => modLibrary!.Resume(job.Id), true);
        }
        if (job?.CanRetry == true)
        {
            add("library-retry", SystemText("mods.library.retry", "Retry"), () => modLibrary!.Retry(job.Id), true);
        }
        ModLibraryJob? archive = job is { CanDeleteDownload: true } ? job
            : OrdinaryJobs.LastOrDefault(candidate => candidate.IsHistory && candidate.CanDeleteDownload && SameCatalogRelease(entry, candidate.Entry));
        if (archive is not null)
        {
            add("library-delete-download", CatalogWorkspaceText("delete-download", "Delete downloaded archive…"), () => OpenCatalogConfirmation(
                entry.Name, "delete-download", "Delete downloaded archive…", "delete-download-description", "Remove the downloaded archive and its verification data. The installed mod stays in the game.", "delete-archive", "Delete archive", () => modLibrary!.DeleteDownload(archive.Id)), true);
        }
        if (job?.CanCancel == true && !job.IsHistory)
        {
            add("library-cancel-job", SystemText("mods.library.cancel-job", "Cancel job"), () => OpenCatalogConfirmation(
                entry.Name, "cancel-job", "Cancel job?", "cancel-job-description", "Stop this job and discard its unfinished transfer.", "stop-job", "Cancel job", () => modLibrary!.Cancel(job.Id)), true);
        }
    }

    private void ConfirmManagedUninstall(RemoteModEntry entry)
    {
        if (RejectCatalogMutation())
        {
            return;
        }
        OpenCatalogConfirmation(entry.Name, "uninstall", "Remove installed mod…", "uninstall-description",
            "Schedule removal of this package from the game.", "remove-mod", "Remove mod", () => modLibrary!.Uninstall(entry));
    }

    private void ConfirmCheckedInstall(ModLibraryJob job)
    {
        if (RejectCatalogMutation())
        {
            return;
        }
        if (job.VersionWarning is not { } warning)
        {
            modLibrary!.Install(job.Id);
            return;
        }
        catalogActionMenu = new(CatalogWorkspaceText("version-mismatch", "The package version differs"), job.Entry.Name + "\n\n" + warning,
            [new("library-back", CatalogWorkspaceText("keep", "Go back"), Back), new("library-confirm-action", InstallJobLabel(job), () =>
            {
                Back();
                modLibrary!.Install(job.Id, allowVersionMismatch: true);
            })]);
        OpenCatalogOverlay(CatalogConfirmationScreen, "library-back");
    }

    private void OpenCatalogConfirmation(string name, string titleId, string titleFallback, string detailsId, string detailsFallback, string buttonId, string buttonFallback, Action confirm)
    {
        catalogActionMenu = new(CatalogWorkspaceText(titleId, titleFallback),
            name + "\n\n" + CatalogWorkspaceText(detailsId, detailsFallback),
            [new("library-back", CatalogWorkspaceText("keep", "Go back"), Back), new("library-confirm-action", CatalogWorkspaceText(buttonId, buttonFallback), () =>
            {
                Back();
                confirm();
            })]);
        OpenCatalogOverlay(CatalogConfirmationScreen, "library-back");
    }

    private bool CanRequestCatalogDownload(RemoteModEntry entry, ModLibraryJob? job)
    {
        if (job is not null || !CatalogEntryListed(entry) || !CanDownload(entry))
        {
            return false;
        }
        return ManagedMod(entry) is not { Pending: true } && (AssociatedMod(entry) is null && ManagedMod(entry) is null or { FailedInitialInstall: true } or { Available: false } or { Version.Length: 0 }
            || ReplacementFor(entry) is not null);
    }

    private void QueueCatalogForReview(RemoteModEntry entry)
    {
        if (RejectCatalogMutation() || !CanRequestCatalogDownload(entry, CatalogCardJob(entry)))
        {
            return;
        }
        if (ReplacementFor(entry) is { } replacement)
        {
            modLibrary!.QueueReplacement(entry, replacement);
        }
        else
        {
            modLibrary!.Queue(entry);
        }
    }

    private bool CanAcquireForComparison(RemoteModEntry entry, ModLibraryJob? job) => modPreviewProfile is not null && !IsFixtureContext && PreviewInstalledPackage(entry) is null && CanRequestCatalogDownload(entry, job);

    private void CompareCatalogWithOriginal(RemoteModEntry entry, ModLibraryJob? job)
    {
        if (modPreviewProfile is null)
        {
            return;
        }
        if (HasModPreview(entry))
        {
            OpenModPreview(job?.CanPreview == true ? job.Entry : entry);
        }
        else if (CanAcquireForComparison(entry, job))
        {
            OpenCatalogConfirmation(entry.Name, "compare-original", "Compare with original", "compare-download-description",
                "Download and check this release, then open the comparison. The checked archive will be available in Downloads.", "download-and-compare", "Download and compare", () =>
                {
                    if (ScreenId != "mods-catalog" || SelectedCatalog is not { } selected || !SameCatalogRelease(selected, entry) || !CanRequestCatalogDownload(entry, CatalogCardJob(entry)))
                    {
                        return;
                    }
                    catalogInspectorOpen = true;
                    pendingCatalogComparison = new(ScreenId, entry, OrdinaryJobs.Where(item => SameCatalogRelease(item.Entry, entry)).ToArray());
                    QueueCatalogForReview(entry);
                    _view = null;
                });
        }
    }

    private void RefreshPendingCatalogComparison()
    {
        if (pendingCatalogComparison is not { } pending)
        {
            return;
        }
        if (!IsOpen || ScreenId != pending.Screen || !catalogInspectorOpen || SelectedCatalog is not { } selected || !SameCatalogRelease(selected, pending.Entry))
        {
            CancelPendingCatalogComparison();
            return;
        }
        ModLibraryJob? job = OrdinaryJobs.LastOrDefault(item => SameCatalogRelease(item.Entry, pending.Entry) && !pending.ExistingJobs.Contains(item));
        if (job?.CanPreview == true)
        {
            var index = GetPreviewIndex(job.Entry, null);
            if (index is not { IsCompleted: true })
            {
                return;
            }
            CancelPendingCatalogComparison();
            if (index.IsCompletedSuccessfully && index.Result.Tree.Branches.Count > 0)
            {
                OpenModPreview(job.Entry);
            }
            else
            {
                SetSystemMessage(() => index.Exception?.GetBaseException().Message ?? CatalogWorkspaceText("nothing-to-compare", "No previewable changes in this package."));
            }
        }
        else if (job is { CanInstall: true })
        {
            CancelPendingCatalogComparison();
            SetSystemMessage(() => CatalogWorkspaceText("nothing-to-compare", "No previewable changes in this package."));
        }
        else if (job is { Error: not null } or { CanOpenDownloadPage: true } or { IsHistory: true })
        {
            CancelPendingCatalogComparison();
        }
    }

    private void CancelPendingCatalogComparison()
    {
        pendingCatalogComparison = null;
    }

    private void OpenInstalledCatalogMod(string id)
    {
        SelectMod(id);
        if (SelectedModView is null)
        {
            modSearch = "";
            modFilter = 0;
            modFormat = 0;
            SelectMod(id);
        }
        OpenModDestination("mods");
        OpenInstalledCard();
    }

    private void OpenCatalogFilters()
    {
        OpenCatalogOverlay(CatalogFiltersScreen, "library-category");
    }

    private CatalogActionMenu CatalogFilterMenu()
    {
        string title = CatalogWorkspaceText("filters", "Filters & sort");
        return new(title, CatalogSourceStatus(), [new("library-clear", SystemText("mods.library.clear-filters", "Clear filters"), ClearCatalogFilters)]);
    }

    private void ClearCatalogFilters()
    {
        catalogSearchEditing = false;
        catalogCategory = "All categories";
        catalogFilter = 0;
        ChangeCatalogSearch("");
    }

    private string CatalogSourceState(bool compact)
    {
        if (modLibrarySnapshot?.Catalog is not { } catalog)
        {
            return "";
        }
        if (catalog.IsRefreshing)
        {
            return SystemText("mods.library.refreshing", "Refreshing…");
        }
        if (catalog.IsStale || catalog.Error is not null)
        {
            return catalog.FetchedAt is null ? CatalogWorkspaceText("source-unavailable", "Unavailable") : CatalogWorkspaceText("source-saved", "Saved");
        }
        return compact || catalog.FetchedAt is null ? "" : SystemText("mods.library.catalog-current", "Catalog up to date");
    }

    private string CatalogSourceStatus()
    {
        RemoteCatalogSnapshot? catalog = modLibrarySnapshot?.Catalog;
        string freshness = catalog is null ? "" : catalog.IsRefreshing ? SystemText("mods.library.refreshing-catalog", "Refreshing catalog…")
            : catalog.Error ?? (catalog.FetchedAt is null ? SystemText("mods.library.catalog-not-loaded", "Catalog not loaded")
            : catalog.IsStale ? SystemText("mods.library.saved-catalog", "Saved catalog") : SystemText("mods.library.catalog-current", "Catalog up to date"));
        return string.Join(" · ", new[] { modLibrarySnapshot?.TargetLabel, freshness, catalog?.FetchedAt?.ToLocalTime().ToString("g") }.Where(value => !string.IsNullOrEmpty(value)));
    }

    private bool CanCompareCatalogCards(RemoteModEntry entry) => OrdinaryCatalogEntries.Any(candidate => CatalogIdentity(candidate) != CatalogIdentity(entry));
    private RemoteModEntry[] CatalogComparisonCandidates => OrdinaryCatalogEntries.Where(entry => catalogCompareFirst is { } first && CatalogIdentity(entry) != CatalogIdentity(first))
        .Select(PresentCatalogEntry).OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(CatalogIdentity, StringComparer.Ordinal).ToArray();

    private void StartCatalogCardComparison(RemoteModEntry entry)
    {
        if (!CanCompareCatalogCards(entry))
        {
            return;
        }
        catalogCompareFirst = PresentCatalogEntry(entry);
        catalogCompareSecond = null;
        catalogCompareIndex = 0;
        OpenCatalogOverlay(CatalogCompareSelectScreen, CatalogChoiceListId);
    }

    private void CompareCatalogCards(RemoteModEntry candidate)
    {
        catalogCompareSecond = candidate;
        OpenCatalogOverlay(CatalogCompareCardsScreen, "library-card-left");
    }

    private void OpenComparedCatalogCard(RemoteModEntry entry)
    {
        Back();
        Back();
        string identity = entry.Official is not null ? CatalogMemoriaId : CatalogIdentity(entry);
        if (entry.Official is null && IsCatalogIncompatible(entry))
        {
            catalogIncompatibleExpanded = true;
        }
        if (!CatalogRows().Any(row => row.Id == identity))
        {
            ClearCatalogFilters();
        }
        selectedCatalogId = identity;
        retainedCatalogEntry = entry.Official is null ? entry : null;
        catalogInspectorOpen = true;
        catalogInspectorOffset = 0;
        modFocusedControlId = "library-primary";
        if (ScreenId != "mods-catalog")
        {
            Push("mods-catalog");
        }
        _view = null;
        if (entry.Official is { } official)
        {
            OpenOfficialComponentSettings(official);
        }
    }

    private bool NavigateCatalogOverlay(MenuInput input)
    {
        if (!IsCatalogOverlayScreen)
        {
            return false;
        }
        if (input == MenuInput.Cancel)
        {
            Back();
            return true;
        }
        UiView view = BuildView();
        if (input == MenuInput.ReverseTab || IsInstalledCommandOverlay && input is MenuInput.Up or MenuInput.Down)
        {
            UiElement[] controls = FocusableDescendants(view.Root).Where(element => element.Visible && element.Enabled && !element.Bounds.IsEmpty).ToArray();
            if (controls.Length > 0)
            {
                int index = Array.IndexOf(controls, view.FocusedElement);
                int next = input == MenuInput.ReverseTab ? (index + controls.Length - 1) % controls.Length
                    : Math.Clamp(index + (input == MenuInput.Up ? -1 : 1), 0, controls.Length - 1);
                view.Focus(controls[next]);
            }
            return true;
        }
        if (IsInstalledCommandOverlay && input is MenuInput.PageUp or MenuInput.PageDown && catalogOverlayScrolls is [UiScrollPanel scroll])
        {
            scroll.Key(input == MenuInput.PageUp ? UiKey.PageUp : UiKey.PageDown);
            return true;
        }
        if (input is MenuInput.FocusLeft or MenuInput.FocusRight && ScreenId == CatalogCompareCardsScreen)
        {
            string id = input == MenuInput.FocusLeft ? "library-card-left" : "library-card-right";
            view.Focus(catalogOverlayScrolls.FirstOrDefault(scroll => scroll.Id == id));
            return true;
        }
        UiKey? key = input switch
        {
            MenuInput.Up => UiKey.Up,
            MenuInput.Down => UiKey.Down,
            MenuInput.Left => UiKey.Left,
            MenuInput.Right => UiKey.Right,
            MenuInput.PageUp => UiKey.PageUp,
            MenuInput.PageDown => UiKey.PageDown,
            MenuInput.Confirm => UiKey.Confirm,
            MenuInput.Tab => UiKey.Tab,
            _ => null
        };
        if (key is { } current)
        {
            view.Key(current);
        }
        return true;
    }

    private bool HandleCatalogWorkspaceWheel(int x, int y, int delta)
    {
        if (!IsCatalogOverlayScreen)
        {
            return false;
        }
        UiView view = BuildView();
        var point = view.ToDesignPoint(x, y);
        if (catalogOverlayScrolls.FirstOrDefault(scroll => scroll.Bounds.Contains(point.X, point.Y)) is { } target)
        {
            target.ScrollBy(-delta / 120f * 48 * TextScale);
        }
        else if (ScreenId == CatalogCompareSelectScreen && FocusableDescendants(view.Root).FirstOrDefault(element => element.Id == CatalogChoiceListId) is { } list && list.Bounds.Contains(point.X, point.Y))
        {
            list.Key(delta > 0 ? UiKey.PageUp : UiKey.PageDown);
        }
        return true;
    }
}
