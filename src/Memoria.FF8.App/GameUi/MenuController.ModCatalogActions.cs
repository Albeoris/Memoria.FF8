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
    private CatalogDownloadComparison? pendingCatalogComparison;
    private RemoteModEntry? catalogCompareFirst;
    private RemoteModEntry? catalogCompareSecond;
    private int catalogCompareIndex;
    private string? catalogOverlayFocus;
    private UiScrollPanel[] catalogOverlayScrolls = [];

    private sealed record CatalogAction(string Id, string Label, Action Execute, bool Enabled = true);
    private sealed record CatalogActionMenu(string Title, string Description, IReadOnlyList<CatalogAction> Actions);
    private sealed record CatalogDownloadComparison(string Screen, RemoteModEntry Entry, ModLibraryJob[] ExistingJobs);

    private bool IsCatalogOverlayScreen => ScreenId is CatalogActionsScreen or CatalogConfirmationScreen or CatalogFiltersScreen or CatalogCompareSelectScreen or CatalogCompareCardsScreen;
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
            BuildContent = (_, panel) => panel.Children.Add(new CatalogOverlayElement(this, catalogActionMenu))
        });
        Register(new()
        {
            Id = CatalogConfirmationScreen, Title = "Confirm package action", Help = "", Entries = _ => [],
            BuildContent = (_, panel) => panel.Children.Add(new CatalogOverlayElement(this, catalogActionMenu))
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

    private void OpenCatalogOverlay(string screen, string? focus = null)
    {
        catalogOverlayFocus = focus;
        Push(screen);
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
        var actions = new List<CatalogAction>();
        void Add(string id, string label, Action action, bool mutation = false) => actions.Add(new(id, label, () =>
        {
            Back();
            if (!mutation || !RejectCatalogMutation())
            {
                action();
            }
        }, !mutation || !IsFixtureContext));

        if (memoria)
        {
            Add("library-components", CatalogWorkspaceText("components", "Components"), OpenCatalogMemoriaComponents);
        }
        if (entry is not null)
        {
            if (job?.CanOpenDownloadPage == true)
            {
                Add("library-open-provider", SystemText("mods.library.open-download-page", "Open download page"), () => modLibrary!.OpenDownloadPage(job.Id), mutation: true);
            }
            if (job?.CanPause == true)
            {
                Add("library-pause", SystemText("mods.library.pause", "Pause"), () => modLibrary!.Pause(job.Id), mutation: true);
            }
            if (job?.CanResume == true)
            {
                Add("library-resume", SystemText("mods.library.resume", "Resume"), () => modLibrary!.Resume(job.Id), mutation: true);
            }
            if (job?.CanRetry == true)
            {
                Add("library-retry", SystemText("mods.library.retry", "Retry"), () => modLibrary!.Retry(job.Id), mutation: true);
            }
            if (job?.CanDeleteDownload == true)
            {
                Add("library-delete-download", CatalogWorkspaceText("delete-download", "Delete downloaded archive…"), () => OpenCatalogConfirmation(
                    entry.Name, "delete-download", "Delete downloaded archive…", "delete-download-description", "Remove the downloaded archive and its verification data. The installed mod stays in the game.", "delete-archive", "Delete archive", () => modLibrary!.DeleteDownload(job.Id)), mutation: true);
            }
            if (job?.CanCancel == true && !job.IsHistory)
            {
                Add("library-cancel-job", SystemText("mods.library.cancel-job", "Cancel job"), () => OpenCatalogConfirmation(
                    entry.Name, "cancel-job", "Cancel job?", "cancel-job-description", "Stop this job and discard its unfinished transfer.", "stop-job", "Cancel job", () => modLibrary!.Cancel(job.Id)), mutation: true);
            }
            if (ManagedMod(entry) is { CanUninstall: true, Pending: false, PendingRemoval: false })
            {
                Add("library-uninstall", CatalogWorkspaceText("uninstall", "Remove installed mod…"), () => ConfirmManagedUninstall(entry), mutation: true);
            }
            if (CanRequestCatalogDownload(entry, job))
            {
                Add("library-download-only", CatalogWorkspaceText("download-only", "Download without installing"), () => QueueCatalogForReview(entry), mutation: true);
                if (ReplacementFor(entry) is ModPackageReplacement.Reinstall && AssociatedMod(entry) is not null)
                {
                    Add("library-reinstall", ReplacementLabel(ModPackageReplacement.Reinstall), () => modLibrary!.QueueReplacementAndInstall(entry, ModPackageReplacement.Reinstall), mutation: true);
                }
            }
            if (CanCompareOriginal(entry, job))
            {
                Add("library-compare-original", CatalogWorkspaceText("compare-original", "Compare with original"), () => CompareCatalogWithOriginal(entry, job));
            }
            if (CanCompareCatalogCards(entry))
            {
                Add("library-compare-two", CatalogWorkspaceText("compare-two", "Compare two mods…"), () => StartCatalogCardComparison(entry));
            }
            if (AssociatedMod(entry) is { } local)
            {
                Add("library-open-installed", SystemText("mods.library.view-installed", "View installed mod"), () => OpenInstalledCatalogMod(local.Package.Id));
            }
        }
        if (entry is not null || memoria)
        {
            Add("library-more", SystemText("mods.library.full-details", "Full details"), OpenLibraryDetails);
        }
        if (!IsDownloads)
        {
            string label = job is not null ? SystemText("mods.library.view-download", "View download") : SystemText("mods.library.downloads", "Downloads");
            Add("library-activity", label, () =>
            {
                if (job is not null)
                {
                    selectedDownloadId = job.Id;
                }
                OpenModDestination("mods-downloads");
            });
        }
        catalogActionMenu = new(entry?.Name ?? (memoria ? ModRuntime.MemoriaPackageId : CatalogWorkspaceText("actions", "Actions")),
            entry is not null ? job is not null ? LibraryJobPhase(job) : CatalogStatus(entry) : "", actions);
        OpenCatalogOverlay(CatalogActionsScreen, actions.FirstOrDefault()?.Id);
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

    private bool CanCompareOriginal(RemoteModEntry entry, ModLibraryJob? job) => modPreviewProfile is not null
        && (job?.CanPreview == true || PreviewInstalledPackage(entry) is { } package && HasInstalledModPreview(package) || !IsFixtureContext && CanRequestCatalogDownload(entry, job));

    private void CompareCatalogWithOriginal(RemoteModEntry entry, ModLibraryJob? job)
    {
        if (modPreviewProfile is null)
        {
            return;
        }
        if (job?.CanPreview == true || PreviewInstalledPackage(entry) is { } package && HasInstalledModPreview(package))
        {
            OpenModPreview(job?.CanPreview == true ? job.Entry : entry);
        }
        else if (!IsFixtureContext && CanRequestCatalogDownload(entry, job))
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
            CancelPendingCatalogComparison();
            OpenModPreview(job.Entry);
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
        OpenModDestination("mods");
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
            : catalog.Error ?? (catalog.FetchedAt is null ? SystemText("mods.library.catalog-not-loaded", "Catalog not loaded · Refresh")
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
        if (input == MenuInput.ReverseTab)
        {
            UiElement[] controls = FocusableDescendants(view.Root).Where(element => element.Visible && element.Enabled && !element.Bounds.IsEmpty).ToArray();
            if (controls.Length > 0)
            {
                int index = Array.IndexOf(controls, view.FocusedElement);
                view.Focus(controls[(index + controls.Length - 1) % controls.Length]);
            }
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
