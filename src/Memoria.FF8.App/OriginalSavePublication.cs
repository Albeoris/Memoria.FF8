using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal static class OriginalSavePublication
{
    internal const string JournalFileName = ".memoria-original-save.pending";
    private const string StageFileName = ".memoria-original-save.stage";
    private const string LockFileName = ".memoria-original-save.lock";
    private static readonly object PublicationLock = new();

    public static void Publish(string temporarySavePath, string destinationPath, bool overwrite, bool refreshPreview = false, OriginalChocoboWorldExport? reviewed = null)
    {
        temporarySavePath = Path.GetFullPath(temporarySavePath);
        destinationPath = Path.GetFullPath(destinationPath);
        ValidateDestination(destinationPath);
        if (string.Equals(temporarySavePath, destinationPath, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Original save publication requires a separate staged file and an ordinary destination filename.");
        }
        string directory = Path.GetDirectoryName(destinationPath)!;
        lock (PublicationLock)
        {
            try
            {
                using FileStream lease = OpenLease(directory);
                RecoverCore(directory);
                PublishCore(directory, temporarySavePath, destinationPath, overwrite, refreshPreview, reviewed);
            }
            finally
            {
                File.Delete(temporarySavePath);
            }
        }
    }

    public static void ValidateDestination(string destinationPath)
    {
        string name = Path.GetFileName(destinationPath);
        if (!ValidJournalName(name) || name.Equals(OriginalChocoboWorldExport.CompanionFileName, StringComparison.OrdinalIgnoreCase) || name.Equals(OriginalSaveMetadata.FileName, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Choose a numbered FFVIII slot or a separate ordinary-save filename.", nameof(destinationPath));
        }
    }

    public static void Recover(string directory)
    {
        if (!File.Exists(Path.Combine(directory, JournalFileName)))
        {
            return;
        }
        lock (PublicationLock)
        {
            using FileStream lease = OpenLease(directory);
            RecoverCore(directory);
        }
    }

    private static FileStream OpenLease(string directory) => new(Path.Combine(directory, LockFileName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 4096, FileOptions.DeleteOnClose);

    private static void PublishCore(string directory, string temporarySavePath, string destinationPath, bool overwrite, bool refreshPreview, OriginalChocoboWorldExport? reviewed)
    {
        byte[] content = File.ReadAllBytes(temporarySavePath);
        byte[]? previousSave = OriginalChocoboWorldExport.ReadIfPresent(destinationPath);
        if (!overwrite && previousSave is not null)
        {
            throw new IOException("The original save destination already exists.");
        }
        string companionPath = Path.Combine(directory, OriginalChocoboWorldExport.CompanionFileName);
        string metadataPath = Path.Combine(directory, OriginalSaveMetadata.FileName);
        byte[]? publishedCompanion = reviewed?.PublishedCompanion;
        if (reviewed is not null)
        {
            if (!string.Equals(reviewed.Destination, destinationPath, StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException("The original save destination differs from the reviewed destination.");
            }
            RequireUnchanged(destinationPath, reviewed.PreviousSlot);
            if (reviewed.TrackCompanion)
            {
                RequireUnchanged(companionPath, reviewed.PreviousCompanion);
            }
            if (publishedCompanion is not null)
            {
                RequireUnchanged(metadataPath, reviewed.PreviousMetadata);
            }
        }
        if (refreshPreview)
        {
            bool sameCompanion = publishedCompanion is not null && SameBytes(publishedCompanion, reviewed?.PreviousCompanion);
            content = sameCompanion && previousSave is not null && OriginalSavePreviewSequence.MatchesPublished(content, previousSave)
                ? previousSave
                : OriginalSavePreviewSequence.Refresh(content, destinationPath);
        }
        if (reviewed?.PocketStation is { } reviewedMirror && !NativePcSaveCodec.Decode(content).Block.AsSpan(NativePcSaveData.MainOffset + 4880, 64).SequenceEqual(reviewedMirror.Raw.AsSpan()))
        {
            throw new InvalidDataException("The staged original slot's PocketStation mirror does not match the reviewed projection.");
        }
        List<OriginalSaveFileChange> changes = [CreateChange(destinationPath, previousSave, content)];
        if (reviewed?.Companion is { } companion)
        {
            NativePcSaveCodec.Decode(content);
            NativeChocoboWorldReader.Read(companion);
            NativeChocoboWorldReader.ReadPcCompanion(companion);
            changes.Add(CreateChange(companionPath, reviewed.PreviousCompanion, companion));
        }
        else if (reviewed is { TrackCompanion: true, PreviousCompanion: { } existingCompanion })
        {
            changes.Add(CreateChange(companionPath, existingCompanion, existingCompanion));
        }
        OriginalSaveMetadataUpdate? metadata = OriginalSaveMetadata.Prepare(destinationPath, content, companion: publishedCompanion);
        if (metadata is not null)
        {
            byte[]? originalMetadata = metadata.OriginalBytes?.ToArray();
            if (publishedCompanion is not null && !SameBytes(originalMetadata, reviewed?.PreviousMetadata))
            {
                throw Conflict(metadata.Path);
            }
            changes.Add(CreateChange(metadata.Path, originalMetadata, metadata.UpdatedBytes.ToArray()));
        }
        foreach (OriginalSaveFileChange change in changes)
        {
            RequireUnchanged(Path.Combine(directory, change.Name), change.Before);
        }
        if (changes.All(change => SameBytes(change.Before, change.After)))
        {
            return;
        }
        string journalPath = Path.Combine(directory, JournalFileName);
        OriginalSaveJournal journal = new(1, changes.ToArray());
        byte[] journalBytes = JsonSerializer.SerializeToUtf8Bytes(journal);
        PublishStage(directory, journalPath, before: null, journalBytes);
        Complete(directory, journalPath, journal, journalBytes);
    }

    private static OriginalSaveFileChange CreateChange(string path, byte[]? before, byte[] after)
    {
        DateTime? timestamp = before is null ? null : File.GetLastWriteTimeUtc(path);
        return new(Path.GetFileName(path), before, timestamp, after);
    }

    private static void RecoverCore(string directory)
    {
        string journalPath = Path.Combine(directory, JournalFileName);
        File.Delete(Path.Combine(directory, StageFileName));
        if (!File.Exists(journalPath))
        {
            return;
        }
        byte[] journalBytes = File.ReadAllBytes(journalPath);
        OriginalSaveJournal journal;
        try
        {
            journal = JsonSerializer.Deserialize<OriginalSaveJournal>(journalBytes) ?? throw new InvalidDataException("The original save publication journal has no recoverable transaction.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("The original save publication journal is unreadable.", exception);
        }
        if (journal.Version != 1 || journal.Files is not { Length: >= 1 and <= 3 } || journal.Files.Any(change => change is null || !ValidJournalName(change.Name) || change.After is null || (change.Before is null) != (change.BeforeUtc is null)) || journal.Files.Select(change => change.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != journal.Files.Length)
        {
            throw new InvalidDataException("The original save publication journal contains an invalid transaction.");
        }
        if (journal.RollbackPending)
        {
            RollBack(directory, journal.Files);
            File.Delete(journalPath);
            return;
        }
        Complete(directory, journalPath, journal, journalBytes);
    }

    private static bool ValidJournalName(string name) =>
        !string.IsNullOrEmpty(name) && string.Equals(name, Path.GetFileName(name), StringComparison.Ordinal) && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
        name.Length == name.TrimEnd('.', ' ').Length && !name.Equals(JournalFileName, StringComparison.OrdinalIgnoreCase) && !name.Equals(StageFileName, StringComparison.OrdinalIgnoreCase) && !name.Equals(LockFileName, StringComparison.OrdinalIgnoreCase);

    private static void Complete(string directory, string journalPath, OriginalSaveJournal journal, byte[] journalBytes)
    {
        try
        {
            foreach (OriginalSaveFileChange change in journal.Files)
            {
                string path = Path.Combine(directory, change.Name);
                byte[]? current = OriginalChocoboWorldExport.ReadIfPresent(path);
                if (!SameBytes(current, change.Before) && !SameBytes(current, change.After))
                {
                    throw Conflict(path);
                }
            }
            foreach (OriginalSaveFileChange change in journal.Files)
            {
                string path = Path.Combine(directory, change.Name);
                if (!SameBytes(OriginalChocoboWorldExport.ReadIfPresent(path), change.After))
                {
                    PublishStage(directory, path, change.Before, change.After);
                }
            }
            foreach (OriginalSaveFileChange change in journal.Files)
            {
                RequireUnchanged(Path.Combine(directory, change.Name), change.After);
            }
            File.Delete(journalPath);
        }
        catch
        {
            PublishStage(directory, journalPath, journalBytes, JsonSerializer.SerializeToUtf8Bytes(journal with { RollbackPending = true }));
            RollBack(directory, journal.Files);
            File.Delete(journalPath);
            throw;
        }
    }

    private static void RollBack(string directory, IReadOnlyList<OriginalSaveFileChange> changes)
    {
        Exception? retry = null;
        for (int index = changes.Count - 1; index >= 0; index--)
        {
            OriginalSaveFileChange change = changes[index];
            string path = Path.Combine(directory, change.Name);
            try
            {
                if (SameBytes(change.Before, change.After) || Directory.Exists(path) || !SameBytes(OriginalChocoboWorldExport.ReadIfPresent(path), change.After))
                {
                    continue;
                }
                if (change.Before is null)
                {
                    RequireUnchanged(path, change.After);
                    File.Delete(path);
                }
                else
                {
                    PublishStage(directory, path, change.After, change.Before, change.BeforeUtc);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                retry ??= exception;
            }
        }
        if (retry is not null)
        {
            throw new IOException("An original save rollback is pending. Release any open profile files and reopen the original save folder to recover it.", retry);
        }
    }

    private static void PublishStage(string directory, string path, byte[]? before, byte[] after, DateTime? timestamp = null)
    {
        string stage = Path.Combine(directory, StageFileName);
        try
        {
            using (FileStream stream = new(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(after);
                stream.Flush(flushToDisk: true);
            }
            if (timestamp is { } time)
            {
                File.SetLastWriteTimeUtc(stage, time);
            }
            RequireUnchanged(stage, after);
            RequireUnchanged(path, before);
            File.Move(stage, path, overwrite: before is not null);
        }
        finally
        {
            File.Delete(stage);
        }
    }

    private static void RequireUnchanged(string path, byte[]? expected)
    {
        if (!SameBytes(OriginalChocoboWorldExport.ReadIfPresent(path), expected))
        {
            throw Conflict(path);
        }
    }

    private static IOException Conflict(string path) => new($"Original save file {Path.GetFileName(path)} changed during publication. Review the current destination before trying again.");

    private static bool SameBytes(byte[]? left, byte[]? right) => left is null ? right is null : right is not null && left.AsSpan().SequenceEqual(right);
}

internal sealed record OriginalSaveJournal(int Version, OriginalSaveFileChange[] Files, bool RollbackPending = false);
internal sealed record OriginalSaveFileChange(string Name, byte[]? Before, DateTime? BeforeUtc, byte[] After);
