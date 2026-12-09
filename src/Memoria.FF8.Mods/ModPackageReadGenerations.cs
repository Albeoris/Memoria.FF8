using System.Buffers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Memoria.FF8.Platform;

namespace Memoria.FF8.Mods;

public sealed class ModPackageCaptureRequiredException() : IOException("Package backing must be prepared before discovery can finish.");

/// <summary>Retains the backing files of package generations used by a reader.</summary>
public sealed class ModPackageReadGenerations : IDisposable
{
    private readonly object gate = new();
    private readonly Dictionary<string, FileStream> pins = new(ApplicationInstallation.ModPathComparer);
    private readonly HashSet<string> recovered = new(ApplicationInstallation.ModPathComparer);
    private readonly bool reclaimOnDispose;
    private bool disposed;

    public ModPackageReadGenerations() : this(reclaimOnDispose: true)
    {
    }

    internal ModPackageReadGenerations(bool reclaimOnDispose)
    {
        this.reclaimOnDispose = reclaimOnDispose;
    }

    public static string DirectoryFor(string modsRoot) => Path.Combine(ModPackageInstaller.StateDirectoryFor(modsRoot), "read-generations");

    internal void RetainBacking(string backingPath)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            PinGeneration(Path.GetDirectoryName(Path.GetDirectoryName(backingPath)!)!);
        }
    }

    private void PinGeneration(string generation)
    {
        if (!pins.ContainsKey(generation))
        {
            string pin = Path.Combine(generation, "pin.lock");
            ModPackageInstaller.EnsureNoLinks(pin);
            pins.Add(generation, new FileStream(pin, FileMode.Open, FileAccess.Read, FileShare.Read));
        }
    }

    /// <summary>Resolves package content under the root's startup lock. Keep settings and package identity at the canonical path.</summary>
    public string Resolve(string modsRoot, string canonicalPackagePath, string? packageId = null, List<ModDiagnostic>? diagnostics = null, bool allowCreate = true, bool revalidate = false)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            string path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(canonicalPackagePath));
            string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(modsRoot));
            string? parent = Path.GetDirectoryName(path);
            string[] formatDirectories = ["Tonberry", "Demaster", "Demastered", "Junction", "Memoria"];
            bool direct = parent is not null && ApplicationInstallation.ModPathComparer.Equals(Path.GetDirectoryName(parent), root)
                && formatDirectories.Contains(Path.GetFileName(parent), ApplicationInstallation.ModPathComparer);
            bool wrappedJunction = path.EndsWith(".iroj", StringComparison.OrdinalIgnoreCase) && parent is not null
                && ApplicationInstallation.ModPathComparer.Equals(Path.GetDirectoryName(parent), Path.Combine(root, "Junction"));
            if (!direct && !wrappedJunction)
            {
                throw new InvalidDataException("A package backing path is outside its mod directory.");
            }

            ModPackageInstaller.EnsureNoLinks(path);
            bool folder = Directory.Exists(path);
            string state = DirectoryFor(root);
            ModPackageInstaller.EnsureNoLinks(state);
            if (allowCreate)
            {
                Directory.CreateDirectory(state);
                if (recovered.Add(state))
                {
                    ReclaimUnpinned(state);
                }
            }

            string? managedRevision = ModPackageInstaller.ReadBackingRevision(root, path);
            bool allowInternalLinks = folder && managedRevision is null && !ApplicationInstallation.ModPathComparer.Equals(parent, Path.Combine(root, "Junction"));
            BackingFile[] files = PayloadFiles(path, folder, allowInternalLinks, packageId ?? Path.GetFileName(path), diagnostics ?? []);
            string metadataRevision = Revision(path, files, managedRevision);
            string revision = CurrentRevision(state, path, metadataRevision);
            string generation = Path.Combine(state, revision);
            string content = ContentPath(generation, path);
            ModPackageInstaller.EnsureNoLinks(generation);
            string? verifiedContent = null;
            if (revalidate && folder && managedRevision is null && Directory.Exists(content))
            {
                if (!allowCreate)
                {
                    throw new ModPackageCaptureRequiredException();
                }
                verifiedContent = ContentFingerprint(path, files);
                BackingFile[] backingFiles = PayloadFiles(content, folder: true, allowInternalLinks: false, "", []);
                if (verifiedContent != ContentFingerprint(content, backingFiles))
                {
                    revision = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(metadataRevision + verifiedContent)));
                    generation = Path.Combine(state, revision);
                    content = ContentPath(generation, path);
                    ModPackageInstaller.EnsureNoLinks(generation);
                }
            }
            if (!Directory.Exists(generation))
            {
                if (!allowCreate)
                {
                    throw new ModPackageCaptureRequiredException();
                }
                CreateBacking(state, generation, path, folder, files, managedRevision, metadataRevision, allowInternalLinks, verifiedContent);
            }
            if (revision != CurrentRevision(state, path, metadataRevision))
            {
                ModPackageInstaller.WriteTextAtomic(SelectionPath(state, path), metadataRevision + revision);
            }
            PinGeneration(generation);
            return content;
        }
    }

    private readonly record struct BackingFile(string Source, string Relative);

    private static BackingFile[] PayloadFiles(string path, bool folder, bool allowInternalLinks, string packageId, List<ModDiagnostic> diagnostics)
    {
        if (!folder)
        {
            return [new(path, Path.GetFileName(path))];
        }
        IEnumerable<BackingFile> files;
        if (allowInternalLinks)
        {
            List<(string Physical, string Relative)> local = [];
            ModRuntime.EnumerateFiles(path, path, "", packageId, new HashSet<string>(ApplicationInstallation.ModPathComparer), local, diagnostics);
            files = local.Select(file => new BackingFile(file.Physical, file.Relative));
        }
        else
        {
            files = ModPackageInstaller.SafeFiles(path).Select(file => new BackingFile(file, Path.GetRelativePath(path, file).Replace('\\', '/')));
        }
        return files.Where(file => !ApplicationInstallation.ModPathComparer.Equals(file.Relative, "mod.ini")).OrderBy(file => file.Relative, StringComparer.Ordinal).ToArray();
    }

    internal static string ReadRevision(string modsRoot, string path)
    {
        ModPackageInstaller.EnsureNoLinks(path);
        bool folder = Directory.Exists(path);
        string? managed = ModPackageInstaller.ReadBackingRevision(modsRoot, path);
        bool allowInternalLinks = folder && managed is null &&
            !ApplicationInstallation.ModPathComparer.Equals(Path.GetDirectoryName(path), Path.Combine(modsRoot, "Junction"));
        return Revision(path, PayloadFiles(path, folder, allowInternalLinks, "", []), managed);
    }

    private static string Revision(string path, IEnumerable<BackingFile> files, string? managedRevision)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes(path + "\0" + managedRevision));
        foreach (BackingFile file in files)
        {
            FileInfo info = new(file.Source);
            hash.AppendData(Encoding.UTF8.GetBytes(FormattableString.Invariant($"\0{file.Relative}\0{file.Source}\0{info.Length}\0{info.LastWriteTimeUtc.Ticks}\0{info.CreationTimeUtc.Ticks}")));
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static string ContentFingerprint(string root, IEnumerable<BackingFile> files)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using IncrementalHash content = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = ArrayPool<byte>.Shared.Rent(32 * 1024);
        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        try
        {
            foreach (BackingFile file in files)
            {
                ModRuntime.ValidateContentPath(root, file.Source);
                hash.AppendData(Encoding.UTF8.GetBytes(file.Relative.Replace('\\', '/') + "\0"));
                using FileStream stream = new(file.Source, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1);
                int count;
                while ((count = stream.Read(buffer)) != 0)
                {
                    content.AppendData(buffer.AsSpan(0, count));
                }
                content.GetHashAndReset(digest);
                hash.AppendData(digest);
            }
            return Convert.ToHexString(hash.GetHashAndReset());
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static string SelectionPath(string state, string path)
    {
        string identity = OperatingSystem.IsWindows() ? path.ToUpperInvariant() : path;
        return Path.Combine(state, "current-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity))));
    }

    private static string CurrentRevision(string state, string path, string metadataRevision)
    {
        string selection = SelectionPath(state, path);
        ModPackageInstaller.EnsureNoLinks(selection);
        if (File.Exists(selection) && new FileInfo(selection).Length == 128)
        {
            string value = File.ReadAllText(selection);
            if (value.Length == 128 && value.StartsWith(metadataRevision, StringComparison.Ordinal) && value.All(Uri.IsHexDigit))
            {
                return value[64..];
            }
        }
        return metadataRevision;
    }

    private static void CreateBacking(string state, string generation, string path, bool folder, BackingFile[] files, string? managedRevision, string revision, bool allowInternalLinks, string? verifiedContent)
    {
        string temporary = Path.Combine(state, "writing-" + Guid.NewGuid().ToString("N"));
        string content = ContentPath(temporary, path);
        Directory.CreateDirectory(Path.GetDirectoryName(content)!);
        try
        {
            if (folder)
            {
                Directory.CreateDirectory(content);
                foreach (BackingFile file in files)
                {
                    string destination = Path.Combine(content, file.Relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    ModRuntime.ValidateContentPath(path, file.Source);
                    CreateBackingFile(file.Source, destination, managedRevision is not null);
                }
            }
            else
            {
                CreateBackingFile(path, content, allowHardLink: path.EndsWith(".iroj", StringComparison.OrdinalIgnoreCase));
            }
            if (Revision(path, PayloadFiles(path, folder, allowInternalLinks, "", []), managedRevision) != revision ||
                verifiedContent is not null && ContentFingerprint(content, PayloadFiles(content, folder, allowInternalLinks: false, "", [])) != verifiedContent)
            {
                throw new IOException("Package files changed while their backing was being prepared. Refresh to try again.");
            }
            using (FileStream pin = new(Path.Combine(temporary, "pin.lock"), FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
            }
            Directory.Move(temporary, generation);
        }
        finally
        {
            DeleteBacking(temporary);
        }
    }

    private static void CreateBackingFile(string source, string destination, bool allowHardLink)
    {
        // Managed publication and archive deletion use rename or unlink. Archive readers validate source stamps against external edits.
        if (allowHardLink && (OperatingSystem.IsWindows() ? CreateHardLink(destination, source, IntPtr.Zero) : Link(source, destination) == 0))
        {
            return;
        }
        using FileStream input = new(source, FileMode.Open, FileAccess.Read, FileShare.Read);
        using FileStream output = new(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        input.CopyTo(output);
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string newFileName, string existingFileName, IntPtr securityAttributes);

    [DllImport("libc", EntryPoint = "link")]
    private static extern int Link([MarshalAs(UnmanagedType.LPUTF8Str)] string existingFileName, [MarshalAs(UnmanagedType.LPUTF8Str)] string newFileName);

    private static bool IsRevision(string name) => name.Length == 64 && name.All(Uri.IsHexDigit);

    public static bool IsBackingDirectory(string name) => IsRevision(name)
        || name.StartsWith("writing-", StringComparison.Ordinal) && Guid.TryParseExact(name["writing-".Length..], "N", out _);

    /// <summary>Returns unused backing directories under the startup lock. An ongoing capture can delay inspection.</summary>
    public static IReadOnlyList<string> InspectUnused(string modsRoot)
    {
        string state = DirectoryFor(modsRoot);
        ModPackageInstaller.EnsureNoLinks(state);
        if (!Directory.Exists(state))
        {
            return [];
        }
        using IDisposable? capture = ModDirectoryResourceLease.TryAcquireGenerationCapture(modsRoot);
        return capture is null ? [] : BackingDirectories(state).Where(IsUnpinned).ToArray();
    }

    /// <summary>Deletes an entire reviewed backing after checking it again under the startup lock.</summary>
    public static void DeleteUnused(string modsRoot, string directory, Action<IReadOnlyCollection<string>> validate)
    {
        string state = DirectoryFor(modsRoot);
        if (!ApplicationInstallation.ModPathComparer.Equals(Path.GetDirectoryName(directory), state) || !IsBackingDirectory(Path.GetFileName(directory)))
        {
            throw new ArgumentException("The selected directory is outside package backing storage.", nameof(directory));
        }
        using IDisposable? capture = ModDirectoryResourceLease.TryAcquireGenerationCapture(modsRoot);
        if (capture is null || !Directory.Exists(directory) || !IsUnpinned(directory))
        {
            throw new IOException("The package backing changed or is in use. Refresh storage and try again.");
        }
        validate(ModPackageInstaller.SafeFiles(directory).ToArray());
        RetireBacking(state, directory);
        PruneSelections(state);
    }

    /// <summary>Removes abandoned backings. The caller owns the root's startup lock.</summary>
    internal static void ReclaimUnpinned(string state)
    {
        ModPackageInstaller.EnsureNoLinks(state);
        if (!Directory.Exists(state))
        {
            return;
        }
        foreach (string directory in BackingDirectories(state))
        {
            try
            {
                if (IsUnpinned(directory))
                {
                    RetireBacking(state, directory);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // A still-open payload stream or inaccessible directory can delay cleanup.
            }
        }
        PruneSelections(state);
    }

    private static string[] BackingDirectories(string state)
    {
        return Directory.GetDirectories(state).Where(path => IsBackingDirectory(Path.GetFileName(path))).ToArray();
    }

    private static bool IsUnpinned(string directory)
    {
        ModPackageInstaller.EnsureNoLinks(directory);
        if (!IsRevision(Path.GetFileName(directory)))
        {
            return true;
        }
        try
        {
            using FileStream? exclusive = ModDirectoryResourceLease.TryAcquireExclusiveFile(Path.Combine(directory, "pin.lock"), FileMode.Open);
            return exclusive is not null;
        }
        catch (FileNotFoundException)
        {
            return true;
        }
    }

    private static void RetireBacking(string state, string directory)
    {
        _ = ModPackageInstaller.SafeFiles(directory).Count();
        if (IsRevision(Path.GetFileName(directory)))
        {
            // Remove the published name before deleting files so an interrupted cleanup cannot be reused.
            string retired = Path.Combine(state, "writing-" + Guid.NewGuid().ToString("N"));
            Directory.Move(directory, retired);
            directory = retired;
        }
        Directory.Delete(directory, recursive: true);
    }

    private static void PruneSelections(string state)
    {
        foreach (string selection in Directory.EnumerateFiles(state, "current-*"))
        {
            try
            {
                if (!IsRevision(Path.GetFileName(selection)["current-".Length..]))
                {
                    continue;
                }
                ModPackageInstaller.EnsureNoLinks(selection);
                // Keep the content revision while an earlier backing with the same metadata remains pinned.
                if (new FileInfo(selection).Length == 128 && File.ReadAllText(selection) is { Length: 128 } value &&
                    IsRevision(value[..64]) && IsRevision(value[64..]) &&
                    !Directory.Exists(Path.Combine(state, value[..64])) && !Directory.Exists(Path.Combine(state, value[64..])))
                {
                    File.Delete(selection);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // An unreadable selection cannot be cleaned up on this pass.
            }
        }
    }

    private static void DeleteBacking(string directory)
    {
        if (Directory.Exists(directory))
        {
            _ = ModPackageInstaller.SafeFiles(directory).Count();
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string ContentPath(string generation, string path) => Path.Combine(generation, "content", Path.GetFileName(path));

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed)
            {
                return;
            }
            disposed = true;
            foreach (FileStream handle in pins.Values)
            {
                handle.Dispose();
            }
            foreach (string state in reclaimOnDispose ? pins.Keys.Select(path => Path.GetDirectoryName(path)!).Distinct(ApplicationInstallation.ModPathComparer) : [])
            {
                string startup = Path.Combine(Path.GetDirectoryName(state)!, "startup.lock");
                try
                {
                    using FileStream? capture = ModDirectoryResourceLease.TryAcquireExclusiveFile(startup);
                    if (capture is not null)
                    {
                        ReclaimUnpinned(state);
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    // A later capture or storage cleanup can reclaim the generation.
                }
            }
            pins.Clear();
        }
    }
}
