namespace Memoria.FF8.Mods;

/// <summary>Application-lifetime catalog and job commands. Reading View performs no I/O.</summary>
public interface IModLibraryService
{
    ModLibrarySnapshot View { get; }
    void RefreshCatalog();
    void RetryCompatibility(string packageId) { }
    Task<ModPreviewDocument> OpenPreviewAsync(RemoteModEntry? entry, ModPackage? installed, CancellationToken cancellationToken = default) => Task.FromException<ModPreviewDocument>(new NotSupportedException("Package preview is unavailable."));
    void Queue(RemoteModEntry entry);
    void QueueReplacement(RemoteModEntry entry, ModPackageReplacement replacement) => Queue(entry);
    void DownloadAndInstall(RemoteModEntry entry) => Queue(entry);
    void QueueReplacementAndInstall(RemoteModEntry entry, ModPackageReplacement replacement) => QueueReplacement(entry, replacement);
    void DownloadAndEnable(RemoteModEntry entry) => Queue(entry);
    Task<string?> AcquireLanguageAsync(GameLanguageOffer offer, ModPackageInstaller destination, CancellationToken cancellationToken = default, bool update = false, IProgress<LanguageAcquisitionProgress>? progress = null) => Task.FromException<string?>(new NotSupportedException("Language packages are unavailable."));
    void CancelPendingEnable(RemoteModEntry entry) { }
    void Pause(Guid id);
    void Resume(Guid id);
    void Cancel(Guid id);
    void Install(Guid id);
    void Install(Guid id, bool allowVersionMismatch) => Install(id);
    void Retry(Guid id);
    void DeleteDownload(Guid id) => Cancel(id);
    void Uninstall(RemoteModEntry entry) => throw new NotSupportedException("This library does not support uninstalling managed mods.");
    void OpenDownloadPage(Guid id)
    {
    }
}

public enum LanguageAcquisitionPhase { Preparing, Downloading, Verifying, Installing }

public enum ModPackageReplacement { Update, Reinstall }

/// <summary>Transfer progress across the archives needed for this acquisition, including any validated partial downloads.</summary>
public sealed record LanguageAcquisitionProgress(LanguageAcquisitionPhase Phase, string MemberName, long DownloadedBytes, long? TotalBytes)
{
    public string? OfficialMemberId { get; init; }
}

public sealed record ModLibrarySnapshot(long Revision, RemoteCatalogSnapshot Catalog, IReadOnlyList<ModLibraryJob> Jobs, string TargetProfile, bool TargetSupported, string? Error = null)
{
    public IReadOnlyList<ModLibraryInstallation> Installations { get; init; } = Array.Empty<ModLibraryInstallation>();
    public IReadOnlyList<RemoteModEntry> LanguageEntries { get; init; } = Array.Empty<RemoteModEntry>();
    public IReadOnlyList<ModLibraryInstallation> LanguageInstallations { get; init; } = Array.Empty<ModLibraryInstallation>();
    public IReadOnlyList<ModLibraryJob> LanguageJobs { get; init; } = Array.Empty<ModLibraryJob>();
    internal long CompatibilityProgressRevision { get; init; }
    public bool OfficialSupported { get; init; }
    public string TargetLabel { get; init; } = TargetProfile;
}

public sealed record ModLibraryInstallation(string SourceId, Guid Id, string Version, string PackageId, bool Pending)
{
    public bool PendingEnable { get; init; }
    public bool PendingRemoval { get; init; }
    public bool AwaitingValidation { get; init; }
    public bool CanReplace { get; init; }
    public bool CanUninstall { get; init; }
    public bool Available { get; init; } = true;
    public string? Error { get; init; }
    public string? LastChangeError { get; init; }
    public RemoteModEntry? Entry { get; init; }
    public bool FailedInitialInstall => !Available && Error is null && LastChangeError is not null;
    internal bool NeedsFileApplication { get; init; }

    public ModPackageReplacement? ReplacementFor(RemoteModEntry entry)
    {
        if (Pending || PendingRemoval || !Available || !CanReplace || entry.IsStale || entry.Links.Count == 0 || entry.CompatibilityError is not null || entry.SourceId != SourceId || entry.Id != Id)
        {
            return null;
        }
        return entry.CompareVersion(Version) switch
        {
            > 0 => ModPackageReplacement.Update,
            0 => ModPackageReplacement.Reinstall,
            _ => null
        };
    }
}

public enum ModPackageInspectionStage
{
    Extracting,
    Validating,
    Hashing
}

public sealed record ModPackageInspectionProgress(ModPackageInspectionStage Stage, long ProcessedBytes, long? TotalBytes);

public sealed record ModLibraryJob(Guid Id, RemoteModEntry Entry, string Phase, long ReceivedBytes, long? TotalBytes, double BytesPerSecond, string? Error, string? Details, bool CanPause, bool CanResume, bool CanCancel, bool CanInstall, bool CanRetry)
{
    public ModPackageInspectionProgress? InspectionProgress { get; init; }
    public double? ProgressFraction
    {
        get
        {
            if (Phase is "Downloading" or "Paused" && TotalBytes is > 0)
            {
                return Math.Clamp((double)ReceivedBytes / TotalBytes.Value, 0, 1);
            }
            if (Phase == "Inspecting package" && InspectionProgress is { Stage: ModPackageInspectionStage.Extracting or ModPackageInspectionStage.Hashing, TotalBytes: > 0 } progress)
            {
                return Math.Clamp((double)progress.ProcessedBytes / progress.TotalBytes.Value, 0, 1);
            }
            return null;
        }
    }

    public string? VersionWarning { get; init; }
    public ModPackageReplacement? Replacement { get; init; }
    public bool CanOpenDownloadPage { get; init; }
    public bool CanDeleteDownload { get; init; }
    public bool CanPreview => PreviewPlan is not null;
    public bool IsHistory => Phase is "Installed" or "Cancelled" or "Download cached";
    internal ModPackageInstallPlan? PreviewPlan { get; init; }
    internal bool HasActivePackageWork { get; init; }
}
