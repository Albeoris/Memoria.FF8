using System.Buffers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Memoria.FF8.Platform;

namespace Memoria.FF8.Mods;

public sealed class ModPackageCaptureRequiredException() : IOException("Package backing must be prepared before discovery can finish.");

/// <summary>Retains the backing files of package generations used by a reader.</summary>
public sealed class ModPackageReadGenerations : IDisposable
{
    private readonly object gate = new();
    private readonly Dictionary<string, (FileStream Handle, string Root)> pins = new(ApplicationInstallation.ModPathComparer);
    private readonly HashSet<string> recovered = new(ApplicationInstallation.ModPathComparer);
    private bool disposed;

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
            string state = Path.Combine(ModPackageInstaller.StateDirectoryFor(root), "read-generations");
            ModPackageInstaller.EnsureNoLinks(state);
            if (allowCreate)
            {
                Directory.CreateDirectory(state);
                if (recovered.Add(state))
                {
                    ReclaimUnpinned(state, root);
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
            if (!pins.ContainsKey(generation))
            {
                string pin = Path.Combine(generation, "pin.lock");
                ModPackageInstaller.EnsureNoLinks(pin);
                pins.Add(generation, (new FileStream(pin, FileMode.Open, FileAccess.Read, FileShare.Read), root));
            }
            return content;
        }
    }

    private readonly record struct BackingFile(string Source, string Relative);
    private sealed record BackingOrigin(string Path, bool Folder, bool AllowInternalLinks);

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
            File.WriteAllText(Path.Combine(temporary, "origin.json"), JsonSerializer.Serialize(new BackingOrigin(path, folder, allowInternalLinks)));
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

    internal static void ReclaimUnpinned(string state, string modsRoot)
    {
        ModPackageInstaller.EnsureNoLinks(state);
        if (!Directory.Exists(state))
        {
            return;
        }
        foreach (string directory in Directory.EnumerateDirectories(state))
        {
            string name = Path.GetFileName(directory);
            if (name.StartsWith("writing-", StringComparison.Ordinal) && Guid.TryParseExact(name["writing-".Length..], "N", out _))
            {
                DeleteBacking(directory);
            }
            else if (name.Length == 64 && name.All(Uri.IsHexDigit))
            {
                ReclaimGeneration(directory, modsRoot);
            }
        }
    }

    private static void ReclaimGeneration(string generation, string modsRoot)
    {
        try
        {
            string pin = Path.Combine(generation, "pin.lock");
            using (FileStream? exclusive = ModDirectoryResourceLease.TryAcquireExclusiveFile(pin))
            {
                if (exclusive is null)
                {
                    return;
                }
            }
            if (!IsCurrentBacking(generation, modsRoot))
            {
                DeleteBacking(generation);
            }
        }
        catch (IOException)
        {
            // A still-open payload stream or a concurrent exit can delay cleanup.
        }
        catch (UnauthorizedAccessException)
        {
            // Retain the backing for reclamation on a later capture.
        }
    }

    private static bool IsCurrentBacking(string generation, string modsRoot)
    {
        string metadata = Path.Combine(generation, "origin.json");
        ModPackageInstaller.EnsureNoLinks(metadata);
        if (!File.Exists(metadata) || new FileInfo(metadata).Length > 16 * 1024)
        {
            return false;
        }
        try
        {
            BackingOrigin? origin = JsonSerializer.Deserialize<BackingOrigin>(File.ReadAllText(metadata));
            if (origin is null || string.IsNullOrEmpty(origin.Path) || !Path.IsPathFullyQualified(origin.Path))
            {
                return false;
            }
            string relative = Path.GetRelativePath(modsRoot, origin.Path);
            string content = ContentPath(generation, origin.Path);
            if (relative == "." || Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                return false;
            }
            ModPackageInstaller.EnsureNoLinks(origin.Path);
            if (origin.Folder ? !Directory.Exists(origin.Path) : !File.Exists(origin.Path))
            {
                string selection = SelectionPath(Path.GetDirectoryName(generation)!, origin.Path);
                ModPackageInstaller.EnsureNoLinks(selection);
                File.Delete(selection);
                return false;
            }
            if (origin.Folder ? !Directory.Exists(content) : !File.Exists(content))
            {
                return false;
            }
            string? managedRevision = ModPackageInstaller.ReadBackingRevision(modsRoot, origin.Path);
            BackingFile[] files = PayloadFiles(origin.Path, origin.Folder, origin.AllowInternalLinks, "", []);
            string metadataRevision = Revision(origin.Path, files, managedRevision);
            return CurrentRevision(Path.GetDirectoryName(generation)!, origin.Path, metadataRevision) == Path.GetFileName(generation);
        }
        catch (JsonException)
        {
            return false;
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
            foreach ((FileStream handle, string _) in pins.Values)
            {
                handle.Dispose();
            }
            foreach (var (generation, pin) in pins)
            {
                string state = Path.GetDirectoryName(generation)!;
                string startup = Path.Combine(Path.GetDirectoryName(state)!, "startup.lock");
                try
                {
                    using FileStream? capture = ModDirectoryResourceLease.TryAcquireExclusiveFile(startup);
                    if (capture is not null && Directory.Exists(generation))
                    {
                        ReclaimGeneration(generation, pin.Root);
                    }
                }
                catch (IOException)
                {
                    // A later capture can reclaim the generation.
                }
                catch (UnauthorizedAccessException)
                {
                    // A later capture can reclaim the generation.
                }
            }
            pins.Clear();
        }
    }
}
