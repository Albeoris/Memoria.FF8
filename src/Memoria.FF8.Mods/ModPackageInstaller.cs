using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Memoria.FF8.Platform;
using SharpCompress.Archives;

namespace Memoria.FF8.Mods;

public sealed record ModPackageInstallLimits(long ExpandedBytes = 256L * 1024 * 1024 * 1024, int FileCount = 250000, int PathDepth = 32, int ExpansionRatio = 1000);

public sealed class ModPackageInstallPlan
{
    internal ModPackageInstallPlan(ModPackageInstaller installer, Guid token, RemoteModEntry entry, string target, string packageId, string version, string destination, long bytes)
    {
        Installer = installer;
        Token = token;
        Entry = entry;
        TargetProfile = target;
        PackageId = packageId;
        Version = version;
        Destination = destination;
        RequiredBytes = bytes;
    }

    internal ModPackageInstaller Installer { get; }
    internal Guid Token { get; }
    internal bool RequiresProfileAdmission { get; init; }
    public RemoteModEntry Entry { get; }
    public string TargetProfile { get; }
    public string PackageId { get; }
    public string Version { get; }
    public string? VersionWarning { get; internal init; }
    public bool RequiresConfiguration { get; internal init; }
    public IReadOnlyList<Guid> RequiredMods { get; internal init; } = [];
    public string Destination { get; }
    public long RequiredBytes { get; }
    public bool RestartRequired => true;
}

public sealed record ModPackageInstallResult(Guid InstallationId, string PackageId, string Version, bool RestartRequired, bool Installed, string? Error = null)
{
    public OfficialModComponent? Official { get; init; }
    public string? EngineVersionRange { get; init; }
    public bool PendingEnable { get; init; }
    public bool PendingRemoval { get; init; }
    public bool AwaitingValidation { get; init; }
    public string? LastChangeError { get; init; }
    internal Guid Revision { get; init; }
    internal bool CanReplace { get; init; }
    public bool CanUninstall { get; init; }
    public bool Relocated { get; init; }
    public string? NativeDestinationName { get; internal init; }
}

/// <summary>Prepares, verifies and publishes managed package transactions.</summary>
public sealed partial class ModPackageInstaller
{
    public string ModsRoot => modsRoot;
    internal string TargetProfile => targetProfile;

    internal bool IsProfile(GameLanguageProfile profile)
    {
        return edition == profile.Edition && language == profile.ResourceLanguage;
    }

    private readonly string stateRoot;
    private readonly string modsRoot;
    private readonly string preferenceRoot;
    private readonly string targetProfile;
    private readonly bool junctionSupported;
    private readonly string edition;
    private readonly string language;
    private readonly ModPackageInstallLimits limits;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Dictionary<Guid, Prepared> prepared = [];
    private readonly record struct Prepared(string Root, string Payload, string Hash, long Bytes, RemoteModEntry Entry, FileStream Owner)
    {
        public IReadOnlyList<OfficialModFile>? NativeFiles { get; init; }
    }

    public ModPackageInstaller(string stateRoot, string modsRoot, string targetProfile, bool junctionSupported = true, ModPackageInstallLimits? limits = null, string? preferenceRoot = null)
    {
        this.stateRoot = Path.GetFullPath(stateRoot);
        this.modsRoot = Path.GetFullPath(modsRoot);
        this.preferenceRoot = preferenceRoot is null ? this.modsRoot : Path.GetFullPath(preferenceRoot);
        this.targetProfile = targetProfile;
        string[] target = targetProfile.Split('/');
        edition = target.Length >= 2 ? target[0] : "Classic";
        language = target.Length >= 2 ? target[1] : "en";
        this.junctionSupported = junctionSupported;
        this.limits = limits ?? new();
        if (IsWithin(this.stateRoot, this.modsRoot) || IsWithin(this.modsRoot, this.stateRoot))
        {
            throw new ArgumentException("Installation state must be outside mod discovery roots.");
        }
        if (!Path.GetPathRoot(this.stateRoot)!.Equals(Path.GetPathRoot(this.modsRoot), StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Installation staging must be on the destination volume.");
        }
    }

    public Task<ModPackageInstallPlan> InspectAsync(string archivePath, RemoteModEntry entry, CancellationToken cancellationToken = default)
    {
        return Task.Run(async () =>
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return Inspect(archivePath, entry, cancellationToken);
            }
            finally
            {
                gate.Release();
            }
        }, cancellationToken);
    }

    internal Task<ModPreviewDocument> OpenPreviewAsync(ModPackageInstallPlan plan, CancellationToken cancellationToken)
    {
        return Task.Run(async () =>
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (!prepared.TryGetValue(plan.Token, out Prepared item))
                {
                    throw new InvalidOperationException("The checked download is no longer available. Select the installed package or check the download again.");
                }
                EnsureNoLinks(item.Root);
                ModFormat format = item.NativeFiles is null ? CatalogPackageFormat.FormatFor(plan.Entry.SourceId) : ModFormat.Memoria;
                return ModPreviewDocument.Open(new(plan.PackageId, plan.Entry.Name, format, null, true, ModEffectiveStatus.Active, item.Payload), cancellationToken, useInstalledOptions: false);
            }
            finally
            {
                gate.Release();
            }
        }, cancellationToken);
    }

    /// <summary>Removes only an uncommitted inspection owned by this installer; never touches transactions or backups.</summary>
    public Task DiscardAsync(ModPackageInstallPlan plan, CancellationToken cancellationToken = default)
    {
        return Task.Run(async () =>
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (plan.TargetProfile != targetProfile || !prepared.TryGetValue(plan.Token, out Prepared item))
                {
                    return;
                }
                string expected = StatePath("prepared", plan.Token.ToString("N"));
                string failedStage = StatePath("transactions", plan.Token.ToString("N"));
                bool uncommittedStage = item.Root.Equals(failedStage, StringComparison.OrdinalIgnoreCase) && !File.Exists(JournalPath(ManagedName(plan.Entry)));
                if (!item.Root.Equals(expected, StringComparison.OrdinalIgnoreCase) && !uncommittedStage)
                {
                    throw new InvalidDataException("The prepared plan does not belong to this installation state.");
                }
                EnsureNoLinks(item.Root);
                if (Directory.Exists(item.Root))
                {
                    Directory.Delete(item.Root, true);
                }
                prepared.Remove(plan.Token);
                ReleaseInspection(plan.Token, item.Owner);
            }
            finally
            {
                gate.Release();
            }
        }, cancellationToken);
    }

    private ModPackageInstallPlan Inspect(string archivePath, RemoteModEntry entry, CancellationToken cancellationToken)
    {
        if (entry.SourceId == OfficialModCatalog.SourceId)
        {
            return InspectNative(archivePath, entry, cancellationToken);
        }
        if (!junctionSupported && entry.SourceId is not (SeventhHeavenCatalog.SourceId or Ff9ModCatalog.SourceId))
        {
            throw new NotSupportedException("Junction packages are unsupported for this target edition.");
        }
        if (!string.IsNullOrWhiteSpace(entry.UnsupportedMetadata) || !string.IsNullOrWhiteSpace(entry.Requirements))
        {
            throw new NotSupportedException("This release requires unsupported catalog directives or dependency planning.");
        }
        ModFormat format = CatalogPackageFormat.FormatFor(entry.SourceId);
        string extension = format.ArchiveExtension();
        Guid token = Guid.NewGuid();
        string root = StatePath("prepared", token.ToString("N"));
        FileStream owner = BeginInspection(token, root);
        try
        {
            string payload;
            if (format == ModFormat.MemoriaIX)
            {
                payload = Path.Combine(root, "content");
                Directory.CreateDirectory(payload);
                if (entry.SingleFileDestination is { } relative)
                {
                    string target = Path.Combine(payload, SafeRelative(relative));
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    string asset = archivePath;
                    if (IsPackageArchive(archivePath))
                    {
                        string wrapper = Path.Combine(root, "single");
                        Directory.CreateDirectory(wrapper);
                        ExtractWrapper(archivePath, wrapper, cancellationToken, allowRar: true);
                        string[] contents = SafeFiles(wrapper).Take(2).ToArray();
                        if (contents.Length != 1 || !Path.GetFileName(contents[0]).Equals(Path.GetFileName(target), StringComparison.OrdinalIgnoreCase))
                        {
                            throw new InvalidDataException("A single-file package must contain only the declared asset.");
                        }
                        asset = contents[0];
                    }
                    using FileStream source = File.OpenRead(asset);
                    CopyBounded(source, target, cancellationToken, rewind: false);
                }
                else
                {
                    ExtractWrapper(archivePath, payload, cancellationToken, allowRar: true);
                }
                Ff9PackageImporter.RecordIdentity(payload, entry);
            }
            else
            {
                using FileStream input = File.OpenRead(archivePath);
                Span<byte> header = stackalloc byte[4];
                input.ReadExactly(header);
                if (header.SequenceEqual("IROS"u8))
                {
                    payload = Path.Combine(root, "package" + extension);
                    CopyBounded(input, payload, cancellationToken, rewind: true);
                }
                else
                {
                    string extracted = Path.Combine(root, "outer");
                    Directory.CreateDirectory(extracted);
                    ExtractWrapper(archivePath, extracted, cancellationToken);
                    string[] archives = Directory.GetFiles(extracted, "*", SearchOption.AllDirectories).Where(path => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase)).ToArray();
                    string[] manifests = Directory.GetFiles(extracted, "*", SearchOption.AllDirectories).Where(path => Path.GetFileName(path).Equals("mod.xml", StringComparison.OrdinalIgnoreCase)).ToArray();
                    if (archives.Length + manifests.Length != 1)
                    {
                        throw new NotSupportedException("The wrapper must contain exactly one matching archive or unpacked mod.xml root. Multiple components require explicit mapping.");
                    }
                    payload = archives.Length == 1 ? archives[0] : Path.GetDirectoryName(manifests[0])!;
                    foreach (string extra in SafeFiles(extracted))
                    {
                        if (extra.Equals(payload, StringComparison.OrdinalIgnoreCase) || Directory.Exists(payload) && IsWithin(extra, payload))
                        {
                            continue;
                        }
                        string extraExtension = Path.GetExtension(extra).ToLowerInvariant();
                        if (extraExtension is not (".txt" or ".md" or ".png" or ".jpg" or ".jpeg" or ".gif"))
                        {
                            throw new NotSupportedException("The wrapper contains additional payloads outside its mod package; explicit component mapping is required.");
                        }
                    }
                }
            }
            string stable = Path.Combine(root, Directory.Exists(payload) ? "content" : "content" + extension);
            if (Directory.Exists(payload))
            {
                if (!string.Equals(payload, stable, StringComparison.Ordinal))
                {
                    Directory.Move(payload, stable);
                }
            }
            else
            {
                File.Move(payload, stable);
            }
            JunctionModPackage package = ValidatePackage(stable, entry, allowVersionMismatch: true);
            string version = package.Manifest.Version!;
            ValidateInnerPayload(stable, cancellationToken);
            long bytes = PayloadBytes(stable);
            CheckSpace(bytes);
            string hash = Fingerprint(stable, false, cancellationToken);
            prepared.Add(token, new(root, stable, hash, bytes, entry, owner));
            string name = ManagedName(entry);
            string destination = Destination(entry.SourceId, name + (Directory.Exists(stable) ? "" : extension));
            return new(this, token, entry, targetProfile, format + "/" + Path.GetFileName(destination), version, destination, bytes)
            {
                RequiredMods = package.Manifest.RequiredMods,
                RequiresProfileAdmission = package.Manifest.RequiresProfileAdmission,
                RequiresConfiguration = format is ModFormat.SeventhHeaven or ModFormat.MemoriaIX && package.Files.Count == 0,
                VersionWarning = entry.CompareVersion(version) == 0 ? null : $"The catalog lists version {entry.Version}, but the downloaded package contains version {version}."
            };
        }
        catch
        {
            try
            {
                Directory.Delete(root, true);
            }
            finally
            {
                ReleaseInspection(token, owner);
            }
            throw;
        }
    }

    private JunctionModPackage ValidatePackage(string path, RemoteModEntry entry, IReadOnlyDictionary<string, int>? options = null, bool allowVersionMismatch = false)
    {
        if (!junctionSupported && entry.SourceId is not (SeventhHeavenCatalog.SourceId or Ff9ModCatalog.SourceId))
        {
            throw new NotSupportedException("Junction packages are unsupported for this target edition.");
        }
        JunctionModPackage package = entry.SourceId == SeventhHeavenCatalog.SourceId
            ? SeventhHeavenModImporter.Open(path, options, requireReplacements: true)
            : CatalogPackageFormat.FormatFor(entry.SourceId).Open(path, options);
        if (entry.SourceId == SeventhHeavenCatalog.SourceId)
        {
            // Older IROs may leave their identity to the subscription. Never replace a declared ID or version.
            package = package with { Manifest = WithCatalogDefaults(package.Manifest, entry.Id, entry.Version) };
        }
        if (package.Manifest.Id != entry.Id)
        {
            throw new InvalidDataException($"Package GUID {package.Manifest.Id?.ToString() ?? "(missing)"} does not match catalog GUID {entry.Id}.");
        }
        if (entry.SourceId == Ff9ModCatalog.SourceId)
        {
            if (!targetProfile.StartsWith(ModLibraryProfile.Ff9Edition + "/", StringComparison.Ordinal) || entry.Version != package.Manifest.Version)
            {
                throw new InvalidDataException("Mismatched FFIX package target or release.");
            }
            return package;
        }
        if (!DecimalVersion(package.Manifest.Version, out decimal actual))
        {
            throw new InvalidDataException($"The package manifest has an invalid version: {package.Manifest.Version ?? "(missing)"}.");
        }
        if (!DecimalVersion(entry.Version, out decimal expected))
        {
            throw new InvalidDataException($"The catalog has an invalid version: {entry.Version}.");
        }
        if (!allowVersionMismatch && actual != expected)
        {
            throw new InvalidDataException($"Package version {package.Manifest.Version} does not match the accepted version {entry.Version}.");
        }
        if (package.Manifest.ExternalMusicExtension is "psf" or "minipsf" || package.Files.Any(file => Path.GetExtension(file.RelativePath).Equals(".psf", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(file.RelativePath).Equals(".minipsf", StringComparison.OrdinalIgnoreCase)))
        {
            JunctionReplacement? bios = package.Files.FirstOrDefault(file => file.RelativePath.Equals(package.Manifest.PsfBiosPath, StringComparison.OrdinalIgnoreCase));
            if (bios is null)
            {
                throw new NotSupportedException("PSF music requires an explicitly selected BIOS resource inside this package.");
            }
            using Stream stream = bios.OpenRead();
            byte[] bytes = new byte[524289];
            int count = stream.ReadAtLeast(bytes, bytes.Length, false);
            if (count != 524288 || !bytes.AsSpan(0x80, 19).SequenceEqual("Highly Experimental"u8))
            {
                throw new NotSupportedException("PSF music requires a validated Highly Experimental BIOS resource.");
            }
        }
        return package;
    }

    private static bool DecimalVersion(string? value, out decimal version)
    {
        return decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out version);
    }

    private static bool IsPackageArchive(string path)
    {
        using FileStream stream = File.OpenRead(path);
        Span<byte> header = stackalloc byte[6];
        int length = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        return header[..length].StartsWith("PK\x03\x04"u8) || header[..length].StartsWith("Rar!"u8) || header[..length].SequenceEqual(new byte[] { 0x37, 0x7a, 0xbc, 0xaf, 0x27, 0x1c });
    }

    private void ExtractWrapper(string path, string destination, CancellationToken cancellationToken, long? expectedExpanded = null, bool allowRar = false)
    {
        using IArchive archive = ArchiveFactory.OpenArchive(path);
        if (archive.Type is not (SharpCompress.Common.ArchiveType.Zip or SharpCompress.Common.ArchiveType.SevenZip) && !(allowRar && archive.Type == SharpCompress.Common.ArchiveType.Rar))
        {
            throw new NotSupportedException(allowRar ? "Expected an FFIX ZIP, RAR or 7z package." : "Only ZIP and 7z outer wrappers are supported.");
        }
        HashSet<string> paths = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string> casing = new(StringComparer.OrdinalIgnoreCase);
        long expanded = 0;
        int count = 0;
        // Open solid 7z folders once. Seeking to each member separately decodes every preceding member again.
        using SharpCompress.Readers.IReader? reader = archive.Type == SharpCompress.Common.ArchiveType.SevenZip || archive.IsSolid ? archive.ExtractAllEntries() : null;
        using IEnumerator<IArchiveEntry>? entries = reader is null ? archive.Entries.GetEnumerator() : null;
        while (reader?.MoveToNextEntry() ?? entries!.MoveNext())
        {
            SharpCompress.Common.IEntry entry = reader?.Entry ?? entries!.Current;
            cancellationToken.ThrowIfCancellationRequested();
            string relative = SafeRelative(entry.Key ?? "");
            if (!paths.Add(relative) || ++count > limits.FileCount || entry.IsEncrypted || entry.LinkTarget is not null || ((entry.Attrib ?? 0) & 0x400) != 0 || (((entry.Attrib ?? 0) >> 16) & 0xf000) == 0xa000)
            {
                throw new InvalidDataException("Archive contains duplicate paths, links, encrypted entries or too many files.");
            }
            string[] segments = relative.Split('/');
            for (int depth = 1; depth <= segments.Length; depth++)
            {
                string ancestor = string.Join('/', segments.Take(depth));
                if (casing.TryGetValue(ancestor, out string? known) && known != ancestor)
                {
                    throw new InvalidDataException("Archive contains case-colliding destination paths.");
                }
                casing[ancestor] = ancestor;
            }
            string target = Path.Combine(destination, relative.Replace('/', Path.DirectorySeparatorChar));
            if (entry.IsDirectory)
            {
                Directory.CreateDirectory(target);
                continue;
            }
            expanded = checked(expanded + entry.Size);
            if (expanded > limits.ExpandedBytes || expanded > expectedExpanded || expanded > Math.Max(new FileInfo(path).Length, 1) * (double)limits.ExpansionRatio)
            {
                throw new InvalidDataException("Archive exceeds the configured expansion limits.");
            }
            CheckSpace(entry.Size);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using Stream stream = reader is null ? entries!.Current.OpenEntryStream() : reader.OpenEntryStream();
            long actual = CopyBounded(stream, target, cancellationToken, maximum: entry.Size, expectedCrc: entry.Crc is long crc ? unchecked((uint)crc) : null);
            if (actual != entry.Size)
            {
                throw new InvalidDataException("Archive entry size does not match its contents.");
            }
        }
        if (expectedExpanded is long expected && expanded != expected)
        {
            throw new InvalidDataException("Archive expansion differs from the published size.");
        }
    }

    private void ValidateInnerPayload(string path, CancellationToken cancellationToken)
    {
        if (Directory.Exists(path))
        {
            foreach (string file in SafeFiles(path))
            {
                SafeRelative(Path.GetRelativePath(path, file));
                EnsureNoLinks(file);
            }
            return;
        }
        JunctionArchive archive = new(path);
        if (archive.Entries.Count > limits.FileCount)
        {
            throw new InvalidDataException("Archive exceeds the configured file count limit.");
        }
        long total = 0;
        byte[] buffer = new byte[128 * 1024];
        foreach (JunctionArchiveEntry entry in archive.Entries)
        {
            SafeRelative(entry.RelativePath);
            using Stream stream = entry.OpenRead();
            int read;
            while ((read = stream.Read(buffer)) > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                total = checked(total + read);
                if (total > limits.ExpandedBytes || total > Math.Max(new FileInfo(path).Length, 1) * (double)limits.ExpansionRatio)
                {
                    throw new InvalidDataException("IROJ exceeds the configured expansion limits.");
                }
            }
        }
    }

    private string SafeRelative(string path)
    {
        path = path.Replace('\\', '/').TrimEnd('/');
        string[] parts = path.Split('/');
        if (parts.Length > limits.PathDepth || parts.Any(part => part.Length == 0 || part is "." or ".." || part.EndsWith('.') || part.EndsWith(' ') || part.Any(c => c < 32 || "<>:\"|?*".Contains(c)) || IsDevice(part)))
        {
            throw new InvalidDataException("Archive contains an unsafe destination path.");
        }
        return path;
    }

    private static bool IsDevice(string part)
    {
        string stem = part.Split('.')[0].ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" || stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && stem[3] is >= '0' and <= '9';
    }

    private long CopyBounded(Stream input, string path, CancellationToken cancellationToken, bool rewind = false, long? maximum = null, uint? expectedCrc = null)
    {
        if (rewind)
        {
            input.Position = 0;
        }
        using FileStream output = new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        byte[] buffer = new byte[128 * 1024];
        long total = 0;
        uint crc = uint.MaxValue;
        int read;
        while ((read = input.Read(buffer)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            total = checked(total + read);
            if (total > limits.ExpandedBytes || maximum is long bound && total > bound)
            {
                throw new InvalidDataException("Payload exceeds the configured size limit.");
            }
            if (expectedCrc is not null)
            {
                for (int index = 0; index < read; index++)
                {
                    crc = CrcTable[(crc ^ buffer[index]) & 255] ^ (crc >> 8);
                }
            }
            output.Write(buffer, 0, read);
        }
        if (expectedCrc is uint expected && ~crc != expected)
        {
            throw new InvalidDataException("Archive entry CRC does not match its contents.");
        }
        output.Flush(true);
        return total;
    }

    private static readonly uint[] CrcTable = CreateCrcTable();

    private static uint[] CreateCrcTable()
    {
        uint[] result = new uint[256];
        for (uint index = 0; index < result.Length; index++)
        {
            uint value = index;
            for (int bit = 0; bit < 8; bit++)
            {
                value = (value >> 1) ^ ((value & 1) == 0 ? 0 : 0xedb88320);
            }
            result[index] = value;
        }
        return result;
    }

    private void CheckSpace(long bytes)
    {
        DriveInfo drive = new(Path.GetPathRoot(stateRoot)!);
        if (drive.AvailableFreeSpace < bytes + 64L * 1024 * 1024)
        {
            throw new IOException($"Not enough free space to prepare installation. Required: {bytes + 64L * 1024 * 1024} bytes; available: {drive.AvailableFreeSpace} bytes.");
        }
    }

    internal static IEnumerable<string> SafeFiles(string root)
    {
        Stack<string> pending = new();
        pending.Push(root);
        while (pending.TryPop(out string? directory))
        {
            EnsureNoLinks(directory);
            foreach (string path in Directory.EnumerateFileSystemEntries(directory))
            {
                FileAttributes attributes = File.GetAttributes(path);
                RejectLink(attributes);
                if ((attributes & FileAttributes.Directory) != 0)
                {
                    pending.Push(path);
                }
                else
                {
                    yield return path;
                }
            }
        }
    }

    private static long PayloadBytes(string path) => Directory.Exists(path) ? SafeFiles(path).Sum(file => new FileInfo(file).Length) : new FileInfo(path).Length;
    private static bool IsWithin(string path, string parent) => path.Equals(parent, StringComparison.OrdinalIgnoreCase) || path.StartsWith(parent.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    private string StatePath(string category, string name) => Path.Combine(stateRoot, category, name);
    private static string ManagedName(RemoteModEntry entry) => "managed-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(entry.SourceId)))[..16].ToLowerInvariant() + "-" + entry.Id.ToString("N");

    internal static void EnsureNoLinks(string path)
    {
        for (string? current = Path.GetFullPath(path); current is not null; current = Path.GetDirectoryName(current))
        {
            try
            {
                RejectLink(File.GetAttributes(current));
            }
            catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
            {
                // Publication also checks paths whose final components have not been created.
            }
        }
    }

    private static void RejectLink(FileAttributes attributes)
    {
        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidDataException("Installation paths must not contain links or reparse points.");
        }
    }

    private static string Fingerprint(string path, bool includeSettings, CancellationToken cancellationToken = default)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[128 * 1024];
        IEnumerable<string> files = Directory.Exists(path) ? SafeFiles(path).Order(StringComparer.OrdinalIgnoreCase) : [path];
        foreach (string file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            EnsureNoLinks(file);
            string relative = Directory.Exists(path) ? Path.GetRelativePath(path, file).Replace('\\', '/') : "payload";
            if (!includeSettings && relative.Equals("mod.ini", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            hash.AppendData(Encoding.UTF8.GetBytes(relative + "\0"));
            using FileStream input = File.OpenRead(file);
            using IncrementalHash fileHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            int read;
            while ((read = input.Read(buffer)) > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                fileHash.AppendData(buffer, 0, read);
            }
            hash.AppendData(fileHash.GetHashAndReset());
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
