namespace Memoria.FF8.Mods;

public sealed partial class ModLibraryService
{
    private sealed record CompatibilityRequest(ModRuntime Runtime, ModPackage Parent, CompatibilityRelease Release, string Key);
    private sealed record CompatibilityJob(CompatibilityRequest Request, CancellationTokenSource Cancellation, Task Install);
    private ModDownloadCoordinator? compatibilityDownloads;
    private CompatibilityCatalogSnapshot? compatibilityIndex;
    private CompatibilityJob? compatibilityJob;
    private ModRuntime? compatibilityRuntime;
    private IReadOnlyList<ModPackage>? compatibilityParents;
    private CompatibilityCatalogSnapshot? compatibilityResolvedIndex;
    private CompatibilityRequest[] compatibilityRequests = [];
    private long compatibilityRefreshRevision;
    private readonly HashSet<string> compatibilityAttempts = new(StringComparer.Ordinal);
    private readonly HashSet<string> compatibilityReportedParents = new(StringComparer.OrdinalIgnoreCase);
    private readonly string compatibilityDownloadDirectory;

    public void RetryCompatibility(string packageId) => Post(() =>
    {
        compatibilityAttempts.RemoveWhere(key => key.StartsWith(packageId + "\0", StringComparison.OrdinalIgnoreCase));
        if (mods is ModRuntime runtime)
        {
            runtime.ReportCompatibilityAcquisition(packageId, null);
            runtime.RequestRefresh();
        }
        catalogRefreshRequested = true;
    });

    private async Task RefreshCompatibilityIndexAsync(bool force)
    {
        if (officialCacheDirectory is not null && (force || mods.InstalledPackages.Any(package => package.RequestedEnabled && (package.JunctionHextDocuments.Count > 0 || package.JunctionArchiveSha256 is not null))))
        {
            CompatibilityCatalogSnapshot next = await OfficialModCatalog.RefreshCompatibilityAsync(officialCacheDirectory, client, force, lifetime.Token).ConfigureAwait(false);
            CompatibilityCatalogSnapshot? previous = Interlocked.Exchange(ref compatibilityIndex, next);
            if (next.Revision > (previous?.Revision ?? 0) && mods is ModRuntime runtime)
            {
                runtime.RequestRefresh();
            }
        }
    }

    private async Task ReconcileCompatibilityAsync(IReadOnlyList<ModPackage> packages)
    {
        if (!officialSupported || officialCacheDirectory is null || mods is not ModRuntime runtime)
        {
            return;
        }
        ModPackage[] parents = packages.Where(package => package.RequestedEnabled && (package.JunctionHextDocuments.Count > 0 || package.JunctionArchiveSha256 is not null)
            && package.Status is not (ModEffectiveStatus.Disabled or ModEffectiveStatus.ReloadFailure)
            && (package.Status != ModEffectiveStatus.JunctionCompatibilityBlocked || package.JunctionArchiveSha256 is not null)).ToArray();
        foreach (string previous in compatibilityReportedParents.Where(id => !parents.Any(parent => parent.Id.Equals(id, StringComparison.OrdinalIgnoreCase))).ToArray())
        {
            runtime.ReportCompatibilityAcquisition(previous, null);
            compatibilityReportedParents.Remove(previous);
            compatibilityAttempts.RemoveWhere(key => key.StartsWith(previous + "\0", StringComparison.OrdinalIgnoreCase));
        }
        if (parents.Length > 0 && compatibilityIndex is null && refresh is null)
        {
            compatibilityIndex = OfficialModCatalog.ReadCachedCompatibility(officialCacheDirectory);
            refresh = RefreshCompatibilityIndexAsync(force: false);
        }
        CompatibilityCatalogSnapshot? index = Volatile.Read(ref compatibilityIndex);
        long refreshRevision = runtime.ExplicitRefreshRevision;
        if (!ReferenceEquals(compatibilityRuntime, runtime) || !ReferenceEquals(compatibilityParents, packages)
            || !ReferenceEquals(compatibilityResolvedIndex, index) || compatibilityRefreshRevision != refreshRevision)
        {
            compatibilityRuntime = runtime;
            compatibilityParents = packages;
            compatibilityResolvedIndex = index;
            compatibilityRefreshRevision = refreshRevision;
            compatibilityRequests = index is null ? [] : parents.SelectMany(parent => runtime.SelectCompatibilityReleases(index, parent)
                .Select(release => new CompatibilityRequest(runtime, parent, release, $"{parent.Id}\0{parent.JunctionMetadata?.Version}\0{parent.JunctionArchiveSha256}\0{release.Id}\0{release.Latest.Version}\0{index.Revision}\0{string.Join(",", parent.JunctionHextDocuments.Select(document => document.SourceDigest))}"))).ToArray();
            HashSet<string> currentKeys = compatibilityRequests.Select(request => request.Key).ToHashSet(StringComparer.Ordinal);
            compatibilityAttempts.RemoveWhere(key => !currentKeys.Contains(key));
        }
        if (compatibilityJob is { } job)
        {
            if (!ReferenceEquals(job.Request.Runtime, runtime) || !compatibilityRequests.Any(request => request.Key == job.Request.Key))
            {
                job.Cancellation.Cancel();
            }
            if (!job.Install.IsCompleted)
            {
                return;
            }
            try
            {
                await job.Install.ConfigureAwait(false);
                job.Request.Runtime.ReportCompatibilityAcquisition(job.Request.Parent.Id, null);
                job.Request.Runtime.RequestRefresh();
            }
            catch (OperationCanceledException) when (job.Cancellation.IsCancellationRequested)
            {
                job.Request.Runtime.ReportCompatibilityAcquisition(job.Request.Parent.Id, null);
                compatibilityAttempts.Remove(job.Request.Key);
            }
            catch (Exception exception) when (ModPackageInstaller.IsCompatibilityStorageError(exception) || exception is HttpRequestException or InvalidOperationException)
            {
                job.Request.Runtime.ReportCompatibilityAcquisition(job.Request.Parent.Id, $"Compatibility download or preparation failed. {SafeError(exception)}");
            }
            finally
            {
                job.Cancellation.Dispose();
                compatibilityJob = null;
            }
        }

        foreach (CompatibilityRequest request in compatibilityRequests)
        {
            if (!compatibilityAttempts.Add(request.Key))
            {
                continue;
            }
            if (installers.Any(candidate => ModPackageInstaller.HasCompatibility(candidate.ModsRoot, request.Release)))
            {
                continue;
            }
            CancellationTokenSource cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            compatibilityReportedParents.Add(request.Parent.Id);
            compatibilityJob = new(request, cancellation, Task.Run(() => AcquireCompatibilityAsync(request, cancellation.Token), cancellation.Token));
            return;
        }
    }

    private async Task AcquireCompatibilityAsync(CompatibilityRequest request, CancellationToken token)
    {
        request.Runtime.ReportCompatibilityAcquisition(request.Parent.Id, $"Checking compatibility release {request.Release.Latest.Version}.");
        if (compatibilityDownloads is null)
        {
            ModDownloadCoordinator queue = new(compatibilityDownloadDirectory, client);
            try
            {
                await queue.InitializeAsync(token).ConfigureAwait(false);
                compatibilityDownloads = queue;
            }
            catch
            {
                queue.Dispose();
                throw;
            }
        }

        RemoteModEntry entry = request.Release.ToEntry();
        ModDownloadCoordinator downloads = compatibilityDownloads;
        Guid id = downloads.Enqueue(entry, OfficialModCatalog.SourceId);
        downloads.Resume(id);
        try
        {
            string? archive = null;
            string? previous = null;
            while (archive is null)
            {
                token.ThrowIfCancellationRequested();
                DownloadJobSnapshot job = downloads.GetJobSnapshot(id);
                archive = job.Phase == ModDownloadPhase.ReadyToInstall ? job.ArchivePath : null;
                if (job.Phase is ModDownloadPhase.Cancelled or ModDownloadPhase.NeedsUserAction or ModDownloadPhase.Failed)
                {
                    throw new IOException(job.Message ?? "Could not download the verified compatibility archive.");
                }
                string message = job.Phase == ModDownloadPhase.Downloading && job.TotalBytes is > 0
                    ? $"Downloading compatibility release {entry.Version} ({job.CompletedBytes * 100 / job.TotalBytes}%)."
                    : $"Checking compatibility release {entry.Version}.";
                if (message != previous)
                {
                    request.Runtime.ReportCompatibilityAcquisition(request.Parent.Id, message);
                    previous = message;
                }
                if (archive is null)
                {
                    await Task.Delay(125, token).ConfigureAwait(false);
                }
            }
            request.Runtime.ReportCompatibilityAcquisition(request.Parent.Id, $"Preparing compatibility release {entry.Version}.");
            installer.InstallCompatibility(archive, request.Release, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (downloads.GetCompletedPath(id) is null)
            {
                downloads.Pause(id);
            }
            throw;
        }
    }

    private async Task DisposeCompatibilityAsync()
    {
        if (compatibilityJob is { } job)
        {
            job.Cancellation.Cancel();
            try
            {
                await job.Install.ConfigureAwait(false);
            }
            catch (Exception exception) when (ModPackageInstaller.IsCompatibilityStorageError(exception) || exception is HttpRequestException or InvalidOperationException or OperationCanceledException)
            {
            }
            job.Cancellation.Dispose();
        }
        if (compatibilityDownloads is not null)
        {
            await compatibilityDownloads.StopAsync().ConfigureAwait(false);
        }
    }
}
