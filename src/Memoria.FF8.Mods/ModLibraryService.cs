using System.Collections.Concurrent;

namespace Memoria.FF8.Mods;

/// <summary>Serializes library commands on a worker; the owner thread reads immutable presentation state.</summary>
public sealed partial class ModLibraryService : IModLibraryService, IDisposable, IAsyncDisposable
{
    private sealed class Inspection
    {
        public Task<ModPackageInstallPlan>? Preparation;
        public volatile ModPackageInspectionProgress? Progress;
        public (bool Enable, string? ApprovedVersion)? PendingInstall;
        public ModPackageInstallPlan? Plan;
        public Task<ModPackageInstallResult>? Installation;
        public ModPackageInstallResult? Result;
        public bool Cached;
        public string? Error;
        public CancellationTokenSource? Cancellation;
    }

    private readonly RemoteModCatalogCoordinator catalog;
    private readonly ModDownloadCoordinator downloads;
    private readonly ModDownloadCoordinator? officialDownloads;
    private readonly ModPackageInstaller installer;
    private readonly IReadOnlyList<ModPackageInstaller> installers;
    private IModService boundMods;
    private IModService mods => Volatile.Read(ref boundMods);
    private readonly string targetProfile;
    private readonly string targetLabel;
    private readonly bool supported;
    private readonly string? officialCacheDirectory;
    private readonly bool officialSupported;
    private readonly HttpClient? client;
    private readonly Func<CancellationToken, Task<bool>>? applyPendingChanges;
    private DateTimeOffset nextApplyAttempt;
    private OfficialCatalogSnapshot? official;
    private RemoteCatalogSnapshot? lastJunctionCatalog;
    private RemoteCatalogSnapshot? mergedCatalog;
    private bool catalogRefreshRequested;
    private readonly HashSet<Guid> refreshedMissingArtifacts = [];
    private readonly HashSet<Guid> pendingRetries = [];
    private readonly Dictionary<Guid, (ModPackageReplacement Kind, DownloadInstallationOwner Owner)> replacements = [];
    private readonly string[] transactionMarkers;
    private string?[]? observedTransactions;
    private DateTimeOffset nextTransactionPoll;
    private DateTimeOffset nextCatalogPoll;

    private readonly Action<Uri>? openDownloadPage;
    private readonly ConcurrentQueue<Action> commands = new();
    private readonly Dictionary<Guid, Inspection> inspections = [];
    private readonly CancellationTokenSource lifetime = new();
    private readonly Task worker;
    private Task? refresh;
    private ModLibrarySnapshot view;
    private string? error;
    private string? applyError;
    private bool initialized;
    private bool downloadsAvailable;
    private bool officialDownloadsAvailable;
    private IReadOnlyList<ModLibraryInstallation> installations = Array.Empty<ModLibraryInstallation>();
    private RemoteCatalogSnapshot? reconciledCatalog;
    private IReadOnlyList<ModPackage>? reconciledPackages;
    private int disposed;

    /// <param name="applyPendingChanges">Optional owner callback that applies staged files under a resource-directory lease. New packages can be published alongside readers. Return true when installation status should be reconciled.</param>
    public ModLibraryService(string cacheDirectory, ModPackageInstaller installer, IModService mods, string targetProfile, bool targetSupported, HttpClient? client = null, string? unavailableReason = null, Action<Uri>? openDownloadPage = null, string? officialCacheDirectory = null, bool officialSupported = false, Func<CancellationToken, Task<bool>>? applyPendingChanges = null, IReadOnlyList<ModPackageInstaller>? previousInstallers = null, string? officialDownloadsDirectory = null, bool refreshCatalogOnStartup = false, string? downloadsDirectory = null)
    {
        this.installer = installer;
        installers = (previousInstallers ?? []).Prepend(installer).Distinct().ToArray();
        transactionMarkers = installers.Select(item => item.TransactionMarkerPath).ToArray();
        boundMods = mods;
        this.targetProfile = targetProfile;
        string[] targetParts = targetProfile.Split('/');
        targetLabel = string.Join(" · ", targetParts.Take(2)).Replace(" · en", " · English", StringComparison.Ordinal);
        supported = targetSupported;
        error = unavailableReason;
        this.openDownloadPage = openDownloadPage;
        bool ff9 = targetParts[0] == ModLibraryProfile.Ff9Edition;
        this.officialCacheDirectory = ff9 ? null : officialCacheDirectory;
        compatibilityDownloadDirectory = Path.Combine(cacheDirectory, "compatibility-downloads");
        this.officialSupported = !ff9 && officialSupported;
        this.client = client;
        this.applyPendingChanges = applyPendingChanges;
        catalog = new RemoteModCatalogCoordinator(Path.Combine(cacheDirectory, "catalog"), client, includeJunction: !ff9, includeSeventhHeaven: !ff9, includeFf9: ff9);
        downloads = new ModDownloadCoordinator(downloadsDirectory ?? Path.Combine(cacheDirectory, "downloads"), client);
        if (this.officialSupported && this.officialCacheDirectory is not null)
        {
            officialDownloads = new ModDownloadCoordinator(officialDownloadsDirectory ?? installer.OfficialDownloadsDirectory, client);
        }
        view = new(0, catalog.Snapshot, [], targetProfile, supported) { TargetLabel = targetLabel };
        worker = Task.Run(() => RunAsync(refreshCatalogOnStartup));
    }

    public ModLibrarySnapshot View => Volatile.Read(ref view);

    /// <summary>Keeps this profile's jobs and download coordination while the owning game replaces its resource host.</summary>
    public void RebindRuntime(IModService runtime)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        Volatile.Write(ref boundMods, runtime);
    }

    /// <summary>Pending commands and active downloads, checks or installs must finish before storage maintenance.</summary>
    public bool HasActiveWork => !commands.IsEmpty || languageAcquisition.CurrentCount == 0 || compatibilityJob is not null ||
        Jobs.Any(job => job.Phase is ModDownloadPhase.Queued or ModDownloadPhase.Resolving or ModDownloadPhase.Downloading or ModDownloadPhase.Verifying or ModDownloadPhase.WaitingToRetry) ||
        View.Jobs.Concat(View.LanguageJobs).Any(job => job.HasActivePackageWork);

    public Task<ModPreviewDocument> OpenPreviewAsync(RemoteModEntry? entry, ModPackage? installed, CancellationToken cancellationToken = default)
    {
        ModPackageInstallPlan? plan = entry is null ? null : View.Jobs.LastOrDefault(job => job.CanPreview && job.Entry.IsSameRelease(entry))?.PreviewPlan;
        if (plan is not null)
        {
            return plan.Installer.OpenPreviewAsync(plan, cancellationToken);
        }
        if (installed is not null && ModPreviewDocument.CanOpenInstalled(installed))
        {
            ModCatalogSnapshot preferences = mods.Catalog;
            return Task.Run(() => OpenInstalledPreview(installed, preferences, cancellationToken), cancellationToken);
        }
        return Task.FromException<ModPreviewDocument>(new InvalidOperationException("Download and check this release to preview it."));
    }

    private ModPreviewDocument OpenInstalledPreview(ModPackage package, ModCatalogSnapshot preferences, CancellationToken cancellationToken)
    {
        if (package.DirectBacking is not { } direct)
        {
            return ModPreviewDocument.Open(package, cancellationToken, preferences: preferences, resourceLanguage: installer.ResourceLanguage);
        }

        ModPackageReadGenerations reader = new();
        try
        {
            using (IDisposable? capture = ModDirectoryResourceLease.TryAcquireGenerationCapture(direct.ModsRoot))
            {
                if (capture is null || direct.Revision != ModPackageReadGenerations.ReadRevision(direct.ModsRoot, package.RootDirectory))
                {
                    throw new IOException("The installed mod changed or is being updated. Refresh the mod list and try again.");
                }
                cancellationToken.ThrowIfCancellationRequested();
                package = package with { BackingPath = reader.Resolve(direct.ModsRoot, package.RootDirectory) };
            }
            ModPreviewDocument document = ModPreviewDocument.Open(package, cancellationToken, preferences: preferences, resourceLanguage: installer.ResourceLanguage);
            document.Backing = reader;
            return document;
        }
        catch
        {
            reader.Dispose();
            throw;
        }
    }

    public void RefreshCatalog() => Post(() =>
    {
        catalogRefreshRequested = true;
    });

    public void Queue(RemoteModEntry entry) => Post(() => QueueCore(entry, false));

    public void QueueReplacement(RemoteModEntry entry, ModPackageReplacement replacement) => Post(() => QueueCore(entry, false, replacement));

    public void DownloadAndInstall(RemoteModEntry entry) => Post(() => QueueCore(entry, false, install: true));

    public void QueueReplacementAndInstall(RemoteModEntry entry, ModPackageReplacement replacement) => Post(() => QueueCore(entry, false, replacement, install: true));

    public void DownloadAndEnable(RemoteModEntry entry) => Post(() => QueueCore(entry, true));

    private (ModPackageInstaller Installer, ModPackageInstallResult? Status) ResolveInstallation(RemoteModEntry entry)
    {
        ModPackageInstaller owner = installer;
        ModPackageInstallResult? status = null;
        foreach (ModPackageInstaller candidate in installers)
        {
            if (candidate.GetStatus(entry) is not { } found)
            {
                continue;
            }
            if (status is not null)
            {
                throw new InvalidOperationException("More than one mod directory has managed state for this package. Resolve the duplicate installations before making changes.");
            }
            owner = candidate;
            status = found;
        }
        return (owner, status);
    }

    private static bool HasLocalPayload(ModPackage package) => Directory.Exists(package.RootDirectory) || File.Exists(package.RootDirectory);

    private void QueueCore(RemoteModEntry entry, bool enable, ModPackageReplacement? replacement = null, bool install = false)
    {
        if (entry.Official?.IsCompatibility == true)
        {
            throw new InvalidOperationException("Compatibility adapters are managed from their imported parent's settings.");
        }
        if (LanguagePackages.IsLanguage(entry))
        {
            throw new InvalidOperationException("Choose this edition in the language picker.");
        }
        bool native = entry.SourceId == OfficialModCatalog.SourceId;
        ModDownloadCoordinator queue = native && officialDownloads is not null ? officialDownloads : downloads;
        if (native && officialDownloads is not null ? !officialDownloadsAvailable : !downloadsAvailable)
        {
            throw new InvalidOperationException("Downloads are unavailable. Check the library error and download directory.");
        }
        if (entry.Official is null ? !supported && entry.SourceId is not (SeventhHeavenCatalog.SourceId or Ff9ModCatalog.SourceId) : !officialSupported)
        {
            throw new NotSupportedException("Downloads cannot be installed for this target or mod directory.");
        }
        if (installer.CompatibilityError(entry) is { } unavailable)
        {
            throw new NotSupportedException(unavailable);
        }
        if ((install || entry.Official is not null || replacement is not null) && !IsCurrentRelease(entry))
        {
            throw new InvalidOperationException("This release has changed. Review the new download in the catalog.");
        }
        (ModPackageInstaller owner, ModPackageInstallResult? status) = ResolveInstallation(entry);
        if (status?.PendingRemoval == true)
        {
            throw new InvalidOperationException("This mod is waiting to be uninstalled. Wait for removal before downloading it again.");
        }
        if (replacement is { } kind && (status is not { Installed: true, CanReplace: true, RestartRequired: false, AwaitingValidation: false } ||
            (kind == ModPackageReplacement.Update ? entry.CompareVersion(status.Version) is not > 0 : entry.CompareVersion(status.Version) != 0)))
        {
            throw new InvalidOperationException("The managed installation changed. Review the current installation before requesting a replacement.");
        }
        if (install && entry.Links.Count == 0)
        {
            throw new InvalidOperationException("No download is available for this release.");
        }
        if (install && replacement is null && status is { Installed: true } or { RestartRequired: true } or { AwaitingValidation: true })
        {
            throw new InvalidOperationException("An installation already owns this mod. Review the current installation before making changes.");
        }
        if (mods.InstalledPackages.Any(package => package.MatchesCatalogEntry(entry) && HasLocalPayload(package)))
        {
            if (status is null || mods.InstalledPackages.Any(package => package.MatchesCatalogEntry(entry) && package.Id != status.PackageId && HasLocalPayload(package)))
            {
                throw new InvalidOperationException("This mod is already installed manually. View its installed settings; automatic replacement is unavailable.");
            }
        }
        DownloadInstallationOwner? existingOwner = status is null ? null : new(owner.ModsRoot, status.InstallationId, status.Revision, status.Version);
        CatalogInstallIntent? installIntent = install ? new(targetProfile, installer.ModsRoot, existingOwner, replacement) : null;
        Guid id = queue.Enqueue(entry, native ? OfficialModCatalog.SourceId : targetProfile, enable, installIntent);
        if (install)
        {
            replacements.Remove(id);
            RequestInstallCatalogRefresh(entry);
        }
        else if (replacement is { } requested)
        {
            replacements[id] = (requested, existingOwner!);
        }
        if (inspections.TryGetValue(id, out Inspection? oldState) && oldState.Preparation is null && oldState.Installation is null &&
            (oldState.Cached || replacement is not null && (oldState.Result is not null || oldState.Error is not null) || status is not { Installed: true } and not { RestartRequired: true }))
        {
            inspections.Remove(id);
            if (oldState.Plan is { } oldPlan)
            {
                Observe(oldPlan.Installer.DiscardAsync(oldPlan));
            }
        }
        if (queue.Snapshot.FirstOrDefault(job => job.JobId == id)?.Phase is ModDownloadPhase.Paused or ModDownloadPhase.Failed or ModDownloadPhase.NeedsUserAction)
        {
            queue.Resume(id);
        }
        reconciledCatalog = null;
        error = null;
    }

    private bool IsCurrentRelease(RemoteModEntry entry)
    {
        return !entry.IsStale && CurrentCatalog().Entries.Any(candidate => !candidate.IsStale && candidate.IsSameRelease(entry));
    }

    private void RequestInstallCatalogRefresh(RemoteModEntry entry)
    {
        if (catalog.Snapshot.RequiresValidation(entry) && refresh is null)
        {
            catalogRefreshRequested = true;
        }
    }

    private void ValidateInstallRelease(RemoteModEntry entry)
    {
        if (!IsCurrentRelease(entry))
        {
            throw new InvalidOperationException("The selected release is no longer available. Review the current release in the catalog.");
        }
        if (catalog.Snapshot.RequiresValidation(entry))
        {
            throw new InvalidOperationException("The catalog could not validate the selected release. Retry after refreshing the catalog.");
        }
        if (installer.CompatibilityError(entry) is { } unavailable)
        {
            throw new NotSupportedException(unavailable);
        }
    }

    public void CancelPendingEnable(RemoteModEntry entry) => Post(() =>
    {
        ResolveInstallation(entry).Installer.CancelPendingEnable(entry);
        reconciledCatalog = null;
    });

    private IReadOnlyList<DownloadJobSnapshot> Jobs => officialDownloadsAvailable ? downloads.Snapshot.Concat(officialDownloads!.Snapshot).ToArray() : downloads.Snapshot;

    private ModDownloadCoordinator QueueForJob(Guid id) => officialDownloadsAvailable && officialDownloads!.Snapshot.Any(job => job.JobId == id) ? officialDownloads : downloads;

    public void Pause(Guid id) => Post(() => QueueForJob(id).Pause(id));
    public void Resume(Guid id) => Post(() => ResumeJob(id));

    private void ResumeJob(Guid id)
    {
        ModDownloadCoordinator queue = QueueForJob(id);
        DownloadJobSnapshot? job = queue.Snapshot.FirstOrDefault(item => item.JobId == id);
        if (job?.Entry.Official is not null && installer.CompatibilityError(job.Entry) is { } reason)
        {
            throw new NotSupportedException(reason);
        }
        if (job?.CatalogInstall is not null)
        {
            if (!IsCurrentRelease(job.Entry))
            {
                throw new InvalidOperationException("The selected release is no longer available. Review the current release in the catalog.");
            }
            RequestInstallCatalogRefresh(job.Entry);
        }
        queue.Resume(id);
    }
    public void OpenDownloadPage(Guid id) => Post(() =>
    {
        DownloadJobSnapshot? job = Jobs.FirstOrDefault(candidate => candidate.JobId == id);
        if (job?.Phase != ModDownloadPhase.NeedsUserAction || openDownloadPage is null)
        {
            return;
        }
        // Earlier mirrors were exhausted before the provider requested browser interaction.
        (Uri uri, bool _) = ModDownloadTransport.DecodeLink(job.Entry.Links[^1]);
        openDownloadPage(uri);
    });
    public void Cancel(Guid id) => Post(() =>
    {
        if (inspections.TryGetValue(id, out Inspection? state) && state.Result is { RestartRequired: true, PendingRemoval: false })
        {
            throw new InvalidOperationException("The installation is already staged. Its transaction must finish or recover before removal.");
        }
        if (state?.Installation is not null)
        {
            throw new InvalidOperationException("Installation preparation is finishing. Its transaction must finish before removal.");
        }
        if (state?.Preparation is { } preparation)
        {
            state.Cancellation?.Cancel();
            Observe(Task.Run(async () =>
            {
                try
                {
                    ModPackageInstallPlan completed = await preparation.ConfigureAwait(false);
                    await completed.Installer.DiscardAsync(completed).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
                finally
                {
                    state.Cancellation?.Dispose();
                }
            }));
            inspections.Remove(id);
        }
        if (state?.Plan is { } plan)
        {
            Observe(plan.Installer.DiscardAsync(plan, lifetime.Token));
            inspections.Remove(id);
        }
        replacements.Remove(id);
        QueueForJob(id).Cancel(id);
    });

    public void DeleteDownload(Guid id) => Cancel(id);

    public void Uninstall(RemoteModEntry entry) => Post(() =>
    {
        if (LanguagePackages.IsDependency(entry))
        {
            throw new InvalidOperationException("This package is managed by its language providers.");
        }
        if (LanguagePackages.LanguageEntry(entry) is not null && mods.InstalledPackages.Any(package => package.Status == ModEffectiveStatus.Active
            && (package.MatchesCatalogEntry(entry) || package.Descriptor?.Id is string id && id == entry.Official?.Id)))
        {
            throw new InvalidOperationException("Choose a different language edition before removing the active provider.");
        }
        if (Jobs.Where(job => job.Entry.SourceId == entry.SourceId && job.Entry.Id == entry.Id).Any(job => inspections.TryGetValue(job.JobId, out Inspection? inspection) && inspection.Installation is not null))
        {
            throw new InvalidOperationException("Installation is finishing. Wait before uninstalling this mod.");
        }
        ResolveInstallation(entry).Installer.RequestUninstall(entry);
        reconciledCatalog = null;
        error = null;
    });

    public void Retry(Guid id) => Post(() =>
    {
        if (View.Jobs.Any(job => job.Id == id && job.CanRetry) && (!inspections.TryGetValue(id, out Inspection? state) || state is { Installation: null, Result: null }))
        {
            pendingRetries.Add(id);
            catalogRefreshRequested = true;
            error = null;
        }
    });

    private bool RetryAfterRefresh(Guid id)
    {
        ModDownloadCoordinator queue = QueueForJob(id);
        DownloadJobSnapshot? job = queue.Snapshot.FirstOrDefault(item => item.JobId == id);
        if (job is null || job.Phase == ModDownloadPhase.Cancelled)
        {
            return true;
        }
        RemoteModEntry entry = job.Entry;
        if (job.CatalogInstall is not null)
        {
            ValidateInstallRelease(entry);
        }
        else if (replacements.ContainsKey(id) && !IsCurrentRelease(entry))
        {
            replacements.Remove(id);
            throw new InvalidOperationException("The selected release is no longer available. Review the current catalog release.");
        }
        if (job.CatalogInstall is null && entry.SourceId is RemoteModCatalogAdapter.SourceId or SeventhHeavenCatalog.SourceId or Ff9ModCatalog.SourceId)
        {
            entry = catalog.Snapshot.Entries.FirstOrDefault(candidate => candidate.SourceId == entry.SourceId && candidate.Id == entry.Id && !candidate.IsStale && candidate.Links.Count > 0) ?? entry;
        }
        if (entry.Official is not null && installer.CompatibilityError(entry) is { } reason)
        {
            throw new NotSupportedException(reason);
        }
        if (!queue.TryRetry(id, entry, recheckCompleted: true))
        {
            return false;
        }
        if (inspections.Remove(id, out Inspection? state) && state.Plan is { } oldPlan)
        {
            Observe(oldPlan.Installer.DiscardAsync(oldPlan));
        }
        return true;
    }

    public void Install(Guid id) => Install(id, false);

    public void Install(Guid id, bool allowVersionMismatch) => Post(() =>
    {
        try
        {
            InstallCore(id, false, allowVersionMismatch);
        }
        catch (Exception exception) when (exception is not OperationCanceledException && inspections.TryGetValue(id, out Inspection? state))
        {
            state.Error = SafeError(exception);
        }
    });

    private void InstallCore(Guid id, bool enable, bool allowVersionMismatch = false)
    {
        DownloadJobSnapshot? job = Jobs.FirstOrDefault(job => job.JobId == id && job.Phase == ModDownloadPhase.ReadyToInstall);
        if (pendingRetries.Contains(id) || job is null ||
            !inspections.TryGetValue(id, out Inspection? state) || state.Plan is null || state.Error is not null || state.Installation is not null || state.Result is not null)
        {
            return;
        }
        if (state.Plan.Entry.Official is null ? !supported && state.Plan.Entry.SourceId is not (SeventhHeavenCatalog.SourceId or Ff9ModCatalog.SourceId) : !officialSupported)
        {
            throw new InvalidOperationException("Installation is unavailable for this target or mod directory.");
        }
        StringComparison pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (mods.InstalledPackages.Any(package => package.MatchesCatalogEntry(state.Plan.Entry) && HasLocalPayload(package) && (package.Id != state.Plan.PackageId || !Path.GetFullPath(package.RootDirectory).Equals(Path.GetFullPath(state.Plan.Destination), pathComparison))))
        {
            throw new InvalidOperationException("A manual installation or another variant already owns this mod identity. No files were replaced.");
        }
        if (state.Plan.Entry.Official is not null && mods.InstalledPackages.Any(package => package.Id.Equals(state.Plan.PackageId, StringComparison.OrdinalIgnoreCase) && HasLocalPayload(package) && !Path.GetFullPath(package.RootDirectory).Equals(Path.GetFullPath(state.Plan.Destination), pathComparison)))
        {
            throw new InvalidOperationException("Another mod directory owns this component. Resolve that installation before replacing it.");
        }
        (ModPackageInstaller owner, ModPackageInstallResult? local) = ResolveInstallation(state.Plan.Entry);
        if (!ReferenceEquals(owner, state.Plan.Installer))
        {
            throw new InvalidOperationException("The installation location changed. Retry to check the download again.");
        }
        if (state.Plan.DownloadPath is { } path)
        {
            if (state.Plan.VersionWarning is not null && !allowVersionMismatch)
            {
                return;
            }
            state.PendingInstall = (enable, allowVersionMismatch ? state.Plan.Version : null);
            state.Cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            state.Preparation = owner.InspectAsync(path, state.Plan.Entry, state.Cancellation.Token, progress => state.Progress = progress);
            state.Plan = null;
            return;
        }
        if (job.CatalogInstall is { } intent)
        {
            ValidateInstallRelease(state.Plan.Entry);
            if (intent.TargetProfile != targetProfile || !intent.DestinationRoot.Equals(installer.ModsRoot, pathComparison) ||
                (intent.Owner is { } expected ? !MatchesOwner(expected, owner, local, pathComparison) : local is not null) ||
                local is { PendingRemoval: true } or { RestartRequired: true } or { AwaitingValidation: true })
            {
                throw new InvalidOperationException("The installation destination or owner changed. Review the current installation before making changes.");
            }
        }
        RemoteModEntry accepted = state.Plan.Entry with { Version = state.Plan.Version };
        bool reinstall = false;
        if (GetReplacement(job) is { } replacement)
        {
            if (!IsCurrentRelease(state.Plan.Entry) || local is not { Installed: true, CanReplace: true, PendingRemoval: false, RestartRequired: false, AwaitingValidation: false } ||
                !MatchesOwner(replacement.Owner, owner, local, pathComparison))
            {
                state.Cached = true;
                replacements.Remove(id);
                throw new InvalidOperationException("The managed installation or release changed. Request the replacement again from the catalog.");
            }
            reinstall = replacement.Kind == ModPackageReplacement.Reinstall;
            if (reinstall ? accepted.CompareVersion(local.Version) != 0 : accepted.CompareVersion(local.Version) is not > 0)
            {
                throw new InvalidOperationException("The downloaded package version does not match the requested replacement.");
            }
        }
        else if (local is { Installed: true, Version.Length: > 0 } && accepted.CompareVersion(local.Version) <= 0)
        {
            state.Cached = true;
            throw new InvalidOperationException("This version or a newer release is already installed. Review the current installation before replacing it.");
        }
        bool repair = state.Plan.Entry.Official is not null && local is ({ RestartRequired: false, Installed: false } or { Version.Length: 0 });
        string? relocateTo = null;
        if (!ReferenceEquals(owner, installer) && local is { Version.Length: > 0 } && accepted.CompareVersion(local.Version) > 0)
        {
            relocateTo = installer.ModsRoot;
        }
        IModService runtime = mods;
        bool autoEnable = runtime is ModRuntime live
            ? ModConfiguration.ReadBoolean(Path.Combine(live.PreferencesDirectory, "mods.ini"), "auto_enable_new_mods") ?? runtime.AutoEnableNewMods
            : runtime.AutoEnableNewMods;
        state.Installation = owner.RequestInstallAsync(state.Plan, enable || autoEnable, lifetime.Token, enable, repair, relocateTo, allowVersionMismatch, reinstall: reinstall, expectedRevision: local?.Installed == true ? local.Revision : null,
            expectUnowned: job.CatalogInstall is { Owner: null });
    }

    private (ModPackageReplacement Kind, DownloadInstallationOwner Owner)? GetReplacement(DownloadJobSnapshot job)
    {
        if (job.CatalogInstall is { } intent)
        {
            return intent is { Replacement: { } replacement, Owner: { } owner } ? (replacement, owner) : null;
        }
        return replacements.TryGetValue(job.JobId, out var legacy) ? legacy : null;
    }

    private static bool MatchesOwner(DownloadInstallationOwner expected, ModPackageInstaller owner, ModPackageInstallResult? current, StringComparison pathComparison)
    {
        return current is not null && expected.ModsRoot.Equals(owner.ModsRoot, pathComparison) && current.InstallationId == expected.InstallationId &&
            current.Revision == expected.Revision && current.Version == expected.Version;
    }

    private async Task RefreshAsync(bool includeJunction, bool force)
    {
        Task junction = includeJunction ? catalog.RefreshAsync(lifetime.Token) : Task.CompletedTask;
        if (officialCacheDirectory is not null)
        {
            await Task.WhenAll(RefreshOfficialAsync(force), RefreshLanguageIndexAsync(force), RefreshCompatibilityIndexAsync(force), junction).ConfigureAwait(false);
            return;
        }
        await junction.ConfigureAwait(false);
    }

    private async Task RefreshOfficialAsync(bool force)
    {
        SetOfficial(await OfficialModCatalog.RefreshAsync(officialCacheDirectory!, client, force, lifetime.Token).ConfigureAwait(false));
    }

    private void SetOfficial(OfficialCatalogSnapshot next)
    {
        Volatile.Write(ref official, next);
    }

    private OfficialCatalogSnapshot? mergedOfficial;
    private IReadOnlyList<ModPackage>? mergedPackages;

    private RemoteCatalogSnapshot CurrentCatalog()
    {
        RemoteCatalogSnapshot junction = catalog.Snapshot;
        OfficialCatalogSnapshot? nextOfficial = Volatile.Read(ref official);
        OfficialCatalogSnapshot? nextLanguages = Volatile.Read(ref languageIndex);
        if (nextOfficial is null)
        {
            return junction;
        }
        IReadOnlyList<ModPackage> localPackages = mods.InstalledPackages;
        if (ReferenceEquals(lastJunctionCatalog, junction) && ReferenceEquals(mergedOfficial, nextOfficial) && ReferenceEquals(mergedPackages, localPackages) && ReferenceEquals(mergedLanguageIndex, nextLanguages))
        {
            return mergedCatalog!;
        }
        lastJunctionCatalog = junction;
        mergedOfficial = nextOfficial;
        mergedLanguageIndex = nextLanguages;
        mergedPackages = localPackages;
        IEnumerable<RemoteModEntry> known = nextOfficial.Components.Select(component => component.ToEntry()).Concat(nextLanguages?.LanguageEntries() ?? [])
            .Concat(localPackages.Select(package => package.Official).OfType<OfficialModComponent>().Select(component => (component with { Latest = null }).ToEntry()))
            .DistinctBy(entry => entry.Id);
        RemoteModEntry[] native = known.Select(entry => entry with { CompatibilityError = installer.CompatibilityError(entry) }).ToArray();
        mergedCatalog = junction with
        {
            Entries = Array.AsReadOnly(junction.Entries.Concat(native).ToArray()),
            Error = junction.Error ?? nextOfficial.Error,
            FetchedAt = junction.FetchedAt ?? nextOfficial.ValidatedAt
        };
        return mergedCatalog;
    }

    private async Task RefreshPrunedArtifacts(IReadOnlyList<DownloadJobSnapshot> jobs)
    {
        if (officialCacheDirectory is null)
        {
            return;
        }
        DownloadJobSnapshot[] stale = jobs.Where(job => job.CatalogInstall is null && job.Entry.Official is not null && job.Phase == ModDownloadPhase.Failed && job.HttpStatus is 404 or 410 && !IsLanguageJob(job, CurrentCatalog()) && !replacements.ContainsKey(job.JobId) && refreshedMissingArtifacts.Add(job.JobId)).ToArray();
        if (stale.Length == 0)
        {
            return;
        }
        SetOfficial(await OfficialModCatalog.RefreshAsync(officialCacheDirectory, client, true, lifetime.Token, bypassDebounce: true).ConfigureAwait(false));
        foreach (DownloadJobSnapshot job in stale)
        {
            RemoteModEntry? next = CurrentCatalog().Entries.FirstOrDefault(entry => entry.SourceId == job.Entry.SourceId && entry.Id == job.Entry.Id && entry.CompareVersion(job.Entry.Version) is > 0);
            if (next is null || next.CompatibilityError is not null || next.Official?.Latest?.Artifact.Size > job.Entry.Official?.Latest?.Artifact.Size)
            {
                error = next?.CompatibilityError ?? "The release is unavailable. Review the current version and download size in the catalog.";
                continue;
            }
            ModDownloadCoordinator queue = QueueForJob(job.JobId);
            queue.Cancel(job.JobId);
            Guid newJob = queue.Enqueue(next, OfficialModCatalog.SourceId, job.InstallAfterDownload);
            refreshedMissingArtifacts.Add(newJob);
        }
    }

    private void Post(Action command)
    {
        if (Volatile.Read(ref disposed) == 0)
        {
            commands.Enqueue(command);
        }
    }

    private bool TransactionsChanged()
    {
        if (DateTimeOffset.UtcNow < nextTransactionPoll)
        {
            return false;
        }
        nextTransactionPoll = DateTimeOffset.UtcNow.AddSeconds(1);
        string?[] next = new string?[transactionMarkers.Length];
        for (int i = 0; i < next.Length; i++)
        {
            try
            {
                next[i] = ModRuntime.ReadTransactionMarkerFile(transactionMarkers[i]);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                next[i] = observedTransactions?[i];
            }
        }
        bool changed = observedTransactions is null || !observedTransactions.SequenceEqual(next);
        observedTransactions = next;
        return changed;
    }

    private async Task ObserveSharedCatalogAsync()
    {
        if (refresh is not null || DateTimeOffset.UtcNow < nextCatalogPoll)
        {
            return;
        }
        nextCatalogPoll = DateTimeOffset.UtcNow.AddSeconds(1);
        await catalog.ObservePublishedCacheAsync(lifetime.Token).ConfigureAwait(false);
        if (officialCacheDirectory is null)
        {
            return;
        }
        ObserveOfficial(false, ref official);
        ObserveOfficial(true, ref languageIndex);

        void ObserveOfficial(bool languages, ref OfficialCatalogSnapshot? current)
        {
            string path = OfficialModCatalog.CachePath(officialCacheDirectory, languages);
            OfficialCatalogSnapshot? previous = Volatile.Read(ref current);
            if (!File.Exists(path) || previous?.ValidatedAt >= File.GetLastWriteTimeUtc(path))
            {
                return;
            }
            OfficialCatalogSnapshot next = OfficialModCatalog.ReadCached(officialCacheDirectory, languages);
            if (next.ValidatedAt is not null && next.Revision >= (previous?.Revision ?? 0))
            {
                Volatile.Write(ref current, next);
            }
        }
    }

    private async Task RunAsync(bool refreshCatalogOnStartup)
    {
        try
        {
            await catalog.InitializeAsync(lifetime.Token).ConfigureAwait(false);
            if (officialCacheDirectory is not null)
            {
                SetOfficial(OfficialModCatalog.ReadCached(officialCacheDirectory));
                Volatile.Write(ref languageIndex, OfficialModCatalog.ReadCached(officialCacheDirectory, languageIndex: true));
                CompatibilityCatalogSnapshot cachedCompatibility = OfficialModCatalog.ReadCachedCompatibility(officialCacheDirectory);
                if (cachedCompatibility.Revision > 0)
                {
                    Volatile.Write(ref compatibilityIndex, cachedCompatibility);
                }
            }
            if (refreshCatalogOnStartup || officialCacheDirectory is not null)
            {
                refresh = RefreshAsync(refreshCatalogOnStartup, force: refreshCatalogOnStartup);
            }
            try
            {
                await downloads.InitializeAsync(lifetime.Token).ConfigureAwait(false);
                downloadsAvailable = true;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                error = SafeError(exception);
            }
            if (officialDownloads is not null)
            {
                try
                {
                    await officialDownloads.InitializeAsync(lifetime.Token).ConfigureAwait(false);
                    officialDownloadsAvailable = true;
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    error = SafeError(exception);
                }
            }
            initialized = true;
            while (!lifetime.IsCancellationRequested)
            {
                while (commands.TryDequeue(out Action? command))
                {
                    try
                    {
                        command();
                    }
                    catch (Exception exception) when (exception is not OperationCanceledException)
                    {
                        error = SafeError(exception);
                    }
                }
                if (refresh is { IsCompleted: true })
                {
                    try
                    {
                        await refresh.ConfigureAwait(false);
                    }
                    catch (Exception exception) when (exception is not OperationCanceledException)
                    {
                        error = SafeError(exception);
                    }
                    refresh = null;
                }
                if (refresh is null)
                {
                    if (catalogRefreshRequested)
                    {
                        catalogRefreshRequested = false;
                        refresh = RefreshAsync(true, true);
                    }
                    else if (pendingRetries.Count > 0)
                    {
                        foreach (Guid id in pendingRetries.ToArray())
                        {
                            try
                            {
                                if (RetryAfterRefresh(id))
                                {
                                    pendingRetries.Remove(id);
                                }
                            }
                            catch (Exception exception) when (exception is not OperationCanceledException)
                            {
                                error = SafeError(exception);
                                pendingRetries.Remove(id);
                            }
                        }
                    }
                }
                await ObserveSharedCatalogAsync().ConfigureAwait(false);
                IReadOnlyList<ModPackage> localPackages = mods.InstalledPackages;
                await ReconcileCompatibilityAsync(localPackages).ConfigureAwait(false);
                RemoteCatalogSnapshot currentCatalog = CurrentCatalog();
                if (TransactionsChanged() || !ReferenceEquals(reconciledCatalog, currentCatalog) || !ReferenceEquals(reconciledPackages, localPackages))
                {
                    reconciledCatalog = currentCatalog;
                    reconciledPackages = localPackages;
                    List<ModLibraryInstallation> known = [];
                    Dictionary<(string Source, Guid Id), ModPackageInstallResult> statuses = [];
                    IEnumerable<RemoteModEntry> installedEntries = localPackages
                        .Where(package => package.JunctionMetadata?.Id is not null)
                        .Select(package => new RemoteModEntry(package.Format.CatalogSource(), package.JunctionMetadata!.Id!.Value, package.Name, package.JunctionMetadata.Version ?? "") { IsStale = true });
                    foreach (RemoteModEntry entry in reconciledCatalog.Entries.Concat(Jobs.Select(job => job.Entry with { IsStale = true })).Concat(installedEntries).DistinctBy(entry => (entry.SourceId, entry.Id)))
                    {
                        try
                        {
                            if (ResolveInstallation(entry).Status is { } status)
                            {
                                statuses.Add((entry.SourceId, entry.Id), status);
                                known.Add(new(entry.SourceId, entry.Id, status.Version, status.PackageId, status.RestartRequired || status.AwaitingValidation)
                                {
                                    Available = status.Installed || status.RestartRequired,
                                    Entry = entry,
                                    Error = status.Error,
                                    LastChangeError = status.LastChangeError,
                                    PendingEnable = status.PendingEnable,
                                    PendingRemoval = status.PendingRemoval,
                                    AwaitingValidation = status.AwaitingValidation,
                                    CanReplace = status.CanReplace,
                                    CanUninstall = status.CanUninstall,
                                    NeedsFileApplication = status.RestartRequired && !status.Installed
                                });
                            }
                        }
                        catch (Exception exception) when (exception is not OperationCanceledException)
                        {
                            error = SafeError(exception);
                        }
                    }
                    installations = known.AsReadOnly();
                    foreach (DownloadJobSnapshot job in Jobs)
                    {
                        if (!inspections.TryGetValue(job.JobId, out Inspection? state) || state.Result is not ({ RestartRequired: true } or { AwaitingValidation: true }))
                        {
                            continue;
                        }
                        ModPackageInstallResult? status = statuses.GetValueOrDefault((job.Entry.SourceId, job.Entry.Id));
                        if (status is null || status.LastChangeError is not null || state.Result.Version != status.Version)
                        {
                            state.Result = null;
                            state.Error = status?.LastChangeError ?? status?.Error ?? "The requested package was not accepted. Review the current installation.";
                        }
                        else
                        {
                            state.Result = status;
                            state.Error = status.Error;
                            if (!status.RestartRequired && !status.AwaitingValidation && status.Installed)
                            {
                                replacements.Remove(job.JobId);
                            }
                        }
                    }
                    foreach (Inspection state in inspections.Values.Where(state => state.Result?.Installed == true))
                    {
                        ModLibraryInstallation? local = known.FirstOrDefault(item => item.PackageId == state.Result!.PackageId);
                        if (local is null || state.Result!.Version != local.Version)
                        {
                            state.Cached = true;
                            state.Plan = null;
                            state.Result = null;
                        }
                        else if (!local.Available)
                        {
                            state.Result = null;
                            state.Error = local.Error;
                        }
                    }
                }
                IReadOnlyList<DownloadJobSnapshot> jobs = Jobs;
                await RefreshPrunedArtifacts(jobs).ConfigureAwait(false);
                foreach (DownloadJobSnapshot job in jobs.Where(job => job.Phase == ModDownloadPhase.ReadyToInstall && !IsLanguageJob(job, currentCatalog)))
                {
                    if (!inspections.TryGetValue(job.JobId, out Inspection? state))
                    {
                        state = new();
                        inspections.Add(job.JobId, state);
                        try
                        {
                            (ModPackageInstaller owner, ModPackageInstallResult? installed) = ResolveInstallation(job.Entry);
                            if (job.CatalogInstall is null && GetReplacement(job) is null && installed is not null && (installed.Installed || installed.RestartRequired) && job.Entry.CompareVersion(installed.Version) == 0)
                            {
                                state.Result = installed;
                                state.Error = installed.Error;
                            }
                            else if (job.ArchivePath is not null)
                            {
                                state.Cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                                state.Preparation = job.InstallAfterDownload
                                    ? owner.InspectAsync(job.ArchivePath, job.Entry, state.Cancellation.Token, progress => state.Progress = progress)
                                    : owner.ReviewDownloadAsync(job.ArchivePath, job.Entry, state.Cancellation.Token);
                            }
                        }
                        catch (Exception exception) when (exception is not OperationCanceledException)
                        {
                            state.Error = SafeError(exception);
                        }
                    }
                    if (state.Preparation is { IsCompleted: true })
                    {
                        try
                        {
                            state.Plan = await state.Preparation.ConfigureAwait(false);
                        }
                        catch (Exception exception) when (exception is not OperationCanceledException)
                        {
                            state.Error = SafeError(exception);
                        }
                        state.Preparation = null;
                        state.Cancellation?.Dispose();
                        state.Cancellation = null;
                    }
                    bool autoInstall = job.InstallAfterDownload && (job.CatalogInstall is null || refresh is null && !catalogRefreshRequested);
                    bool approved = state.PendingInstall?.ApprovedVersion is { } approvedVersion && state.Plan?.Version == approvedVersion;
                    if ((state.PendingInstall.HasValue || autoInstall) && state is { Plan: not null, Error: null, Result: null, Installation: null } &&
                        (state.Plan.VersionWarning is null || approved))
                    {
                        bool enable = state.PendingInstall?.Enable ?? job.CatalogInstall?.Enable ?? true;
                        state.PendingInstall = null;
                        try
                        {
                            if (job.CatalogInstall is not null)
                            {
                                await QueueForJob(job.JobId).EnsurePersistedAsync(job.JobId).ConfigureAwait(false);
                            }
                            InstallCore(job.JobId, enable, allowVersionMismatch: approved);
                        }
                        catch (Exception exception) when (exception is not OperationCanceledException)
                        {
                            state.Error = SafeError(exception);
                        }
                    }
                    if (state.Installation is { IsCompleted: true })
                    {
                        try
                        {
                            state.Result = await state.Installation.ConfigureAwait(false);
                            state.Error = state.Result.Error;
                            if (state.Result is { Installed: true, RestartRequired: false, AwaitingValidation: false, Error: null })
                            {
                                replacements.Remove(job.JobId);
                            }
                            reconciledCatalog = null;
                            await QueueForJob(job.JobId).ClearInstallIntentAsync(job.JobId).ConfigureAwait(false);
                        }
                        catch (Exception exception) when (exception is not OperationCanceledException)
                        {
                            state.Error = SafeError(exception);
                        }
                        state.Installation = null;
                    }
                }
                if (applyPendingChanges is not null && DateTimeOffset.UtcNow >= nextApplyAttempt && (installations.Any(item => item.NeedsFileApplication
                    && (item.PendingRemoval || !currentCatalog.Entries.Any(entry => entry.SourceId == item.SourceId && entry.Id == item.Id && LanguagePackages.IsLanguage(entry))
                    && !jobs.Any(job => job.Entry.SourceId == item.SourceId && job.Entry.Id == item.Id && IsLanguageJob(job, currentCatalog))))
                    || inspections.Values.Any(state => state.Result is { RestartRequired: true, Installed: false })))
                {
                    nextApplyAttempt = DateTimeOffset.UtcNow.AddSeconds(1);
                    try
                    {
                        if (await applyPendingChanges(lifetime.Token).ConfigureAwait(false))
                        {
                            applyError = null;
                            reconciledCatalog = null;
                        }
                    }
                    catch (Exception exception) when (exception is not OperationCanceledException)
                    {
                        applyError = SafeError(exception);
                    }
                }
                Publish(jobs);
                await Task.Delay(125, lifetime.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            error = SafeError(exception);
            Publish(Jobs);
        }
        finally
        {
            await DisposeCompatibilityAsync().ConfigureAwait(false);
            Task[] pending = inspections.Values.SelectMany(state => new Task?[] { state.Preparation, state.Installation }).Append(refresh).OfType<Task>().ToArray();
            try
            {
                await Task.WhenAll(pending).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Durable workers retain their own failed or cancelled outcome.
            }
            foreach (Inspection state in inspections.Values)
            {
                ModPackageInstallPlan? plan = state.Plan ?? (state.Preparation is { IsCompletedSuccessfully: true } inspected ? inspected.Result : null);
                if (plan is not null)
                {
                    try
                    {
                        await plan.Installer.DiscardAsync(plan).ConfigureAwait(false);
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
                    {
                        // A failed discard remains available for storage maintenance after its owner releases it.
                        await plan.Installer.ReleaseAbandonedInspectionAsync(plan).ConfigureAwait(false);
                    }
                }
                state.Cancellation?.Dispose();
            }
            if (officialDownloads is not null)
            {
                await officialDownloads.StopAsync().ConfigureAwait(false);
            }
            await downloads.StopAsync().ConfigureAwait(false);
            catalog.Dispose();
        }
    }

    private void Publish(IReadOnlyList<DownloadJobSnapshot> jobs)
    {
        RemoteCatalogSnapshot current = CurrentCatalog();
        if (!ReferenceEquals(current, lastPublishedFullCatalog))
        {
            lastPublishedFullCatalog = current;
            publishedLanguageEntries = Array.AsReadOnly(current.Entries.Select(LanguagePackages.LanguageEntry).OfType<RemoteModEntry>().ToArray());
            publishedOrdinaryCatalog = current with { Entries = Array.AsReadOnly(current.Entries.Where(entry => !LanguagePackages.IsLanguage(entry)).ToArray()) };
        }
        ModLibraryJob[] languageJobs = jobs.Where(job => IsLanguageJob(job, current) && !LanguagePackages.IsDependency(job.Entry)).Select(Project).ToArray();
        ModLibraryJob[] projected = jobs.Where(job => !IsLanguageJob(job, current)).Select(Project).ToArray();
        bool LanguageInstallation(ModLibraryInstallation item) => publishedLanguageEntries.Any(entry => entry.Id == item.Id && entry.SourceId == item.SourceId)
            || mods.InstalledPackages.Any(package => package.Id == item.PackageId && LanguagePackages.IsLanguage(package));
        ModLibraryInstallation[] ordinaryInstallations = installations.Where(item => !LanguageInstallation(item)
            || publishedLanguageEntries.Any(entry => entry.ProjectedLanguageOffers is not null && entry.Id == item.Id && entry.SourceId == item.SourceId)).ToArray();
        ModLibraryInstallation[] languageInstallations = installations.Where(item => LanguageInstallation(item)
            && !current.Entries.Any(entry => entry.SourceId == item.SourceId && entry.Id == item.Id && LanguagePackages.IsDependency(entry))
            && !jobs.Any(job => job.Entry.SourceId == item.SourceId && job.Entry.Id == item.Id && LanguagePackages.IsDependency(job.Entry))).ToArray();
        ModLibrarySnapshot previous = View;
        long compatibilityProgressRevision = (mods as ModRuntime)?.CompatibilityProgressRevision ?? 0;
        string? message = error ?? applyError ?? (!initialized ? "Preparing saved downloads…" : null);
        if (!ReferenceEquals(previous.Catalog, publishedOrdinaryCatalog) || !previous.Jobs.SequenceEqual(projected) || !previous.LanguageJobs.SequenceEqual(languageJobs)
            || !previous.Installations.SequenceEqual(ordinaryInstallations) || !previous.LanguageInstallations.SequenceEqual(languageInstallations) || previous.Error != message || previous.CompatibilityProgressRevision != compatibilityProgressRevision)
        {
            Volatile.Write(ref view, new(previous.Revision + 1, publishedOrdinaryCatalog!, Array.AsReadOnly(projected), targetProfile, supported, message)
            {
                Installations = Array.AsReadOnly(ordinaryInstallations),
                LanguageEntries = publishedLanguageEntries,
                LanguageInstallations = Array.AsReadOnly(languageInstallations),
                LanguageJobs = Array.AsReadOnly(languageJobs),
                CompatibilityProgressRevision = compatibilityProgressRevision,
                TargetLabel = targetLabel,
                OfficialSupported = officialSupported && (officialDownloads is null || officialDownloadsAvailable)
            });
        }
    }

    private ModLibraryJob Project(DownloadJobSnapshot job)
    {
        inspections.TryGetValue(job.JobId, out Inspection? state);
        RemoteModEntry accepted = job.Entry with { Version = state?.Plan?.Version ?? state?.Result?.Version ?? job.Entry.Version };
        ModLibraryInstallation? pendingInstallation = installations.FirstOrDefault(item => item.SourceId == job.Entry.SourceId && item.Id == job.Entry.Id && item.Pending && !item.PendingRemoval && accepted.CompareVersion(item.Version) == 0);
        bool awaitingValidation = pendingInstallation?.AwaitingValidation == true || state?.Result?.AwaitingValidation == true;
        bool pendingInstall = job.Phase != ModDownloadPhase.Cancelled && (pendingInstallation is not null
            || state?.Result is { RestartRequired: true, PendingRemoval: false } || awaitingValidation);
        bool pendingRemoval = installations.Any(item => item.SourceId == job.Entry.SourceId && item.Id == job.Entry.Id && item.PendingRemoval);
        ModPackageReplacement? replacement = GetReplacement(job)?.Kind;
        bool installedCache = replacement is null && !pendingInstall && state?.Error is null && state?.Installation is null
            && (job.Phase is ModDownloadPhase.Paused or ModDownloadPhase.ReadyToInstall) && installations.Any(item => item.SourceId == job.Entry.SourceId && item.Id == job.Entry.Id && item.Available && !item.Pending && accepted.CompareVersion(item.Version) == 0);
        bool retrying = pendingRetries.Contains(job.JobId);
        string? versionWarning = state?.Plan?.VersionWarning;
        string? inspectionProblem = state?.Error;
        bool continuingToInstall = job.CatalogInstall is not null && versionWarning is null && state is { Plan: not null, Error: null, Result: null };
        string phase = job.Phase switch
        {
            ModDownloadPhase.ReadyToInstall => state switch
            {
                { Cached: true } => "Download cached",
                { Error: not null } => "Needs attention",
                { Result.Installed: true } => "Installed",
                { Result.RestartRequired: true } => "Waiting to apply",
                { Installation: not null } => "Preparing installation",
                _ when continuingToInstall => "Preparing installation",
                { Plan: not null } => "Ready to install",
                { Preparation: not null } => "Inspecting package",
                _ => "Downloaded"
            },
            ModDownloadPhase.Verifying => "Checking download",
            ModDownloadPhase.WaitingToRetry => "Waiting to retry",
            ModDownloadPhase.NeedsUserAction => "Provider action required",
            _ => job.Phase.ToString()
        };
        if (installedCache)
        {
            phase = "Installed";
        }
        if (pendingInstall)
        {
            phase = awaitingValidation ? "Awaiting validation" : "Waiting to apply";
        }
        string? details = phase == "Inspecting package" ? null : job.Details ?? job.Message;
        if (state?.Plan is { } plan)
        {
            details = $"Version {plan.Version} · {plan.PackageId}. New installations follow your enablement preferences. Existing choices are preserved.";
            if (job.Entry.Official is not null)
            {
                details += " Verified publisher SHA-256.";
            }
            if (plan.RequiresProfileAdmission)
            {
                details = JunctionManifestMetadata.ProfileAdmissionMessage + " " + details;
            }
        }
        if (installedCache)
        {
            details = "The package is installed on disk. Removing this cached download reclaims download space and leaves the installed mod intact. Activation is shown in Installed.";
        }
        else if (state?.Cached == true)
        {
            details = "The checked download is available for reuse. Review the current package in Installed or Catalog.";
        }
        if (pendingInstall)
        {
            details = awaitingValidation
                ? "The files are installed and awaiting game resource validation."
                : pendingInstallation is { NeedsFileApplication: false }
                    ? "The files are installed and the change is waiting to finish moving to the selected directory."
                    : "The checked package is staged and waiting to apply. No network action is required.";
        }
        if (pendingRemoval && job.Phase != ModDownloadPhase.Cancelled)
        {
            phase = "Uninstall pending";
            details = "Removal is staged and waiting to apply.";
        }
        if (retrying)
        {
            phase = "Refreshing catalog";
        }
        bool transferring = job.Phase is ModDownloadPhase.Queued or ModDownloadPhase.Resolving or ModDownloadPhase.Downloading or ModDownloadPhase.WaitingToRetry;
        string? failure = inspectionProblem ?? (job.Phase is ModDownloadPhase.Failed or ModDownloadPhase.NeedsUserAction ? job.Message : null);
        return new(job.JobId, job.Entry, phase, job.CompletedBytes, job.TotalBytes, job.BytesPerSecond, failure, details,
            transferring,
            job.Phase == ModDownloadPhase.Paused && !installedCache && !pendingInstall,
            !pendingInstall && (installedCache || transferring || job.Phase is ModDownloadPhase.Verifying or ModDownloadPhase.Paused or ModDownloadPhase.Failed or ModDownloadPhase.NeedsUserAction || job.Phase == ModDownloadPhase.ReadyToInstall && state?.Result is null && state?.Installation is null),
            !retrying && !pendingRemoval && !pendingInstall && !installedCache && !continuingToInstall && inspectionProblem is null && state is { Plan: not null, Result: null, Installation: null },
            !retrying && state?.Cached != true && (inspectionProblem is not null || job.Phase is ModDownloadPhase.Failed or ModDownloadPhase.NeedsUserAction || !pendingInstall && !installedCache && versionWarning is not null && state is { Installation: null, Result: null }))
        {
            Replacement = replacement,
            InspectionProgress = phase == "Inspecting package" ? state?.Progress : null,
            VersionWarning = pendingInstall || installedCache || state?.Result is not null ? null : versionWarning,
            PreviewPlan = state is { Error: null, Installation: null, Result: null, Plan.CanPreview: true } ? state.Plan : null,
            HasActivePackageWork = continuingToInstall || state is { Preparation: not null } or { Installation: not null },
            CanDeleteDownload = !pendingInstall && state?.Installation is null && (job.Phase is ModDownloadPhase.ReadyToInstall or ModDownloadPhase.Paused) && job.ArchivePath is not null,
            CanOpenDownloadPage = job.Phase == ModDownloadPhase.NeedsUserAction && openDownloadPage is not null
        };
    }

    private static string SafeError(Exception exception)
    {
        return exception switch
        {
            UnauthorizedAccessException => "Access was denied. Check permissions for the download and mod directories.",
            IOException => "The library could not complete a file operation. Check free space, permissions and other running instances.",
            _ => exception.Message
        };
    }

    private static void Observe(Task? task)
    {
        if (task is not null)
        {
            _ = task.ContinueWith(completed => _ = completed.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        }
    }

    /// <summary>Cancels library work and waits until catalog and download queue ownership has been released.</summary>
    public Task StopAsync()
    {
        Dispose();
        return worker;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) == 0)
        {
            lifetime.Cancel();
            Observe(worker);
        }
    }

    public async ValueTask DisposeAsync()
    {
        Dispose();
        await worker.ConfigureAwait(false);
    }
}
