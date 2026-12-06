using System.IO.Compression;
using System.Security.Cryptography;

namespace Memoria.Launcher;

/// <summary>Extracts a verified archive without interpreting the target engine layout.</summary>
internal static class UpdateBootstrapZip
{
    internal const long MaximumArchiveSize = 4L * 1024 * 1024 * 1024;
    private const long MaximumExpandedBytes = 8L * 1024 * 1024 * 1024;
    private const int MaximumEntries = 50_000;

    internal static string Extract(string archivePath, string destination, UpdateRelease release, CancellationToken token)
    {
        string updater = release.UpdaterEntry ?? throw new InvalidDataException("This release has no compatible automatic updater.");
        ValidateRelativePath(updater);
        UpdateInstaller.RejectLinks(archivePath);
        UpdateInstaller.RejectLinks(destination);
        using FileStream stream = new(archivePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length != release.Size || stream.Length is <= 0 or > MaximumArchiveSize ||
            !CryptographicOperations.FixedTimeEquals(SHA256.HashData(stream), Convert.FromHexString(release.Sha256)))
        {
            throw new InvalidDataException("The update archive failed its size or SHA-256 integrity check before extraction.");
        }
        token.ThrowIfCancellationRequested();
        stream.Position = 0;
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        (ZipArchiveEntry Entry, string Path, bool Directory, bool Executable)[] files = Plan(archive, token);
        if (!files.Any(file => file.Path == updater && !file.Directory && (OperatingSystem.IsWindows() || file.Executable)))
        {
            throw new InvalidDataException("The verified archive does not contain its declared updater executable.");
        }
        if (Directory.Exists(destination) || File.Exists(destination))
        {
            throw new IOException("The private update extraction directory must be new.");
        }
        Directory.CreateDirectory(destination);
        foreach (var file in files)
        {
            token.ThrowIfCancellationRequested();
            string path = Resolve(destination, file.Path);
            if (file.Directory)
            {
                Directory.CreateDirectory(path);
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (Stream input = file.Entry.Open())
            using (FileStream output = new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                CopyEntry(input, output, file.Entry.Length, token);
            }
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(path, (UnixFileMode)(file.Executable ? 493 : 420));
            }
        }
        return Resolve(destination, updater);
    }

    private static (ZipArchiveEntry, string, bool, bool)[] Plan(ZipArchive archive, CancellationToken token)
    {
        if (archive.Entries.Count is <= 0 or > MaximumEntries)
        {
            throw new InvalidDataException("The update ZIP has an invalid number of entries.");
        }
        Dictionary<string, (string Path, bool Directory, bool Explicit)> paths = new(StringComparer.OrdinalIgnoreCase);
        List<(ZipArchiveEntry, string, bool, bool)> plan = new(archive.Entries.Count);
        long expanded = 0;
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            token.ThrowIfCancellationRequested();
            bool directory = entry.FullName.EndsWith('/');
            string path = directory ? entry.FullName[..^1] : entry.FullName;
            ValidateRelativePath(path);
            int mode = (entry.ExternalAttributes >> 16) & 0xFFFF;
            int type = mode & 0xF000;
            if ((entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0 ||
                (type != 0 && type != (directory ? 0x4000 : 0x8000)) ||
                (directory && entry.Length != 0) || entry.Length > MaximumExpandedBytes - expanded)
            {
                throw new InvalidDataException("The update ZIP contains an unsupported file type or length.");
            }
            expanded += entry.Length;
            Register(path, directory, explicitEntry: true);
            for (int separator = path.LastIndexOf('/'); separator >= 0; separator = path.LastIndexOf('/', separator - 1))
            {
                Register(path[..separator], directory: true, explicitEntry: false);
            }
            plan.Add((entry, path, directory, (mode & 0b001_001_001) != 0));
        }
        return plan.ToArray();

        void Register(string path, bool directory, bool explicitEntry)
        {
            string key = path.Normalize();
            if (paths.TryGetValue(key, out var previous) &&
                (previous.Path != path || previous.Directory != directory || previous.Explicit && explicitEntry))
            {
                throw new InvalidDataException("The update ZIP has duplicate paths, conflicting file types or ambiguous casing.");
            }
            paths[key] = (path, directory, previous.Explicit || explicitEntry);
        }
    }

    internal static void ValidateRelativePath(string path)
    {
        if (path.Length is 0 or > 1024)
        {
            throw new InvalidDataException("The update ZIP contains an invalid relative path.");
        }
        foreach (string part in path.Split('/'))
        {
            if (part.Length is 0 or > 255 || part is "." or ".." || part.EndsWith('.') || part.EndsWith(' ') ||
                part.Any(character => char.IsControl(character) || character is '\\' or ':' or '<' or '>' or '"' or '|' or '?' or '*') ||
                IsReservedName(part))
            {
                throw new InvalidDataException("The update ZIP contains an unsafe relative path.");
            }
        }
    }

    private static bool IsReservedName(string part)
    {
        string stem = part.Split('.', 2)[0].TrimEnd(' ').ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" or "CLOCK$" or "CONIN$" or "CONOUT$" ||
            (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) &&
                stem[3] is >= '0' and <= '9' or '¹' or '²' or '³');
    }

    private static string Resolve(string root, string relative)
    {
        string full = Path.GetFullPath(relative.Replace('/', Path.DirectorySeparatorChar), root);
        UpdateInstaller.RejectLinks(full);
        return full;
    }

    private static void CopyEntry(Stream input, FileStream output, long expected, CancellationToken token)
    {
        byte[] buffer = new byte[81920];
        long remaining = expected;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            int count = input.Read(buffer);
            if (count == 0)
            {
                break;
            }
            if (count > remaining)
            {
                throw new InvalidDataException("The update ZIP contains a file larger than its declared length.");
            }
            output.Write(buffer, 0, count);
            remaining -= count;
        }
        if (remaining != 0)
        {
            throw new InvalidDataException("The update ZIP contains a truncated file.");
        }
    }
}
