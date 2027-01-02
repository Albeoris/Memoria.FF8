using System.Globalization;
using System.IO.Hashing;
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
    internal string? DownloadPath { get; init; }
    internal bool CanPreview { get; init; } = true;
    internal Guid Token { get; }
    internal bool RequiresProfileAdmission => JunctionManifest?.RequiresProfileAdmission == true;
    internal JunctionManifestMetadata? JunctionManifest { get; init; }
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
    internal IReadOnlySet<string>? JunctionReceiptProfiles { get; init; }

    private bool MatchesReceiptTarget(string sourceId, string profile)
    {
        return profile == targetProfile || sourceId == RemoteModCatalogAdapter.SourceId && JunctionReceiptProfiles?.Contains(profile) == true;
    }

    internal string ResourceLanguage => language;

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
        return InspectAsync(archivePath, entry, cancellationToken, null);
    }

    internal Task<ModPackageInstallPlan> InspectAsync(string archivePath, RemoteModEntry entry, CancellationToken cancellationToken, Action<ModPackageInspectionProgress>? reportProgress)
    {
        return Task.Run(async () =>
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return Inspect(archivePath, entry, cancellationToken, reportProgress is null ? null : new InspectionProgress(reportProgress));
            }
            finally
            {
                gate.Release();
            }
        }, cancellationToken);
    }

    private sealed class InspectionProgress(Action<ModPackageInspectionProgress> report)
    {
        private ModPackageInspectionStage stage;
        private long? total;
        private long processed;

        public void Start(ModPackageInspectionStage next, long? bytes = null)
        {
            stage = next;
            total = bytes;
            processed = 0;
            report(new(stage, processed, total));
        }

        public void Advance(int bytes)
        {
            processed += bytes;
            report(new(stage, processed, total));
        }
    }

    internal Task<ModPreviewDocument> OpenPreviewAsync(ModPackageInstallPlan plan, CancellationToken cancellationToken)
    {
        if (plan.DownloadPath is { } download)
        {
            return Task.Run(() => OpenDownloadPreview(download, plan, cancellationToken), cancellationToken);
        }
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
                return ModPreviewDocument.Open(new(plan.PackageId, plan.Entry.Name, format, null, true, ModEffectiveStatus.Active, item.Payload), cancellationToken, useInstalledOptions: false, resourceLanguage: language);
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
        if (plan.DownloadPath is not null)
        {
            return Task.CompletedTask;
        }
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

    private string? CatalogSourceError(RemoteModEntry entry)
    {
        return junctionSupported || entry.SourceId is SeventhHeavenCatalog.SourceId or Ff9ModCatalog.SourceId ? null : "Junction downloads are unavailable for this game or mod directory.";
    }

    private ModFormat ValidateCatalogEntry(RemoteModEntry entry)
    {
        if (entry.SourceId == OfficialModCatalog.SourceId)
        {
            ValidateNativeEntry(entry);
            return ModFormat.Memoria;
        }
        if (CatalogSourceError(entry) is { } error)
        {
            throw new NotSupportedException(error);
        }
        if (!string.IsNullOrWhiteSpace(entry.UnsupportedMetadata) || !string.IsNullOrWhiteSpace(entry.Requirements))
        {
            throw new NotSupportedException("This release requires unsupported catalog directives or dependency planning.");
        }
        return CatalogPackageFormat.FormatFor(entry.SourceId);
    }

    private ModPackageInstallPlan Inspect(string archivePath, RemoteModEntry entry, CancellationToken cancellationToken, InspectionProgress? progress)
    {
        ModFormat format = ValidateCatalogEntry(entry);
        if (format == ModFormat.Memoria)
        {
            return InspectNative(archivePath, entry, cancellationToken, progress);
        }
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
                    string target = Path.Combine(payload, SafeRelative(relative).Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    if (IsPackageArchive(archivePath))
                    {
                        string wrapper = Path.Combine(root, "single");
                        Directory.CreateDirectory(wrapper);
                        ExtractWrapper(archivePath, wrapper, cancellationToken, allowRar: true, progress: progress);
                        string[] contents = SafeFiles(wrapper).Take(2).ToArray();
                        if (contents.Length != 1 || !Path.GetFileName(contents[0]).Equals(Path.GetFileName(target), StringComparison.OrdinalIgnoreCase))
                        {
                            throw new InvalidDataException("A single-file package must contain only the declared asset.");
                        }
                        File.Move(contents[0], target);
                    }
                    else
                    {
                        using FileStream source = File.OpenRead(archivePath);
                        progress?.Start(ModPackageInspectionStage.Extracting, source.Length);
                        CopyBounded(source, target, cancellationToken, progress);
                    }
                }
                else
                {
                    ExtractWrapper(archivePath, payload, cancellationToken, allowRar: true, progress: progress);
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
                    input.Position = 0;
                    progress?.Start(ModPackageInspectionStage.Extracting, input.Length);
                    CopyBounded(input, payload, cancellationToken, progress);
                }
                else
                {
                    string extracted = Path.Combine(root, "outer");
                    Directory.CreateDirectory(extracted);
                    ExtractWrapper(archivePath, extracted, cancellationToken, progress: progress);
                    string[] files = SafeFiles(extracted).Select(file => Path.GetRelativePath(extracted, file).Replace('\\', '/')).ToArray();
                    var component = ResolveWrappedPayload(files, extension);
                    payload = Path.Combine(extracted, component.Path.TrimEnd('/').Replace('/', Path.DirectorySeparatorChar));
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
            progress?.Start(ModPackageInspectionStage.Validating);
            JunctionModPackage package = ValidatePackage(stable, entry, allowVersionMismatch: true);
            if (File.Exists(stable))
            {
                ValidateInnerArchive(stable, cancellationToken);
            }
            string hash = InventoryStamp(stable, out long bytes, cancellationToken);
            CheckSpace(bytes);
            prepared.Add(token, new(root, stable, hash, bytes, entry, owner));
            string name = ManagedName(entry);
            string destination = Destination(entry.SourceId, name + (Directory.Exists(stable) ? "" : extension));
            return CreatePlan(token, entry, format, destination, bytes, package);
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
        if (CatalogSourceError(entry) is { } error)
        {
            throw new NotSupportedException(error);
        }
        JunctionModPackage package = entry.SourceId == SeventhHeavenCatalog.SourceId
            ? SeventhHeavenModImporter.Open(path, options, requireReplacements: true)
            : CatalogPackageFormat.FormatFor(entry.SourceId).Open(path, options, language);
        return ValidateManifest(package, entry, allowVersionMismatch);
    }

    private JunctionModPackage ValidateManifest(JunctionModPackage package, RemoteModEntry entry, bool allowVersionMismatch)
    {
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

    private static (string Path, bool IsArchive) ResolveWrappedPayload(string[] names, string extension)
    {
        string[] roots = names.Where(name => name.EndsWith(extension, StringComparison.OrdinalIgnoreCase) || Path.GetFileName(name).Equals("mod.xml", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (roots.Length != 1)
        {
            throw new NotSupportedException("The wrapper must contain exactly one matching archive or unpacked mod.xml root. Multiple components require explicit mapping.");
        }
        bool archive = roots[0].EndsWith(extension, StringComparison.OrdinalIgnoreCase);
        string path = archive ? roots[0] : roots[0][..(roots[0].LastIndexOf('/') + 1)];
        foreach (string name in names)
        {
            if (archive ? name == path : name.StartsWith(path, StringComparison.Ordinal))
            {
                continue;
            }
            if (Path.GetExtension(name).ToLowerInvariant() is not (".txt" or ".md" or ".png" or ".jpg" or ".jpeg" or ".gif"))
            {
                throw new NotSupportedException("The wrapper contains additional payloads outside its mod package; explicit component mapping is required.");
            }
        }
        return (path, archive);
    }

    private Dictionary<string, IArchiveEntry> IndexWrapper(IArchive archive, string path, CancellationToken cancellationToken, bool allowRar, long? expectedExpanded = null)
    {
        if (archive.Type is not (SharpCompress.Common.ArchiveType.Zip or SharpCompress.Common.ArchiveType.SevenZip) && !(allowRar && archive.Type == SharpCompress.Common.ArchiveType.Rar))
        {
            throw new NotSupportedException(allowRar ? "Expected an FFIX ZIP, RAR or 7z package." : "Only ZIP and 7z outer wrappers are supported.");
        }
        Dictionary<string, IArchiveEntry> paths = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string> casing = new(StringComparer.OrdinalIgnoreCase);
        double expansionLimit = Math.Max(new FileInfo(path).Length, 1) * (double)limits.ExpansionRatio;
        long expanded = 0;
        foreach (IArchiveEntry entry in archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string relative = SafeRelative(entry.Key ?? "");
            if (!paths.TryAdd(relative, entry) || paths.Count > limits.FileCount || entry.IsEncrypted || entry.LinkTarget is not null || ((entry.Attrib ?? 0) & 0x400) != 0 || (((entry.Attrib ?? 0) >> 16) & 0xf000) == 0xa000)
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
            if (entry.IsDirectory)
            {
                continue;
            }
            expanded = checked(expanded + entry.Size);
            if (entry.Size < 0 || expanded > limits.ExpandedBytes || expanded > expectedExpanded || expanded > expansionLimit)
            {
                throw new InvalidDataException("Archive exceeds the configured expansion limits.");
            }
        }
        if (expectedExpanded is long expected && expanded != expected)
        {
            throw new InvalidDataException("Archive expansion differs from the published size.");
        }
        return paths;
    }

    private void ExtractWrapper(string path, string destination, CancellationToken cancellationToken, long? expectedExpanded = null, bool allowRar = false, InspectionProgress? progress = null)
    {
        using IArchive archive = ArchiveFactory.OpenArchive(path);
        Dictionary<string, IArchiveEntry> index = IndexWrapper(archive, path, cancellationToken, allowRar, expectedExpanded);
        long expanded = index.Values.Where(entry => !entry.IsDirectory).Sum(entry => entry.Size);
        CheckSpace(expanded);
        progress?.Start(ModPackageInspectionStage.Extracting, expanded);
        byte[] buffer = new byte[128 * 1024];
        // Open solid 7z folders once. Seeking to each member separately decodes every preceding member again.
        using SharpCompress.Readers.IReader? reader = archive.Type == SharpCompress.Common.ArchiveType.SevenZip || archive.IsSolid ? archive.ExtractAllEntries() : null;
        using IEnumerator<IArchiveEntry>? entries = reader is null ? archive.Entries.GetEnumerator() : null;
        while (reader?.MoveToNextEntry() ?? entries!.MoveNext())
        {
            cancellationToken.ThrowIfCancellationRequested();
            SharpCompress.Common.IEntry entry = reader?.Entry ?? entries!.Current;
            string relative = SafeRelative(entry.Key ?? "");
            if (!index.Remove(relative, out IArchiveEntry? indexed) || indexed.IsDirectory != entry.IsDirectory || indexed.Size != entry.Size)
            {
                throw new InvalidDataException("Archive contents differ from the directory.");
            }
            string target = Path.Combine(destination, relative.Replace('/', Path.DirectorySeparatorChar));
            if (entry.IsDirectory)
            {
                Directory.CreateDirectory(target);
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using Stream stream = reader is null ? entries!.Current.OpenEntryStream() : reader.OpenEntryStream();
            long actual = CopyBounded(stream, target, cancellationToken, progress, buffer, entry.Size, entry.Crc is long crc ? unchecked((uint)crc) : null);
            if (actual != entry.Size)
            {
                throw new InvalidDataException("Archive entry size does not match its contents.");
            }
        }
        if (index.Values.Any(entry => !entry.IsDirectory))
        {
            throw new InvalidDataException("Archive is missing a declared file.");
        }
    }

    private void ValidateInnerArchive(string path, CancellationToken cancellationToken)
    {
        JunctionArchive archive = new(path);
        if (archive.Entries.Count > limits.FileCount)
        {
            throw new InvalidDataException("Archive exceeds the configured file count limit.");
        }
        long total = 0;
        double expansionLimit = Math.Max(new FileInfo(path).Length, 1) * (double)limits.ExpansionRatio;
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
                if (total > limits.ExpandedBytes || total > expansionLimit)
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

    private long CopyBounded(Stream input, string path, CancellationToken cancellationToken, InspectionProgress? progress, byte[]? buffer = null, long? maximum = null, uint? expectedCrc = null)
    {
        using FileStream output = new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        buffer ??= new byte[128 * 1024];
        long total = 0;
        Crc32? crc = expectedCrc.HasValue ? new Crc32() : null;
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            total = checked(total + read);
            if (total > limits.ExpandedBytes || maximum is long bound && total > bound)
            {
                throw new InvalidDataException("Payload exceeds the configured size limit.");
            }
            crc?.Append(buffer.AsSpan(0, read));
            output.Write(buffer, 0, read);
            progress?.Advance(read);
        }
        if (crc is not null && crc.GetCurrentHashAsUInt32() != expectedCrc)
        {
            throw new InvalidDataException("Archive entry CRC does not match its contents.");
        }
        output.Flush(true);
        return total;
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

    private static string Fingerprint(string path, bool includeSettings, CancellationToken cancellationToken = default, InspectionProgress? progress = null)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[128 * 1024];
        bool directory = Directory.Exists(path);
        IEnumerable<string> files = directory ? SafeFiles(path).Order(StringComparer.OrdinalIgnoreCase) : [path];
        foreach (string file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            EnsureNoLinks(file);
            string relative = directory ? Path.GetRelativePath(path, file).Replace('\\', '/') : "payload";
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
                progress?.Advance(read);
            }
            hash.AppendData(fileHash.GetHashAndReset());
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
