using Memoria.FF8.Platform;

namespace Memoria.FF8.Mods;

public sealed partial class ModPackageInstaller
{
    private const string PublicationMarkerName = "published";
    private const string TransactionMarkerName = "transactions-changed";
    private sealed record RejectedApplication(Guid InstallationId, string PackageId, string Version, string SourceId, Guid ModId, string Target, string Message);

    public static string PublicationMarkerFor(string modsRoot) => Path.Combine(StateDirectoryFor(modsRoot), PublicationMarkerName);

    public static string TransactionMarkerFor(string modsRoot) => Path.Combine(StateDirectoryFor(modsRoot), TransactionMarkerName);

    internal string TransactionMarkerPath => StatePath("", TransactionMarkerName);

    private void MarkPublication() => WriteTextAtomic(StatePath("", PublicationMarkerName), Guid.NewGuid().ToString("N"));

    private void MarkTransaction() => WriteTextAtomic(TransactionMarkerPath, Guid.NewGuid().ToString("N"));

    private string FailurePath(string key) => StatePath("failed-applications", key + ".json");

    private void RecordFailure(string key, Receipt receipt, string message)
    {
        RejectedApplication failure = new(receipt.InstallationId, PackageId(receipt), receipt.Version, receipt.SourceId, receipt.ModId, receipt.Target, message);
        WriteAtomic(FailurePath(key), failure);
    }

    private void ClearFailure(string key)
    {
        string path = FailurePath(key);
        EnsureNoLinks(path);
        if (File.Exists(path))
        {
            File.Delete(path);
            MarkTransaction();
        }
    }

    private RejectedApplication? ReadFailure(string key, RemoteModEntry entry)
    {
        RejectedApplication? failure = Read<RejectedApplication>(FailurePath(key));
        return failure is not null && failure.SourceId == entry.SourceId && failure.ModId == entry.Id &&
            (failure.SourceId == OfficialModCatalog.SourceId || MatchesReceiptTarget(failure.SourceId, failure.Target)) ? failure : null;
    }

    /// <summary>Reclaims unused package backings while the caller owns the startup lock.</summary>
    public void ReclaimPackageBackings()
    {
        try
        {
            ModPackageReadGenerations.ReclaimUnpinned(StatePath("read-generations", ""));
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            // Defer backing cleanup to a later capture without invalidating the completed transaction.
        }
    }

    // The startup lock prevents an older process from opening a new reader during publication.
    private FileStream? TryAcquireLegacyWriter()
    {
        string state = StateDirectoryFor(modsRoot);
        Directory.CreateDirectory(state);
        return ModDirectoryResourceLease.TryAcquireExclusiveFile(Path.Combine(state, "runtime.lock"));
    }

    internal static string? ReadBackingRevision(string modsRoot, string canonicalPath)
    {
        Receipt? receipt = ReadBackingReceipt(modsRoot, canonicalPath);
        return receipt is null ? null : receipt.Revision.ToString("N") + receipt.PayloadHash;
    }

    internal static JunctionManifestMetadata ResolveSeventhHeavenMetadata(string modsRoot, string canonicalPath, JunctionManifestMetadata metadata)
    {
        if ((metadata.Id is null || string.IsNullOrWhiteSpace(metadata.Version)) && ReadBackingReceipt(modsRoot, canonicalPath) is { SourceId: SeventhHeavenCatalog.SourceId } receipt)
        {
            return WithCatalogDefaults(metadata, receipt.ModId, receipt.Version);
        }
        return metadata;
    }

    private static JunctionManifestMetadata WithCatalogDefaults(JunctionManifestMetadata metadata, Guid id, string version)
    {
        return metadata with { Id = metadata.Id ?? id, Version = string.IsNullOrWhiteSpace(metadata.Version) ? version : metadata.Version };
    }

    private static Receipt? ReadBackingReceipt(string modsRoot, string canonicalPath)
    {
        string? parent = Path.GetDirectoryName(canonicalPath);
        bool junction = CatalogPackageFormat.IsPackageDirectory(modsRoot, parent);
        bool memoria = ApplicationInstallation.ModPathComparer.Equals(parent, Path.Combine(modsRoot, "Memoria"));
        if ((!junction || !Path.GetFileName(canonicalPath).StartsWith("managed-", StringComparison.OrdinalIgnoreCase)) && !memoria)
        {
            return null;
        }
        ModPackageInstaller installer = new(StateDirectoryFor(modsRoot), modsRoot, "");
        string directory = installer.StatePath("receipts", "");
        EnsureNoLinks(directory);
        if (!Directory.Exists(directory))
        {
            return null;
        }
        IEnumerable<string> paths = junction
            ? [installer.ReceiptPath(Path.GetFileNameWithoutExtension(canonicalPath))]
            : Directory.EnumerateFiles(directory, "managed-*.json");
        foreach (string path in paths)
        {
            if (Read<Receipt>(path) is not { Migrated: false } receipt ||
                !ApplicationInstallation.ModPathComparer.Equals(installer.Destination(receipt.SourceId, receipt.DestinationName), canonicalPath))
            {
                continue;
            }
            ModPackageInstaller owner = new(installer.stateRoot, modsRoot, receipt.Target);
            if (owner.ReceiptMatchesKey(receipt, Path.GetFileNameWithoutExtension(path)))
            {
                return receipt;
            }
        }
        return null;
    }
}
