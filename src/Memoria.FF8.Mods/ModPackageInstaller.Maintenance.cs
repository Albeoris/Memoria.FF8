using Memoria.FF8.Platform;

namespace Memoria.FF8.Mods;

public sealed partial class ModPackageInstaller
{
    private string InspectionOwnerPath(Guid token) => StatePath("inspection-owners", token.ToString("N"));

    private FileStream BeginInspection(Guid token, string root)
    {
        string ownerPath = InspectionOwnerPath(token);
        EnsureNoLinks(ownerPath);
        Directory.CreateDirectory(Path.GetDirectoryName(ownerPath)!);
        FileStream owner = new(ownerPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Delete);
        try
        {
            EnsureNoLinks(root);
            Directory.CreateDirectory(root);
            return owner;
        }
        catch
        {
            ReleaseInspection(token, owner);
            throw;
        }
    }

    private void ReleaseInspection(Guid token, FileStream owner)
    {
        owner.Dispose();
        try
        {
            string path = InspectionOwnerPath(token);
            EnsureNoLinks(path);
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // An unlocked ownership marker cannot make an inspection live.
        }
    }

    internal async Task ReleaseAbandonedInspectionAsync(ModPackageInstallPlan plan)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (prepared.Remove(plan.Token, out Prepared item))
            {
                ReleaseInspection(plan.Token, item.Owner);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Returns unowned, GUID-named staging directories. Malformed recovery metadata prevents cleanup.</summary>
    public static IReadOnlyList<string> InspectRetiredStaging(string modsRoot)
    {
        ModPackageInstaller installer = new(StateDirectoryFor(modsRoot), modsRoot, "");
        if (!Directory.Exists(installer.stateRoot))
        {
            return [];
        }
        return installer.FindRetiredStaging();
    }

    /// <summary>Rechecks staging ownership while holding the same lock as installation and recovery.</summary>
    public static void WithRetiredStaging(string modsRoot, string directory, Action cleanup)
    {
        ModPackageInstaller installer = new(StateDirectoryFor(modsRoot), modsRoot, "");
        using FileStream installLock = installer.AcquireLock();
        if (!installer.FindRetiredStaging().Contains(directory, ApplicationInstallation.ModPathComparer))
        {
            throw new InvalidOperationException("The staging directory now belongs to an inspection or a pending operation.");
        }
        cleanup();
    }

    private IReadOnlyList<string> FindRetiredStaging()
    {
        HashSet<Guid> live = [];
        foreach (string name in new[] { "journals", "incoming", "removals" })
        {
            string directory = StatePath(name, "");
            EnsureNoLinks(directory);
            if (!Directory.Exists(directory))
            {
                continue;
            }
            foreach (string path in Directory.EnumerateFileSystemEntries(directory, "*.json"))
            {
                live.Add(ReadStagingReference(name, path));
            }
        }

        List<string> retired = [];
        foreach (string name in new[] { "prepared", "transactions" })
        {
            string directory = StatePath(name, "");
            EnsureNoLinks(directory);
            if (!Directory.Exists(directory))
            {
                continue;
            }
            foreach (string path in Directory.EnumerateDirectories(directory))
            {
                if (!Guid.TryParseExact(Path.GetFileName(path), "N", out Guid id) || live.Contains(id) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                {
                    continue;
                }
                string ownerPath = InspectionOwnerPath(id);
                EnsureNoLinks(ownerPath);
                try
                {
                    using FileStream owner = new(ownerPath, FileMode.Open, FileAccess.Read, FileShare.None);
                }
                catch (FileNotFoundException)
                {
                }
                catch (DirectoryNotFoundException)
                {
                }
                catch (IOException)
                {
                    continue;
                }
                retired.Add(path);
            }
        }
        return retired;
    }

    internal static IReadOnlyCollection<string> InstalledFilesForMaintenance(string path, bool includeDetachedSettings)
    {
        EnsureNoLinks(path);
        if (Directory.Exists(path))
        {
            return SafeFiles(path).ToArray();
        }
        string settings = path + ".ini";
        if (includeDetachedSettings)
        {
            EnsureNoLinks(settings);
            if (File.Exists(settings))
            {
                return [path, settings];
            }
        }
        return [path];
    }

    private Guid ReadStagingReference(string category, string path)
    {
        if (category == "journals")
        {
            Journal journal = Read<Journal>(path) ?? throw new InvalidDataException("Missing installation journal.");
            if (journal.TransactionId == Guid.Empty || journal.Next?.Target is not string target)
            {
                throw new InvalidDataException("Invalid installation journal.");
            }
            new ModPackageInstaller(stateRoot, modsRoot, target).ValidateJournal(journal, path);
            return journal.TransactionId;
        }
        if (category == "removals")
        {
            Removal removal = Read<Removal>(path) ?? throw new InvalidDataException("Missing removal journal.");
            if (removal.Receipt?.Target is not string target)
            {
                throw new InvalidDataException("Invalid removal journal.");
            }
            new ModPackageInstaller(stateRoot, modsRoot, target).ValidateRemoval(removal, path);
            return removal.TransactionId;
        }
        RelocationReservation reservation = Read<RelocationReservation>(path) ?? throw new InvalidDataException("Missing mod relocation reservation.");
        if (reservation.Schema != 1 || reservation.TransactionId == Guid.Empty || reservation.Receipt?.Target is not string relocationTarget ||
            !Path.IsPathFullyQualified(reservation.SourceRoot ?? "") ||
            !new ModPackageInstaller(stateRoot, modsRoot, relocationTarget).ReceiptMatchesKey(reservation.Receipt, Path.GetFileNameWithoutExtension(path)))
        {
            throw new InvalidDataException("Invalid mod relocation reservation.");
        }
        return reservation.TransactionId;
    }

    private void RetirePublishedTransaction(string transaction)
    {
        try
        {
            DeleteTransactionDirectory(transaction);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // The installed payload has been accepted. The unreferenced staging can be cleared later.
        }
    }
}
