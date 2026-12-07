namespace Memoria.FF8.Mods;

public sealed record ModPackageLiveApplication(Guid TransactionId, string PackageId, string Destination);

public sealed partial class ModPackageInstaller
{
    /// <summary>Accepts verified startup packages and restores rejected updates.</summary>
    public IReadOnlyList<ModPackageInstallResult> CompleteStartupApplications(IReadOnlyCollection<string> acceptedPackageIds) => CompleteApplications(acceptedPackageIds, null, null);

    /// <summary>Reads the live applications in the discovery captured under the root's startup lock.</summary>
    public IReadOnlyList<ModPackageLiveApplication> ReadPendingLiveApplications()
    {
        string directory = StatePath("journals", "");
        EnsureNoLinks(directory);
        if (!Directory.Exists(directory))
        {
            return [];
        }
        List<ModPackageLiveApplication> applications = [];
        foreach (string path in Directory.EnumerateFiles(directory, "*.json"))
        {
            if (Read<Journal>(path) is not { LiveApplication: true, Phase: "AwaitingValidation" } journal ||
                journal.Next is null || !MatchesTarget(journal.Next))
            {
                continue;
            }
            ValidateJournal(journal, path);
            Receipt next = journal.Next;
            applications.Add(new(journal.TransactionId, PackageId(next), Destination(next.SourceId, next.DestinationName)));
        }
        return applications.AsReadOnly();
    }

    /// <summary>Resolves the explicitly validated transactions while the caller owns the root's startup lock.</summary>
    public IReadOnlyList<ModPackageInstallResult> CompleteLiveApplications(IReadOnlyCollection<Guid> accepted, IReadOnlyCollection<Guid> rejected)
    {
        using FileStream? legacy = TryAcquireLegacyWriter();
        return legacy is null ? [] : CompleteApplications(null, accepted, rejected);
    }

    private IReadOnlyList<ModPackageInstallResult> CompleteApplications(IReadOnlyCollection<string>? acceptedPackageIds, IReadOnlyCollection<Guid>? acceptedLive, IReadOnlyCollection<Guid>? rejectedLive)
    {
        if (!Directory.Exists(StatePath("journals", "")))
        {
            return Array.Empty<ModPackageInstallResult>();
        }
        gate.Wait();
        try
        {
            using FileStream installLock = AcquireLock();
            string directory = StatePath("journals", "");
            List<ModPackageInstallResult> results = [];
            if (!Directory.Exists(directory))
            {
                return results.AsReadOnly();
            }
            foreach (string path in Directory.GetFiles(directory, "*.json"))
            {
                Journal? journal = null;
                try
                {
                    journal = Read<Journal>(path) ?? throw new InvalidDataException("Empty installation journal.");
                    if (acceptedPackageIds is null && (!journal.LiveApplication ||
                        !acceptedLive!.Contains(journal.TransactionId) && !rejectedLive!.Contains(journal.TransactionId)))
                    {
                        continue;
                    }
                    if (journal.Next is { } nextReceipt && !MatchesTarget(nextReceipt))
                    {
                        continue;
                    }
                    ValidateJournal(journal, path);
                    if (WasPublishedAndDeleted(journal))
                    {
                        if (ForgetMissingInstallation(Path.GetFileNameWithoutExtension(path)) is { } removed)
                        {
                            results.Add(removed);
                        }
                        continue;
                    }
                    if (journal.Phase != "AwaitingValidation")
                    {
                        continue;
                    }
                    Receipt next = journal.Next;
                    string packageId = PackageId(next);
                    string destination = Destination(next.SourceId, next.DestinationName);
                    VerifyFinal(next, destination);
                    if (acceptedPackageIds?.Contains(packageId, StringComparer.OrdinalIgnoreCase) ?? acceptedLive!.Contains(journal.TransactionId))
                    {
                        CommitEnable(journal);
                        if (journal.RelocateTo is not null)
                        {
                            WriteAtomic(path, journal with { Phase = "Relocating", Enable = false });
                            MarkTransaction();
                            results.Add(Result(next, true, true));
                            continue;
                        }
                        WriteAtomic(path, journal with { Phase = "Committed" });
                        RetirePublishedTransaction(StatePath("transactions", journal.TransactionId.ToString("N")));
                        File.Delete(path);
                        MarkTransaction();
                        results.Add(Result(next, false, true));
                        continue;
                    }
                    string transaction = StatePath("transactions", journal.TransactionId.ToString("N"));
                    string backup = Path.Combine(transaction, "previous");
                    if (journal.Previous is not null && (!Exists(backup) || Fingerprint(backup, false) != journal.PreviousPayloadHash))
                    {
                        throw new InvalidDataException("The verified previous backup is unavailable; recovery data has been retained.");
                    }
                    string recovery = journal.Previous is not null ? "The previous installation was restored." : journal.MissingPrevious is not null ? "The previous missing-installation state was restored." : "The rejected installation was removed.";
                    string error = "The package failed resource validation. " + recovery;
                    journal = journal with { Phase = "RollingBack", Failure = error };
                    WriteAtomic(path, journal);
                    Rollback(journal, path);
                    results.Add(Result(next, false, false, error));
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException or ArgumentException or System.Text.Json.JsonException)
                {
                    results.Add(journal?.Next is null ? new(Guid.Empty, "", "", false, false, "Recovery needed: " + exception.Message) : Result(journal.Next, false, false, "Recovery needed: " + exception.Message));
                }
            }
            if (results.Count != 0)
            {
                ReclaimPackageBackings();
            }
            return results.AsReadOnly();
        }
        finally
        {
            gate.Release();
        }
    }

    private void Rollback(Journal journal, string path)
    {
        MarkPublication();
        string destination = Destination(journal.Next.SourceId, journal.Next.DestinationName);
        string transaction = StatePath("transactions", journal.TransactionId.ToString("N"));
        string rejected = Path.Combine(transaction, "rejected");
        string backup = Path.Combine(transaction, "previous");
        bool previousAlreadyRestored = journal.Previous is not null && Exists(rejected) && !Exists(backup) &&
            Exists(destination) && Fingerprint(destination, false) == journal.PreviousPayloadHash;
        if (!previousAlreadyRestored && Exists(destination) && Fingerprint(destination, false) == journal.Next.PayloadHash)
        {
            if (Exists(rejected))
            {
                throw new InvalidDataException("Rollback destination is occupied; recovery data has been retained.");
            }
            Move(destination, rejected);
        }
        if (journal.Previous is not null)
        {
            if (!Exists(destination))
            {
                if (!Exists(backup) || Fingerprint(backup, false) != journal.PreviousPayloadHash)
                {
                    throw new InvalidDataException("Previous backup changed during rollback.");
                }
                if (journal.Previous.Folder && Exists(rejected))
                {
                    string rejectedSettings = Configuration(rejected, true);
                    string restoredSettings = Configuration(backup, true);
                    EnsureNoLinks(rejectedSettings);
                    EnsureNoLinks(restoredSettings);
                    string publishedSettings = journal.ExpectedSettingsHash == "missing" && journal.Next.Official is not null ? "missing" : TextHash(journal.Settings);
                    string latestSettings = SettingsHash(rejectedSettings);
                    if (latestSettings != publishedSettings)
                    {
                        if (latestSettings == "missing")
                        {
                            File.Delete(restoredSettings);
                        }
                        else
                        {
                            WriteTextAtomic(restoredSettings, File.ReadAllText(rejectedSettings));
                        }
                    }
                }
                Move(backup, destination);
            }
            if (Fingerprint(destination, false) != journal.PreviousPayloadHash)
            {
                throw new InvalidDataException("Restored installation failed verification.");
            }
            WriteAtomic(ReceiptPath(ManagedName(new(journal.Previous.SourceId, journal.Previous.ModId, "", journal.Previous.Version))), journal.Previous);
        }
        else
        {
            if (Exists(destination))
            {
                throw new InvalidDataException("A different payload occupies the rejected installation destination.");
            }
            string settings = Configuration(destination, journal.Next.Folder);
            if (!journal.Next.Folder && journal.ExpectedSettingsHash == "missing" && File.Exists(settings))
            {
                if (SettingsHash(settings) != TextHash(journal.Settings))
                {
                    throw new InvalidDataException("Settings changed during rollback; recovery data has been retained.");
                }
                File.Delete(settings);
            }
            string receiptPath = ReceiptPath(ManagedName(new(journal.Next.SourceId, journal.Next.ModId, "", journal.Next.Version)));
            if (journal.MissingPrevious is { } missing)
            {
                WriteAtomic(receiptPath, missing);
            }
            else
            {
                File.Delete(receiptPath);
            }
        }
        if (journal.Failure is { } failure)
        {
            RecordFailure(Path.GetFileNameWithoutExtension(path), journal.Next, failure);
        }
        File.Delete(path);
        MarkTransaction();
        RetirePublishedTransaction(transaction);
    }
}
