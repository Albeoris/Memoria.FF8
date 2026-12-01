using Memoria.FF8.Platform;

namespace Memoria.FF8.Mods.Localization;

internal sealed class LocalizationInputChangedException() : IOException(LocalizationInputRevision.ChangedMessage);

/// <summary>A bounded metadata snapshot used again immediately before publication.</summary>
public sealed class LocalizationInputRevision : IDisposable
{
    internal const string ChangedMessage = "Localization inputs changed after preparation. Discard this generation and retry.";
    private readonly IReadOnlyDictionary<string, VerifiedFileRevision> files;
    private readonly string[] roots;
    private readonly List<FileSystemWatcher> watchers = [];
    private readonly bool watching;
    private long changes;
    private long validatedChanges;
    private bool pendingProjectVerification;
    private bool disposed;

    private LocalizationInputRevision(string[] roots, bool watch)
    {
        this.roots = roots;
        watching = watch;
        try
        {
            if (watch)
            {
                foreach (string root in roots)
                {
                    FileSystemWatcher watcher = new(root)
                    {
                        IncludeSubdirectories = true,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                        InternalBufferSize = 64 * 1024
                    };
                    watchers.Add(watcher);
                    watcher.Changed += (_, args) => Changed(args.FullPath);
                    watcher.Created += (_, args) => Changed(args.FullPath);
                    watcher.Deleted += (_, args) => Changed(args.FullPath);
                    watcher.Renamed += (_, args) =>
                    {
                        Changed(args.OldFullPath);
                        Changed(args.FullPath);
                    };
                    watcher.Error += (_, _) => Interlocked.Increment(ref changes);
                    watcher.EnableRaisingEvents = true;
                }
            }
            long before = Volatile.Read(ref changes);
            files = Read(roots);
            validatedChanges = before;
            ValidatePublicationVersion();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public static LocalizationInputRevision Capture(IEnumerable<string> packageDirectories, bool watchForPublication = false)
    {
        string[] roots = packageDirectories.Select(path => Path.Combine(path, "Localization")).ToArray();
        return new(roots, watchForPublication);
    }

    public void Validate()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        long before = Volatile.Read(ref changes);
        IReadOnlyDictionary<string, VerifiedFileRevision> current = Read(roots);
        if (before != Volatile.Read(ref changes) || current.Count != files.Count || files.Any(pair => !current.TryGetValue(pair.Key, out VerifiedFileRevision? stamp) || stamp != pair.Value))
        {
            throw new IOException(ChangedMessage);
        }
        Volatile.Write(ref validatedChanges, before);
        pendingProjectVerification = false;
    }

    /// <summary>Checks the background-validated generation without opening files on the publication thread.</summary>
    public void ValidatePublication()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!watching)
        {
            throw new InvalidOperationException("Publication requires a watched localization input revision.");
        }
        ValidatePublicationVersion();
    }

    private void ValidatePublicationVersion()
    {
        if (pendingProjectVerification || Volatile.Read(ref validatedChanges) != Volatile.Read(ref changes))
        {
            throw new IOException(ChangedMessage);
        }
    }

    internal bool VerifyRead(string path, VerifiedFileRevision stamp)
    {
        if (!files.TryGetValue(path, out VerifiedFileRevision? expected))
        {
            return false;
        }
        if (expected != stamp)
        {
            throw new LocalizationInputChangedException();
        }
        return true;
    }

    internal void RequirePreparedProjectVerification() => pendingProjectVerification = true;

    private void Changed(string path)
    {
        string name = Path.GetFileName(path);
        if (!name.StartsWith('~') && !name.StartsWith('.') && (!Path.HasExtension(path) || path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)))
        {
            Interlocked.Increment(ref changes);
        }
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        disposed = true;
        foreach (FileSystemWatcher watcher in watchers)
        {
            watcher.Dispose();
        }
    }

    internal static VerifiedFileRevision ReadFile(string path)
    {
        try
        {
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return VerifiedFileRevision.Capture(stream);
        }
        catch (IOException exception)
        {
            exception.Data["LocalizationPath"] = path;
            throw;
        }
    }

    private static IReadOnlyDictionary<string, VerifiedFileRevision> Read(IEnumerable<string> roots)
    {
        Dictionary<string, VerifiedFileRevision> result = new(ApplicationInstallation.ModPathComparer);
        foreach (string root in roots)
        {
            foreach (FileInfo file in new DirectoryInfo(root).EnumerateFiles("*", SearchOption.AllDirectories))
            {
                if (file.Name.StartsWith('~') || file.Name.StartsWith('.') || !Included(file.Extension))
                {
                    continue;
                }
                result.Add(file.FullName, ReadFile(file.FullName));
            }
        }
        return result;
    }

    private static bool Included(string extension) => extension.Equals(".json", StringComparison.OrdinalIgnoreCase)
        || extension.Equals(".xlsx", StringComparison.OrdinalIgnoreCase) || extension.Equals(".png", StringComparison.OrdinalIgnoreCase);
}
