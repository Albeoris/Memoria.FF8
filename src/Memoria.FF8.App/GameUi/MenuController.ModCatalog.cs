using Memoria.FF8.Mods;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private IModLibraryService? modLibrary;
    private ModLibrarySnapshot? modLibrarySnapshot;
    private string catalogSearch = "";
    private bool catalogSearchEditing;
    private int catalogAlphabet;
    private readonly UiMultilineEditor catalogSearchEditor = new() { Id = "library-search" };

    internal void ConnectCatalogClipboard(Func<string> paste, Action<string> copy)
    {
        catalogSearchEditor.ReadClipboard = () =>
        {
            int available = 100 - catalogSearchEditor.Text.Length + catalogSearchEditor.SelectionLength;
            return string.Concat(paste().Where(character => !char.IsControl(character)).Take(available));
        };
        catalogSearchEditor.WriteClipboard = copy;
    }

    internal void EditCatalogSearch(UiEditCommand command, bool extend)
    {
        if (catalogSearchEditing && ScreenId == "mods-catalog")
        {
            catalogSearchEditor.Command(command, extend);
        }
        else if (command == UiEditCommand.Backspace && IsCatalogSearchEditing)
        {
            EnterCatalogSearchCharacter('\b');
        }
    }
    private UiScrollPanel? catalogDetailsScroll;
    private float catalogDetailsOffset;
    private bool libraryDetailsForDownload;
    private UiScrollPanel? catalogInspectorScroll;
    private float catalogInspectorOffset;
    private string catalogCategory = "All categories";
    private int catalogFilter;
    private int catalogSort;
    private string? selectedCatalogId;
    private RemoteModEntry? retainedCatalogEntry;
    private Guid? selectedDownloadId;
    private int selectedDownloadOrdinal;
    private bool catalogInspectorOpen;
    private bool catalogNarrow;
    private static readonly string[] CatalogFilters = ["All mods", "Check required", "Installed", "Downloads", "Needs attention", "Official mods"];
    private static string CatalogIdentity(RemoteModEntry entry) => entry.SourceId + ":" + entry.Id;

    private ModCatalogScope modScope = new(ModCatalogGame.Ff8, null);
    private Func<ModCatalogGame>? readModGame;

    internal void ConnectModLibrary(IModLibraryService service, Func<ModCatalogGame>? currentGame = null)
    {
        modLibrary = service;
        readModGame = currentGame;
        UpdateLibraryScope(service.View);
        ScreenOpened -= RefreshCatalogOnOpen;
        ScreenOpened += RefreshCatalogOnOpen;
        foreach (string id in new[] { "mods-catalog", "mods-downloads" })
        {
            Register(new MenuScreenDefinition
            {
                Id = id,
                Title = id == "mods-catalog" ? "Mods · Catalog" : "Mods · Downloads",
                Help = "Select a mod to read its card and choose an action.",
                GalleryEligible = true,
                Entries = _ => LibraryEntries(),
                Details = _ => LibraryDetails(),
                BuildContent = (_, panel) => panel.Children.Add(new ModCatalogElement(this))
            });
        }
        Register(new MenuScreenDefinition
        {
            Id = "mods-catalog-search", Title = "Mods · Search catalog", Columns = 8,
            Help = "Enter a search with the controller. Choose Done to return to the catalog.",
            Entries = _ => CatalogSearchEntries(),
            Details = _ => [catalogSearch + "│"],
            BuildContent = (c, panel) => panel.Children.Add(c.BuildModCharacterPage(c.catalogSearch + "│", "mod-search-characters"))
        });
        Register(new MenuScreenDefinition
        {
            Id = "mods-library-details", Title = "Mods · Details", Help = "Full package and download details.",
            Entries = _ => [],
            BuildContent = (_, panel) => panel.Children.Add(new CatalogDetailsElement(this))
        });
        RegisterCatalogWorkspaceScreens();
        RegisterModPreviewScreen();
        _view = null;
    }

    private void RefreshCatalogOnOpen(string screen)
    {
        if (modScope.Game != CurrentModGame())
        {
            RefreshLibraryView();
        }
        if (pendingCatalogComparison is { } pending && screen != pending.Screen)
        {
            CancelPendingCatalogComparison();
        }
        if (!IsFixtureContext && screen == "mods-catalog" && modLibrary is { } service && !service.View.Catalog.IsRefreshing && (service.View.Catalog.IsStale || service.View.Catalog.FetchedAt is null))
        {
            service.RefreshCatalog();
        }
    }

    private bool IsLibraryScreen => ScreenId is "mods-catalog" or "mods-downloads";
    private bool IsDownloads => ScreenId == "mods-downloads";
    private IEnumerable<ModLibraryJob> OrdinaryJobs => (modLibrarySnapshot?.Jobs ?? []).Where(job => !LanguagePackages.IsLanguage(job.Entry));
    private IEnumerable<RemoteModEntry> OrdinaryCatalogEntries => (modLibrarySnapshot?.Catalog.Entries ?? []).Where(entry => !LanguagePackages.IsLanguage(entry));
    private ModLibraryJob? SelectedDownload => OrdinaryJobs.FirstOrDefault(job => job.Id == selectedDownloadId);
    private const string CatalogIncompatibleId = "group:incompatible";
    private bool catalogIncompatibleExpanded;
    private const string CatalogMemoriaId = "package:Memoria";
    private sealed record CatalogRow(string Id, string Name, string Status, RemoteModEntry? Entry = null);
    private bool IsCatalogMemoriaSelected => selectedCatalogId == CatalogMemoriaId;
    private RemoteModEntry? SelectedCatalog => OrdinaryCatalogEntries.FirstOrDefault(entry => CatalogIdentity(entry) == selectedCatalogId) ?? (IsCatalogMemoriaSelected || retainedCatalogEntry is null || LanguagePackages.IsLanguage(retainedCatalogEntry) ? null : retainedCatalogEntry);
    private ModPackageView? AssociatedMod(RemoteModEntry entry) => OrdinaryModViews.FirstOrDefault(package => package.Package.MatchesCatalogEntry(entry));
    private ModLibraryInstallation? ManagedMod(RemoteModEntry entry) => modLibrarySnapshot?.Installations.FirstOrDefault(receipt => receipt.SourceId == entry.SourceId && receipt.Id == entry.Id);
    private bool ManagedRepairNeeded(RemoteModEntry entry) => ManagedMod(entry) is { Pending: false, Available: false, FailedInitialInstall: false };
    private bool CatalogUpdateAvailable(RemoteModEntry entry) => ReplacementFor(entry) == ModPackageReplacement.Update;
    private bool CatalogEntryListed(RemoteModEntry entry) => OrdinaryCatalogEntries.Any(item => CatalogIdentity(item) == CatalogIdentity(entry));
    private static bool SameCatalogRelease(RemoteModEntry left, RemoteModEntry right) => left.SourceId == right.SourceId && left.Id == right.Id && left.Version == right.Version
        && left.Links.SequenceEqual(right.Links) && left.Official?.Latest?.Artifact == right.Official?.Latest?.Artifact;
    private ModLibraryJob? EntryJob(RemoteModEntry entry) => OrdinaryJobs.LastOrDefault(job => SameCatalogRelease(entry, job.Entry) && !job.IsHistory);
    private ModLibraryJob? CatalogCardJob(RemoteModEntry entry) => EntryJob(entry) is { } job && !(job.Phase == "Installed" && ManagedRepairNeeded(entry)) ? job : null;
    private bool CanDownload(RemoteModEntry entry) => !entry.IsStale && entry.CompatibilityError is null && entry.Links.Count > 0
        && (entry.Official is null ? entry.SourceId == SeventhHeavenCatalog.SourceId || modLibrarySnapshot?.TargetSupported == true : modLibrarySnapshot?.OfficialSupported == true);
    private ModPackageReplacement? ReplacementFor(RemoteModEntry entry) => CanDownload(entry) && CatalogEntryListed(entry) ? ManagedMod(entry)?.ReplacementFor(entry) : null;

    private string ReplacementLabel(ModPackageReplacement replacement) => replacement is ModPackageReplacement.Update
        ? SystemText("mods.package.update", "Update")
        : SystemText("mods.package.reinstall", "Reinstall");

    private string InstallJobLabel(ModLibraryJob job) => job.VersionWarning is not null ? SystemText("mods.package.install-anyway", "Install anyway")
        : job.Replacement is { } replacement ? ReplacementLabel(replacement) : SystemText("mods.package.install", "Install");

    private string CatalogStatus(RemoteModEntry entry)
    {
        if (ManagedMod(entry) is { Pending: true } pending)
        {
            return ManagedPendingStatus(pending);
        }
        if (EntryJob(entry) is null && ManagedMod(entry) is { LastChangeError: not null })
        {
            return SystemText("mods.package.change-failed", "Package change failed");
        }
        if (entry.Official is null)
        {
            return LegacyCatalogStatus(entry);
        }
        if (EntryJob(entry) is { } job)
        {
            return LibraryJobPhase(job);
        }
        if (ManagedMod(entry) is { } local)
        {
            if (!local.Available)
            {
                return SystemText("mods.official.repair", "Repair required");
            }
            string installed = string.IsNullOrEmpty(local.Version) ? SystemText("mods.official.legacy", "Installed · Legacy copy") : FormatSystemText("mods.library.installed-version", "Installed {0}", local.Version);
            return CatalogUpdateAvailable(entry) ? installed + " · " + (entry.CompatibilityError ?? SystemText("mods.official.update", "Update available")) : installed;
        }
        return entry.CompatibilityError ?? SystemText("mods.official.new", "New · Download required");
    }

    private string ManagedPendingStatus(ModLibraryInstallation installation)
    {
        return installation.PendingRemoval ? SystemText("mods.package.waiting-to-uninstall", "Uninstall pending")
            : installation.AwaitingValidation ? SystemText("mods.package.awaiting-validation", "Awaiting validation")
            : SystemText("mods.official.waiting", "Waiting to apply");
    }

    private string LegacyCatalogStatus(RemoteModEntry entry)
    {
        ModLibraryJob? job = EntryJob(entry);
        if (ManagedRepairNeeded(entry) && job is null or { Phase: "Installed" })
        {
            return SystemText("mods.library.repair-required", "Managed installation missing · Repair required");
        }
        if (job is not null)
        {
            return LibraryJobPhase(job);
        }
        if (!CatalogEntryListed(entry))
        {
            return SystemText("mods.library.delisted", "No longer listed");
        }
        if (entry.CompatibilityError is { Length: > 0 } incompatible)
        {
            return incompatible;
        }
        if (ManagedMod(entry) is { Available: true })
        {
            return CatalogUpdateAvailable(entry) ? SystemText("mods.official.update", "Update available")
                : SystemText("mods.library.installed", "Installed");
        }
        if (AssociatedMod(entry) is not null)
        {
            return SystemText("mods.library.installed-manually", "Installed manually");
        }
        return entry.SourceId == SeventhHeavenCatalog.SourceId || modLibrarySnapshot?.TargetSupported == true ? SystemText("mods.library.check-required", "Check required") : SystemText("mods.library.unavailable", "Unavailable for this edition");
    }

    private string InteractiveDownloadHelp(RemoteModEntry entry)
    {
        (string extension, string directory) = ModCatalogSource.ManualInstallation(entry.SourceId);
        return FormatSystemText("mods.library.interactive-download", "Open the download page and copy the {0} file to {1}.", extension, directory);
    }

    private string LibraryJobPhase(ModLibraryJob job) => SystemText("mods.library.phase." + job.Phase.Replace(' ', '-').ToLowerInvariant(), job.Phase);
    private string[] CatalogCategories => ["All categories", .. OrdinaryCatalogEntries.Select(entry => entry.Category).Where(category => category.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(category => category, StringComparer.OrdinalIgnoreCase)];
    private RemoteModEntry[] FilteredCatalog()
    {
        IEnumerable<RemoteModEntry> entries = OrdinaryCatalogEntries.Select(PresentCatalogEntry).Where(entry =>
            (catalogSearch.Length == 0 || ModCatalogSource.MatchesSearch(catalogSearch, $"{entry.Name} {entry.Author} {entry.Category} {entry.Description}", entry)) &&
            (catalogCategory == "All categories" || entry.Category.Equals(catalogCategory, StringComparison.OrdinalIgnoreCase)) &&
            (catalogFilter switch { 1 => CanDownload(entry) && EntryJob(entry) is null && AssociatedMod(entry) is null && ManagedMod(entry) is null or { FailedInitialInstall: true }, 2 => AssociatedMod(entry) is not null || ManagedMod(entry) is { Available: true }, 3 => EntryJob(entry) is not null, 4 => EntryJob(entry)?.Error is not null || ManagedMod(entry)?.LastChangeError is not null, 5 => entry.Official is not null, _ => true }));
        IOrderedEnumerable<RemoteModEntry> sorted = catalogSort switch
        {
            1 => entries.OrderByDescending(entry => entry.Name, StringComparer.OrdinalIgnoreCase),
            2 => entries.OrderBy(entry => entry.Author, StringComparer.OrdinalIgnoreCase).ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase),
            3 => entries.OrderBy(entry => entry.Category, StringComparer.OrdinalIgnoreCase).ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase),
            _ => entries.OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
        };
        return sorted.ThenBy(CatalogIdentity, StringComparer.Ordinal).ToArray();
    }

    private CatalogRow[] CatalogRows()
    {
        RemoteModEntry[] filtered = FilteredCatalog();
        List<CatalogRow> rows = [];
        RemoteModEntry[] components = filtered.Where(entry => entry.Official is not null).DistinctBy(entry => entry.Official!.CatalogId).ToArray();
        if (components.Length > 0)
        {
            rows.Add(new(CatalogMemoriaId, ModRuntime.MemoriaPackageId, string.Join(" · ", CatalogComponentCounts(components))));
        }
        List<CatalogRow> incompatible = [];
        foreach (RemoteModEntry entry in filtered.Where(entry => entry.Official is null))
        {
            var row = new CatalogRow(CatalogIdentity(entry), ModCatalogSource.ListName(entry.Name, entry), CatalogStatus(entry), entry);
            if (IsCatalogIncompatible(entry) && catalogSearch.Length == 0)
            {
                incompatible.Add(row);
            }
            else
            {
                rows.Add(row);
            }
        }
        if (incompatible.Count > 0)
        {
            rows.Add(new(CatalogIncompatibleId, SystemText("mods.installed.incompatible-group", "Incompatible mods"), FormatSystemText("mods.installed.incompatible-count", "Packages: {0}", incompatible.Count)));
            if (catalogIncompatibleExpanded)
            {
                rows.AddRange(incompatible);
            }
        }
        return rows.ToArray();
    }

    private bool IsCatalogIncompatible(RemoteModEntry entry)
    {
        if (AssociatedMod(entry) is { } local)
        {
            return IsInstalledIncompatible(local);
        }
        return entry.CompatibilityError is not null || entry.SourceId != SeventhHeavenCatalog.SourceId && modLibrarySnapshot is { TargetSupported: false };
    }

    private void ToggleIncompatibleCatalogGroup()
    {
        catalogIncompatibleExpanded = !catalogIncompatibleExpanded;
        catalogInspectorOpen = false;
        modFocusedControlId = "commands";
        _view = null;
    }

    private IReadOnlyList<MenuEntry> LibraryEntries() => IsDownloads
        ? OrdinaryJobs.Select(job => new MenuEntry(job.Id.ToString(), ModCatalogSource.ListName(job.Entry.Name, job.Entry), LibraryJobPhase(job))).ToArray()
        : CatalogRows().Select(row => new MenuEntry(row.Id, row.Name, row.Status)).ToArray();

    private IReadOnlyList<string> LibraryDetails()
    {
        bool downloadDetails = IsDownloads || ScreenId == "mods-library-details" && libraryDetailsForDownload;
        if (!downloadDetails && selectedCatalogId == CatalogIncompatibleId && CatalogRows().FirstOrDefault(row => row.Id == CatalogIncompatibleId) is { } group)
        {
            return [group.Name, group.Status];
        }
        if (!downloadDetails && IsCatalogMemoriaSelected)
        {
            return CatalogMemoriaDetails();
        }
        ModLibraryJob? job = downloadDetails ? SelectedDownload : SelectedCatalog is { } selected ? EntryJob(selected) : null;
        RemoteModEntry? entry = downloadDetails ? job?.Entry : job?.Entry ?? SelectedCatalog;
        if (entry is null)
        {
            return [SystemText("mods.library.select-requirements", "Select a mod to inspect its requirements.")];
        }
        entry = PresentCatalogEntry(entry);
        List<string> details =
        [
            entry.Name, entry.Author,
            FormatSystemText("mods.library.available-version", "Available version: {0}", entry.Version),
            FormatSystemText("mods.library.category", "Category: {0}", entry.Category),
            FormatSystemText("mods.library.source", "Source: {0}", ModCatalogSource.Label(entry.SourceId)),
            FormatSystemText("mods.library.origin-edition", "Upstream edition: {0}", entry.Edition),
            FormatSystemText("mods.library.language", "Language: {0}", entry.Language),
            SystemText("mods.library.engine-check", "Engine support: package check required"),
            entry.Description
        ];
        if (entry.CompatibilityError is not null)
        {
            details.Add(entry.CompatibilityError);
        }
        if (!CatalogEntryListed(entry))
        {
            details.Add(SystemText("mods.library.delisted-help", "No longer listed in the catalog. Existing local installations and jobs are preserved."));
        }
        if (job is not null)
        {
            details.Add(LibraryJobPhase(job) + " · " + DownloadProgress(job));
            details.Add(job.VersionWarning ?? "");
            details.Add(job.Details ?? "");
            details.Add(job.Error ?? "");
            if (job.CanOpenDownloadPage)
            {
                details.Add(InteractiveDownloadHelp(entry));
            }
        }
        if (AssociatedMod(entry) is { } local)
        {
            details.Add(FormatSystemText("mods.library.local-match", "Local match: {0} · {1}", local.Package.Name, ModStatusText(local)));
            details.Add("Installed version: " + (local.Package.JunctionMetadata?.Version ?? "unknown"));
            details.Add("Enabled in settings: " + (local.Package.RequestedEnabled ? "On" : "Off"));
            if (ManagedMod(entry) is null)
            {
                details.Add("Association does not authorize replacing a manual installation.");
            }
        }
        if (ManagedMod(entry) is { } receipt)
        {
            details.Add("Managed version: " + receipt.Version + (receipt.Pending ? " · " + ManagedPendingStatus(receipt) : ""));
            if (!receipt.Available && !receipt.FailedInitialInstall)
            {
                details.Add("The managed package is missing. Download and check a repair before installing.");
            }
            details.Add(receipt.Error ?? "");
            details.Add(receipt.LastChangeError ?? "");
        }
        details.Add(modLibrarySnapshot?.Error ?? "");
        details.Add(modLibrarySnapshot?.Catalog.Error ?? "");
        if (!string.IsNullOrWhiteSpace(entry.Requirements))
        {
            details.Add("Requirements: " + entry.Requirements);
        }
        if (!string.IsNullOrWhiteSpace(entry.ReleaseNotes))
        {
            details.Add("Release notes: " + entry.ReleaseNotes);
        }
        details.Add(entry.UnsupportedMetadata);
        return details.Where(line => line.Length > 0).ToArray();
    }

    private IReadOnlyList<MenuEntry> CatalogSearchEntries()
    {
        var page = NamePages[catalogAlphabet];
        return
        [
            .. page.Characters.Where(character => character != '\0' && character != ' ').Distinct().Select((letter, index) => new MenuEntry("letter-" + index, letter.ToString(), "Add to search.", Action: new("mod-catalog-letter", Value: letter.ToString()))),
            new("space", "Space", "Add a space.", Action: new("mod-catalog-letter", Value: " ")),
            new("alphabet", page.Title, "Change character page.", Action: new("mod-catalog-alphabet")),
            new("delete", "Delete", "Remove the last character.", Action: new("mod-catalog-delete")),
            new("clear", "Clear", "Clear the search.", Action: new("mod-catalog-clear-search")),
            new("done", "Done", "Return to the catalog.", Action: new("menu-back"))
        ];
    }

    private void OpenLibraryDetails()
    {
        libraryDetailsForDownload = IsDownloads;
        catalogDetailsOffset = 0;
        Push("mods-library-details");
    }

    private bool ChangeModSearchAlphabet(int direction)
    {
        if (ScreenId is not ("mods-search" or "mods-catalog-search"))
        {
            return false;
        }
        string? command = SelectedEntry?.Id;
        catalogAlphabet = (catalogAlphabet + direction + NamePages.Length) % NamePages.Length;
        int next = command is null || command.StartsWith("letter-", StringComparison.Ordinal) ? 0 : Entries.ToList().FindIndex(entry => entry.Id == command);
        _selections[ScreenId] = Math.Max(0, next);
        _view = null;
        return true;
    }

    private void BeginCatalogSearch()
    {
        CloseCatalogInspector();
        modFocusedControlId = "library-search";
        if (CurrentControlDevice == ControlDevice.Controller)
        {
            Push("mods-catalog-search");
        }
        else
        {
            catalogSearchEditor.SetText(catalogSearch);
            catalogSearchEditor.Select(catalogSearch.Length, 0);
            catalogSearchEditor.Changed = () => ChangeCatalogSearch(catalogSearchEditor.Text);
            catalogSearchEditing = true;
            _view = null;
        }
    }

    private void ChangeCatalogSearch(string search)
    {
        CancelPendingCatalogComparison();
        catalogSearch = search;
        retainedCatalogEntry = null;
        selectedCatalogId = null;
        catalogInspectorOffset = 0;
        _view = null;
    }

    private bool EnterCatalogSearchCharacter(char character)
    {
        if (!IsCatalogSearchEditing)
        {
            return false;
        }
        if (catalogSearchEditing && ScreenId == "mods-catalog")
        {
            if (character == '\b')
            {
                catalogSearchEditor.Command(UiEditCommand.Backspace);
            }
            else if (!char.IsControl(character) && catalogSearch.Length - catalogSearchEditor.SelectionLength < 100)
            {
                catalogSearchEditor.Insert(character.ToString());
            }
            return true;
        }
        if (character == '\b' && catalogSearch.Length > 0)
        {
            int[] characters = System.Globalization.StringInfo.ParseCombiningCharacters(catalogSearch);
            ChangeCatalogSearch(catalogSearch[..characters[^1]]);
        }
        else if (!char.IsControl(character) && catalogSearch.Length < 100)
        {
            ChangeCatalogSearch(catalogSearch + character);
        }
        return true;
    }

    private void RefreshLibraryView()
    {
        if (modLibrary is null)
        {
            return;
        }
        ModLibrarySnapshot shared = modLibrary.View;
        ModCatalogGame game = CurrentModGame();
        if (modLibrarySnapshot?.Revision == shared.Revision && modScope.Game == game)
        {
            return;
        }
        RemoteModEntry? diagnosticUpdate = ScreenId == ModDiagnosticDetailsScreen ? DiagnosticUpdateEntry() : null;
        UpdateLibraryScope(shared);
        RefreshPendingCatalogComparison();
        if (ScreenId == "mod-settings")
        {
            RefreshModSettingsRows();
        }
        if (IsLanguageScreen || IsLibraryScreen || IsCatalogOverlayScreen || ScreenId is "mods" or "mods-actions" or "mods-library-details"
            || ScreenId == ModDiagnosticDetailsScreen && diagnosticUpdate != DiagnosticUpdateEntry())
        {
            _view = null;
        }
    }

    private ModCatalogGame CurrentModGame()
    {
        ModCatalogGame game = readModGame?.Invoke() ?? (Ff7Settings ? ModCatalogGame.Ff7 : ModCatalogGame.Ff8);
        // The language screen links directly to the FFVII library, including its tabs and details.
        return game == ModCatalogGame.Ff8 && _history.Contains("language") && UsesModWorkspaceLayout ? ModCatalogGame.Ff7 : game;
    }

    private void UpdateLibraryScope(ModLibrarySnapshot shared)
    {
        ModCatalogGame game = CurrentModGame();
        if (modScope.Game != game)
        {
            ClearPreviewIndex();
            CancelPendingCatalogComparison();
            selectedCatalogId = null;
            retainedCatalogEntry = null;
            selectedDownloadId = null;
            selectedDownloadOrdinal = 0;
            selectedModId = null;
            modSelectedOrdinal = 0;
            installedIncompatibleExpanded = null;
            installedSearchEditing = false;
            catalogSearchEditing = false;
            catalogIncompatibleExpanded = false;
            modFilter = 0;
            modFormat = 0;
            modSearch = "";
            catalogSearch = "";
            catalogCategory = "All categories";
            catalogFilter = 0;
            catalogCompareFirst = null;
            catalogCompareSecond = null;
            _view = null;
        }
        modScope = new(game, shared.TargetProfile);
        modLibrarySnapshot = modScope.Filter(shared);
    }

    private string DownloadProgress(ModLibraryJob job)
    {
        static string Bytes(double value) => value >= 1073741824 ? $"{value / 1073741824:0.00} GiB" : $"{value / 1048576:0.0} MiB";
        if (job.Phase == "Inspecting package")
        {
            return job.ProgressFraction is { } fraction && job.InspectionProgress is { TotalBytes: > 0 } inspection
                ? $"{(int)(fraction * 100)}% · {Bytes(inspection.ProcessedBytes)} / {Bytes(inspection.TotalBytes.Value)}"
                : "…";
        }
        string progress = job.TotalBytes is > 0 ? $"{Bytes(job.ReceivedBytes)} / {Bytes(job.TotalBytes.Value)}"
            : FormatSystemText("mods.library.received-unknown", "{0} received · total unknown", Bytes(job.ReceivedBytes));
        if (job.BytesPerSecond > 0)
        {
            progress += " · " + Bytes(job.BytesPerSecond) + "/s";
            if (job.Phase == "Downloading" && job.TotalBytes is { } total && total > job.ReceivedBytes)
            {
                double remaining = (total - job.ReceivedBytes) / job.BytesPerSecond;
                string timing = remaining < 60 ? SystemText("mods.library.less-than-minute", "less than a minute remaining")
                    : FormatSystemText("mods.library.minutes-remaining", "about {0:0} min remaining", Math.Ceiling(remaining / 60));
                progress += " · " + timing;
            }
        }
        return progress;
    }
}
