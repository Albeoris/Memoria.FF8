using System.Security.Cryptography;

namespace Memoria.FF8.Mods;

public enum ModFormat
{
    Tonberry,
    Demaster,
    Junction,
    Memoria,
    SeventhHeaven,
    MemoriaIX
}

public enum ModEffectiveStatus
{
    Active,
    Disabled,
    IncompatibleEdition,
    NoUsableEntries,
    ReloadFailure,
    JunctionCompatibilityBlocked
}

public sealed record ModDiagnostic(string Code, string Message, string? PackageId = null, string? RelativePath = null);

public sealed record ModPackage(string Id, string Name, ModFormat Format, bool? ExplicitEnabled, bool RequestedEnabled, ModEffectiveStatus Status, string RootDirectory)
{
    /// <summary>Backing path for content reads. RootDirectory identifies the installation and its editable settings.</summary>
    public string ResourceRoot => BackingPath ?? RootDirectory;
    internal string? BackingPath { get; init; }
    internal (string ModsRoot, string Revision)? DirectBacking { get; init; }
    internal IReadOnlyList<LanguageOfferMetadata>? DiscoveredLanguageOffers { get; init; }
    public bool IsBundled { get; init; }
    public OfficialModComponent? Official { get; init; }
    public bool OfficialAvailable { get; init; }
    public NativeModDescriptor? Descriptor { get; init; }
    public bool IsSettingsGroup { get; init; }
    public bool HasLocalization { get; init; }
    public bool HasFf7Localization { get; init; }
    public string? Ff7SourceLanguage { get; init; }
    public string? Ff7TargetLanguage { get; init; }
    public bool IsLanguageProvider { get; init; }
    public bool HasLighting { get; init; }
    public bool HasFieldScene3D { get; init; }
    public bool FieldScenePresentationOnly { get; init; }
    public bool ModelPresentationOnly { get; init; }
    public bool FieldSpringPresentationOnly { get; init; }
    public bool LocalizationOnly { get; init; }
    public bool TextureContentOnly { get; init; }
    public bool MoviePresentationOnly { get; init; }
    public bool UiAppearanceOnly { get; init; }
    public bool GuardianFormContentOnly { get; init; }
    public bool NativeGameplayContentOnly { get; init; }
    internal bool HasFf7Gameplay { get; init; }
    internal bool HasAdditionalFf8Content { get; init; }
    public int Priority { get; init; }
    public ModCompatibilityState? Compatibility { get; init; }
    internal IReadOnlyList<CompatibilityRelease> PinnedCompatibilityReleases { get; init; } = [];
    internal string? JunctionArchiveSha256 { get; init; }
    internal IReadOnlyList<string> CompatibilityReceiptRoots { get; init; } = [];
    public bool MatchesCatalogEntry(RemoteModEntry entry)
    {
        return Format.IsCatalogPackage() && Format.CatalogSource() == entry.SourceId && JunctionMetadata?.Id == entry.Id;
    }

    public JunctionManifestMetadata? JunctionMetadata { get; init; }
    public IReadOnlyList<JunctionHextDocument> JunctionHextDocuments { get; init; } = [];
    public IReadOnlyList<JunctionHextConflict> JunctionHextConflicts { get; init; } = [];
    internal IReadOnlySet<string> JunctionHextLocalIndeterminateProfiles { get; init; } = System.Collections.Frozen.FrozenSet<string>.Empty;
    public IReadOnlySet<string> JunctionHextIndeterminateProfiles { get; init; } = System.Collections.Frozen.FrozenSet<string>.Empty;

    internal bool IsJunctionHextProfileIndeterminate(string profile)
    {
        return JunctionHextLocalIndeterminateProfiles.Contains(profile) || JunctionHextIndeterminateProfiles.Contains(profile);
    }
}

/// <summary>A seekable, uncompressed payload inside a physical file.</summary>
public sealed record ModFileSegment(string Path, long Offset, long Length);

[Flags]
internal enum ModFileReadOptions
{
    None = 0,
    StreamCopy = 1,
    OpenPhysicalVersion = 2,
    OpenTextureVersion = 4
}

public sealed class ModFile
{
    internal string? JunctionMember { get; init; }
    internal SeventhHeavenCondition? Ff7Condition { get; init; }
    private readonly Func<byte[]>? readBytes;
    private readonly Action<Stream>? copyTo;
    private readonly Func<ModFileSegment?>? resolveFileSegment;
    private readonly bool cacheContent;
    private readonly string? packageRoot;
    private readonly ModRuntime.FileStamp physicalStamp;
    private readonly ModFileReadOptions readOptions;
    private Lazy<byte[]>? content;
    private string? contentSha256;
    private Func<FileStream>? openPhysicalVersion;
    private Func<FileStream>? openTextureVersion;
    private readonly ModTextureContentCache? textureContentCache;
    private ModTextureContentCache.Entry? textureContentEntry;

    public ModFile(string packageId, ModFormat format, string relativePath, long revision, Func<byte[]> readBytes, Action<Stream>? copyTo = null, Func<ModFileSegment?>? resolveFileSegment = null)
        : this(packageId, format, relativePath, revision, readBytes, true, copyTo, resolveFileSegment)
    {
    }

    internal ModFile(string packageId, ModFormat format, string relativePath, long revision, Func<byte[]> readBytes, bool cacheContent, Action<Stream>? copyTo = null, Func<ModFileSegment?>? resolveFileSegment = null)
        : this(packageId, format, relativePath, revision, cacheContent)
    {
        this.readBytes = readBytes;
        this.copyTo = copyTo;
        this.resolveFileSegment = resolveFileSegment;
    }

    internal ModFile(string packageId, ModFormat format, string relativePath, long revision, string packageRoot, string physicalPath, ModRuntime.FileStamp stamp, ModFileReadOptions readOptions, ModTextureContentCache textureContentCache)
        : this(packageId, format, relativePath, revision, cacheContent: true)
    {
        this.packageRoot = packageRoot;
        this.textureContentCache = textureContentCache;
        this.readOptions = readOptions;
        physicalStamp = stamp;
        AbsolutePath = Path.GetFullPath(physicalPath);
    }

    private ModFile(string packageId, ModFormat format, string relativePath, long revision, bool cacheContent)
    {
        PackageId = packageId;
        Format = format;
        RelativePath = ModCatalogSnapshot.NormalizePath(relativePath);
        Revision = revision;
        this.cacheContent = cacheContent;
    }

    public string PackageId { get; }
    public ModFormat Format { get; }
    public string RelativePath { get; }
    public long Revision { get; }
    internal NativeModDescriptor? CompatibilityDescriptor { get; init; }
    internal string? CompatibilityContract { get; init; }
    public TextureLayoutMetadata? TextureLayout { get; init; }
    public string? AbsolutePath { get; init; }
    public Func<FileStream>? OpenPhysicalVersion
    {
        get => GetVersionOpener(ref openPhysicalVersion, ModFileReadOptions.OpenPhysicalVersion);
        init => openPhysicalVersion = value;
    }
    internal Func<FileStream>? OpenTextureVersion
    {
        get => GetVersionOpener(ref openTextureVersion, ModFileReadOptions.OpenTextureVersion);
        init => openTextureVersion = value;
    }
    /// <summary>Physical metadata version, retained when an explicit retry changes the read revision.</summary>
    public (long Length, long Modified)? ContentStamp { get; init; }

    internal string ContentSha256 => LazyInitializer.EnsureInitialized(ref contentSha256, () => Convert.ToHexString(SHA256.HashData(ReadTextureContent().Span)));

    public ModFileSegment? ResolveFileSegment()
    {
        return resolveFileSegment?.Invoke();
    }

    public byte[] ReadBytes()
    {
        return ReadContent().ToArray();
    }

    internal ReadOnlyMemory<byte> ReadTextureContent()
    {
        if (textureContentCache is not null && Volatile.Read(ref content)?.IsValueCreated != true)
        {
            return ReadSnapshotContent();
        }
        // Decoders can borrow an owned snapshot. An uncached callback can supply its own mutable buffer.
        return cacheContent ? ReadContent() : ReadBytes();
    }

    public void CopyTo(Stream destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (copyTo is not null)
        {
            copyTo(destination);
        }
        else if ((readOptions & ModFileReadOptions.StreamCopy) != 0)
        {
            ModRuntime.CopyFileVersion(packageRoot!, AbsolutePath!, physicalStamp, destination);
        }
        else
        {
            destination.Write(ReadContent());
        }
    }

    private byte[] ReadContent()
    {
        if (!cacheContent)
        {
            return readBytes!();
        }
        Lazy<byte[]>? cached = Volatile.Read(ref content);
        if (cached is null)
        {
            var unread = new Lazy<byte[]>(ReadSnapshotContent, LazyThreadSafetyMode.ExecutionAndPublication);
            cached = Interlocked.CompareExchange(ref content, unread, null) ?? unread;
        }
        return cached.Value;
    }

    private byte[] ReadSnapshotContent()
    {
        if (textureContentCache is null)
        {
            return ReadOwnedContent();
        }
        ModTextureContentCache.Entry entry = LazyInitializer.EnsureInitialized(ref textureContentEntry, () => new(Revision));
        return textureContentCache.Read(entry, ReadOwnedContent);
    }

    private byte[] ReadOwnedContent()
    {
        // A callback can retain its original array. A physical read returns an exclusively owned buffer.
        return packageRoot is null ? readBytes!().ToArray() : ModRuntime.ReadVersion(packageRoot, AbsolutePath!, physicalStamp);
    }

    private Func<FileStream>? GetVersionOpener(ref Func<FileStream>? opener, ModFileReadOptions option)
    {
        Func<FileStream>? current = Volatile.Read(ref opener);
        if (current is not null || (readOptions & option) == 0)
        {
            return current;
        }
        Func<FileStream> open = () => ModRuntime.OpenFileVersion(packageRoot!, AbsolutePath!, physicalStamp);
        return Interlocked.CompareExchange(ref opener, open, null) ?? open;
    }
}
