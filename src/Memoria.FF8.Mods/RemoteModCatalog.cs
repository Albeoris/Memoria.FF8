using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Memoria.FF8.Mods;

public static class ModCatalogSource
{
    public const string SeventhHeavenLabel = "7th Heaven · FFVII";
    private static readonly ModCatalogScope Ff7 = new(ModCatalogGame.Ff7, null);
    private static readonly ModCatalogScope Ff8 = new(ModCatalogGame.Ff8, null);
    private static readonly HashSet<string> Ff7Aliases = new(StringComparer.OrdinalIgnoreCase) { "FF7", "FF 7", "FFVII", "FF VII", "Final Fantasy VII", "Final Fantasy 7" };
    private static readonly HashSet<string> SeventhHeavenAliases = new(StringComparer.OrdinalIgnoreCase) { "7th Heaven", "7thHeaven", "Seventh Heaven", "SeventhHeaven", "7H", SeventhHeavenCatalog.SourceId };
    private static readonly HashSet<string> Ff8Aliases = new(StringComparer.OrdinalIgnoreCase) { "FF8", "FF 8", "FFVIII", "FF VIII", "Final Fantasy VIII", "Final Fantasy 8" };
    private static readonly HashSet<string> JunctionAliases = new(StringComparer.OrdinalIgnoreCase) { "Junction VIII", "Junction 8", "Junction", RemoteModCatalogAdapter.SourceId };

    public static string Label(string sourceId) => sourceId switch
    {
        Ff9ModCatalog.SourceId => "Memoria · FFIX",
        SeventhHeavenCatalog.SourceId => SeventhHeavenLabel,
        RemoteModCatalogAdapter.SourceId => "Junction VIII · FFVIII",
        OfficialModCatalog.SourceId => "Memoria",
        _ => sourceId
    };

    public static string FormatLabel(ModFormat format) => format == ModFormat.SeventhHeaven ? SeventhHeavenLabel : format.ToString();

    public static string ListName(string name, RemoteModEntry? entry, ModPackage? installed = null) => IsSeventhHeaven(entry, installed) ? "FFVII · " + name : name;

    public static bool MatchesSearch(string query, string text, RemoteModEntry? entry, ModPackage? installed = null)
    {
        if (SeventhHeavenAliases.Contains(query))
        {
            return IsSeventhHeaven(entry, installed);
        }
        if (Ff7Aliases.Contains(query))
        {
            return installed is not null ? Ff7.Includes(installed) : entry is not null && Ff7.Includes(entry);
        }
        if (Ff8Aliases.Contains(query))
        {
            return installed is not null ? Ff8.Includes(installed) : entry is not null && Ff8.Includes(entry);
        }
        if (JunctionAliases.Contains(query))
        {
            return entry?.SourceId == RemoteModCatalogAdapter.SourceId || installed?.Format == ModFormat.Junction;
        }
        return text.Contains(query, StringComparison.OrdinalIgnoreCase)
            || string.Equals(entry?.SourceId, query, StringComparison.OrdinalIgnoreCase)
            || entry?.Official is not null && "Memoria".Equals(query, StringComparison.OrdinalIgnoreCase);
    }

    public static (string Extension, string Directory) ManualInstallation(string sourceId)
    {
        ModFormat format = CatalogPackageFormat.FormatFor(sourceId);
        return (format.ArchiveExtension(), "Mods/" + format);
    }

    private static bool IsSeventhHeaven(RemoteModEntry? entry, ModPackage? installed) => entry?.SourceId == SeventhHeavenCatalog.SourceId || installed?.Format == ModFormat.SeventhHeaven;
}

public sealed record RemoteModEntry(string SourceId, Guid Id, string Name, string Version)
{
    public string? SingleFileDestination { get; init; }
    public string? InstallationName { get; init; }
    public int Priority { get; init; }
    public OfficialModComponent? Official { get; init; }
    public string? CompatibilityError { get; init; }
    public bool IsStale { get; init; }
    public string Author { get; init; } = "";
    public string MetaVersion { get; init; } = "";
    public string Category { get; init; } = "";
    public string Description { get; init; } = "";
    public IReadOnlyList<string> Links { get; init; } = Array.Empty<string>();
    public string Edition { get; init; } = "All";
    public string Language { get; init; } = "English (catalog default)";
    public string ReleaseNotes { get; init; } = "";
    public string PublishedSize { get; init; } = "";
    public string PreviewUrl { get; init; } = "";
    public string Requirements { get; init; } = "";
    public string UnsupportedMetadata { get; init; } = "";
    public IReadOnlyList<string> Tags { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> GameLanguages { get; init; } = Array.Empty<string>();
    [System.Text.Json.Serialization.JsonIgnore]
    internal IReadOnlyList<LanguageOfferMetadata>? ProjectedLanguageOffers { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<LanguageOfferMetadata> LanguageOffers => ProjectedLanguageOffers ?? Official?.LanguageOffers ?? [];
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<OfficialModComponent> RequiredLanguagePackages { get; init; } = [];

    public int? CompareVersion(string other) => Version == other ? 0 : SourceId is OfficialModCatalog.SourceId or Ff9ModCatalog.SourceId
        ? NuGet.Versioning.NuGetVersion.TryParse(Version, out var current) && NuGet.Versioning.NuGetVersion.TryParse(other, out var previous) ? current.CompareTo(previous) : null
        : CompareRelease(Version, other);

    internal bool IsSameDownload(RemoteModEntry other) => SingleFileDestination == other.SingleFileDestination && Links.SequenceEqual(other.Links) && Official?.Latest?.Artifact == other.Official?.Latest?.Artifact;

    internal bool IsSameRelease(RemoteModEntry other) => SourceId == other.SourceId && Id == other.Id && Version == other.Version && IsSameDownload(other);

    public static int? CompareRelease(string left, string right)
    {
        return decimal.TryParse(left, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal a) && decimal.TryParse(right, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal b) ? a.CompareTo(b) : null;
    }
}

public sealed record RemoteCatalogSnapshot(IReadOnlyList<RemoteModEntry> Entries, DateTimeOffset? FetchedAt, bool IsRefreshing, bool IsStale, string? Error)
{
    public DateTimeOffset? LastValidatedAt { get; init; }
    internal IReadOnlySet<(string Source, Guid Id)>? Unvalidated { get; init; }

    public bool RequiresValidation(RemoteModEntry entry) => entry.SourceId != OfficialModCatalog.SourceId && (Unvalidated?.Contains((entry.SourceId, entry.Id)) ?? IsStale);
}

/// <summary>Reads Junction VIII and 7th Heaven metadata. Catalog estimates are never transfer byte totals.</summary>
public static class RemoteModCatalogAdapter
{
    public const string SourceId = "junction-viii";
    public static Uri DefaultFeed { get; } = new("https://codeload.github.com/tsunamods-codes/Junction-VIII-Catalogs/zip/refs/heads/master");
    public const int MaximumCatalogBytes = 16 * 1024 * 1024;
    public const int MaximumDocumentBytes = 2 * 1024 * 1024;

    public static IReadOnlyList<RemoteModEntry> Parse(byte[] data) => Parse(data, out _);

    public static IReadOnlyList<RemoteModEntry> Parse(byte[] data, out int rejectedCount, IReadOnlyList<RemoteModEntry>? previous = null) => Parse(data, SourceId, out rejectedCount, previous);

    internal static IReadOnlyList<RemoteModEntry> Parse(byte[] data, string sourceId, out int rejectedCount, IReadOnlyList<RemoteModEntry>? previous)
    {
        if (sourceId == Ff9ModCatalog.SourceId)
        {
            return Ff9ModCatalog.Parse(data, out rejectedCount);
        }
        if (data.Length > MaximumCatalogBytes)
        {
            throw new InvalidDataException("Catalog exceeds its size limit.");
        }
        List<RemoteModEntry> entries = [];
        int rejected = 0;
        if (data.Length >= 2 && data[0] == 'P' && data[1] == 'K')
        {
            using ZipArchive archive = new(new MemoryStream(data), ZipArchiveMode.Read);
            long expanded = 0;
            foreach (ZipArchiveEntry item in archive.Entries.Where(item => item.FullName.Contains("/mods/", StringComparison.Ordinal) && item.FullName.EndsWith("/mod.xml", StringComparison.Ordinal)).OrderBy(item => item.FullName, StringComparer.Ordinal))
            {
                expanded += item.Length;
                if (item.Length > MaximumDocumentBytes || expanded > MaximumCatalogBytes)
                {
                    throw new InvalidDataException("Catalog document expansion exceeds its limit.");
                }
                using Stream stream = item.Open();
                ReadDocument(stream, sourceId, entries, ref rejected, previous);
            }
            if (entries.Count == 0)
            {
                throw new InvalidDataException("Catalog archive contains no valid mod documents.");
            }
        }
        else
        {
            using MemoryStream stream = new(data);
            ReadDocument(stream, sourceId, entries, ref rejected, previous);
        }
        if (rejected > 0 && entries.All(entry => entry.IsStale))
        {
            throw new InvalidDataException("Every catalog entry was rejected.");
        }
        if (entries.Select(entry => entry.Id).Distinct().Count() != entries.Count)
        {
            throw new InvalidDataException("Catalog contains duplicate mod identities.");
        }
        rejectedCount = rejected;
        return Array.AsReadOnly(entries.OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase).ToArray());
    }

    private static void ReadDocument(Stream stream, string sourceId, List<RemoteModEntry> entries, ref int rejected, IReadOnlyList<RemoteModEntry>? previous)
    {
        using XmlReader reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaximumDocumentBytes });
        XElement root = XDocument.Load(reader).Root ?? throw new InvalidDataException("Catalog has no root.");
        if (root.Name.Namespace != XNamespace.None || (root.Name.LocalName != "Mod" && root.Name.LocalName != "Catalog"))
        {
            throw new InvalidDataException("Catalog schema is unsupported.");
        }
        IEnumerable<XElement> mods = root.Name == "Mod" ? [root] : root.Element("Mods")?.Elements("Mod") ?? throw new InvalidDataException("Catalog is missing its Mods collection.");
        foreach (XElement mod in mods)
        {
            string Read(string name) => mod.Element(name)?.Value.Trim() ?? "";
            string ReleaseRead(string name) => mod.Element("LatestVersion")?.Element(name)?.Value.Trim() ?? Read(name);
            XElement? release = mod.Element("LatestVersion");
            string name = Read("Name");
            string version = release?.Element("Version")?.Value.Trim() ?? "";
            string[] links = release?.Elements("Link").Select(link => link.Value.Trim()).Where(link => link.Length > 0).ToArray() ?? [];
            bool validId = Guid.TryParse(Read("ID"), out Guid id);
            if (!validId || name.Length == 0 || version.Length == 0 || version.Length > 64 || links.Length == 0 || links.Length > 16 || links.Any(link => link.Length > 4096))
            {
                rejected++;
                if (validId && previous?.FirstOrDefault(entry => entry.Id == id && entry.SourceId == sourceId) is RemoteModEntry old)
                {
                    entries.Add(old with { IsStale = true });
                }
                continue;
            }
            bool seventhHeaven = sourceId == SeventhHeavenCatalog.SourceId;
            string[] languages = seventhHeaven
                ? mod.Elements("GameLanguage").SelectMany(element => SplitLanguages(element.Value)).Select(code => code.ToUpperInvariant()).Distinct(StringComparer.Ordinal).ToArray()
                : SplitLanguages(ReleaseRead("GameLanguage"));
            string language = seventhHeaven && languages.Length > 0 ? string.Join(", ", languages) : ReleaseRead("Language");
            string size = release?.Element("DownloadSize")?.Value.Trim() ?? "";
            if (seventhHeaven && long.TryParse(size, NumberStyles.None, CultureInfo.InvariantCulture, out _))
            {
                size += " KB";
            }
            entries.Add(new(sourceId, id, Limit(name, 256), version)
            {
                Author = Limit(Read("Author"), 256), MetaVersion = Limit(Read("MetaVersion"), 64), Category = Limit(Read("Category"), 128), Description = PlainText(Read("Description")), Links = Array.AsReadOnly(links),
                Edition = ReleaseRead("CompatibleGameVersions") is { Length: > 0 } edition ? Limit(edition, 128) : "All", Language = language.Length > 0 ? Limit(language, 128) : "English (catalog default)",
                Tags = Array.AsReadOnly((mod.Element("Tags")?.Elements("string") ?? []).Select(tag => Limit(tag.Value.Trim(), 64)).Where(tag => tag.Length > 0).Distinct(StringComparer.Ordinal).Take(128).ToArray()),
                GameLanguages = Array.AsReadOnly(languages),
                ReleaseNotes = PlainText(release?.Element("ReleaseNotes")?.Value ?? ""), PublishedSize = Limit(size, 128), PreviewUrl = ReleaseRead("PreviewImage") is { Length: <= 4096 } preview ? preview : "",
                Requirements = Limit(string.Concat(mod.Elements().Where(element => element.Name == "Requirements" || element.Name == "Requirement").Select(element => element.ToString(SaveOptions.DisableFormatting))), 32768),
                UnsupportedMetadata = Limit(string.Join(", ", mod.Descendants().Where(element => element.Name.LocalName is "Patch" or "Patches" or "ExtractInto" or "ExtractFiles" or "ExtractSubFolder" or "ApplyPatch" or "InstallCode" or "InstallScript" or "Execute" || element.Attributes().Any(attribute => attribute.Name.LocalName.Equals("critical", StringComparison.OrdinalIgnoreCase) && attribute.Value.Equals("true", StringComparison.OrdinalIgnoreCase))).Select(element => element.Name.LocalName).Distinct()), 4096)
            });
        }
    }

    private static string[] SplitLanguages(string value) => value.Split([',', ';', ' '], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private static string Limit(string value, int length) => value.Length > length ? value[..length] : value;

    private static string PlainText(string value)
    {
        string decoded = WebUtility.HtmlDecode(Limit(value, 32768));
        StringBuilder result = new(decoded.Length);
        bool tag = false;
        foreach (char character in decoded)
        {
            if (character == '<')
            {
                tag = true;
                continue;
            }
            if (character == '>' && tag)
            {
                tag = false;
                result.Append(' ');
                continue;
            }
            if (!tag)
            {
                result.Append(character);
            }
        }
        return result.ToString().Trim();
    }
}

public sealed class RemoteModCatalogCoordinator : IDisposable
{
    private static readonly RemoteCatalogFeed Junction = new("Junction VIII", RemoteModCatalogAdapter.SourceId, "catalog", RemoteModCatalogAdapter.DefaultFeed);
    private static readonly RemoteCatalogFeed Qhimm = new("7th Heaven · Qhimm", SeventhHeavenCatalog.SourceId, "catalog-qhimm", SeventhHeavenCatalog.QhimmFeed);
    private static readonly RemoteCatalogFeed Sega = new("7th Heaven · Sega", SeventhHeavenCatalog.SourceId, "catalog-sega", SeventhHeavenCatalog.SegaFeed);
    private readonly RemoteCatalogSubscription[] subscriptions;
    private readonly HttpClient? ownedClient;
    private readonly Lock snapshotLock = new();
    private readonly RemoteCatalogSnapshot[] published;
    private RemoteCatalogSnapshot? combined;

    public RemoteModCatalogCoordinator(string cacheDirectory, HttpClient? client = null, bool includeJunction = true, bool includeSeventhHeaven = true, bool includeFf9 = false)
    {
        string directory = Path.GetFullPath(cacheDirectory);
        client ??= ownedClient = ModDownloadTransport.CreateClient();
        List<RemoteCatalogSubscription> selected = [];
        if (includeJunction)
        {
            selected.Add(new(Junction, directory, client));
        }
        if (includeSeventhHeaven)
        {
            selected.Add(new(Qhimm, directory, client));
            selected.Add(new(Sega, directory, client));
        }
        if (includeFf9)
        {
            selected.Add(new(new RemoteCatalogFeed("Memoria · FFIX", Ff9ModCatalog.SourceId, "catalog-ffix", Ff9ModCatalog.Feed), directory, client));
        }
        subscriptions = selected.ToArray();
        published = new RemoteCatalogSnapshot[subscriptions.Length];
    }

    public RemoteCatalogSnapshot Snapshot
    {
        get
        {
            lock (snapshotLock)
            {
                for (int i = 0; i < subscriptions.Length; i++)
                {
                    RemoteCatalogSnapshot current = subscriptions[i].Snapshot;
                    if (!ReferenceEquals(current, published[i]))
                    {
                        published[i] = current;
                        combined = null;
                    }
                }
                return combined ??= Combine();
            }
        }
    }

    private RemoteCatalogSnapshot Combine()
    {
        Dictionary<(string Source, Guid Id), RemoteModEntry> selected = [];
        HashSet<(string Source, Guid Id)> unvalidated = [];
        List<string> errors = [];
        for (int i = 0; i < published.Length; i++)
        {
            RemoteCatalogSnapshot current = published[i];
            if (current.Error is not null)
            {
                errors.Add($"{subscriptions[i].Name}: {current.Error}");
            }
            foreach (RemoteModEntry entry in current.Entries)
            {
                var key = (entry.SourceId, entry.Id);
                if (selected.TryGetValue(key, out RemoteModEntry? previous) && !Prefer(entry, current.IsStale, previous, unvalidated.Contains(key)))
                {
                    continue;
                }
                selected[key] = entry;
                if (current.IsStale)
                {
                    unvalidated.Add(key);
                }
                else
                {
                    unvalidated.Remove(key);
                }
            }
        }
        RemoteModEntry[] entries = selected.Values.OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        return new(Array.AsReadOnly(entries), published.Max(state => state.FetchedAt), published.Any(state => state.IsRefreshing), published.Any(state => state.IsStale), errors.Count == 0 ? null : string.Join(" ", errors))
        {
            LastValidatedAt = published.Max(state => state.LastValidatedAt),
            Unvalidated = unvalidated
        };
    }

    private static bool Prefer(RemoteModEntry candidate, bool candidateStale, RemoteModEntry previous, bool previousStale)
    {
        if (candidate.IsStale != previous.IsStale)
        {
            return !candidate.IsStale;
        }
        if (candidateStale != previousStale)
        {
            return !candidateStale;
        }
        int? version = candidate.CompareVersion(previous.Version);
        return version > 0 || version == 0 && RemoteModEntry.CompareRelease(candidate.MetaVersion, previous.MetaVersion) > 0;
    }

    public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.WhenAll(subscriptions.Select(item => item.InitializeAsync(cancellationToken)));

    public Task RefreshAsync(CancellationToken cancellationToken = default) => Task.WhenAll(subscriptions.Select(item => item.RefreshAsync(cancellationToken)));

    internal Task ObservePublishedCacheAsync(CancellationToken cancellationToken) => Task.WhenAll(subscriptions.Select(item => item.ObservePublishedCacheAsync(cancellationToken)));

    /// <summary>Identifies data the next successful catalog refresh can recreate.</summary>
    public static bool IsRebuildableCacheFile(string name) => Junction.Owns(name) || Qhimm.Owns(name) || Sega.Owns(name);

    public void Dispose() => ownedClient?.Dispose();
}

internal sealed record RemoteCatalogFeed(string Name, string SourceId, string CacheName, Uri Uri)
{
    private const int DigestLength = SHA256.HashSizeInBytes * 2;
    public string MetadataFile => CacheName + ".json";
    public string RawFile(string digest) => CacheName + "-" + digest + ".raw";
    public bool Owns(string name) => name == MetadataFile || IsOwnedRaw(name);

    public bool IsOwnedRaw(string name) => SourceId == RemoteModCatalogAdapter.SourceId && name == "catalog.raw" ||
        name.Length == CacheName.Length + 1 + DigestLength + ".raw".Length && name.StartsWith(CacheName + "-", StringComparison.Ordinal) && name.EndsWith(".raw", StringComparison.Ordinal) && !name.AsSpan(CacheName.Length + 1, DigestLength).ContainsAnyExcept("0123456789abcdefABCDEF");
}

internal sealed class RemoteCatalogSubscription(RemoteCatalogFeed feed, string cacheDirectory, HttpClient client)
{
    private sealed record CacheMetadata(int SchemaVersion, string RawFile, string RawSha256, DateTimeOffset? FetchedAt, DateTimeOffset LastValidatedAt, string? ETag, DateTimeOffset? LastModified, IReadOnlyList<RemoteModEntry> Entries);
    private const int MaximumMetadataBytes = 8 * 1024 * 1024;
    private readonly SemaphoreSlim gate = new(1);
    private CacheMetadata? metadata;
    private string? lastGoodRawFile;
    private DateTime observedMetadataWrite;
    private string MetadataPath => Path.Combine(cacheDirectory, feed.MetadataFile);
    private RemoteCatalogSnapshot snapshot = new(Array.Empty<RemoteModEntry>(), null, false, true, null);
    public RemoteCatalogSnapshot Snapshot => Volatile.Read(ref snapshot);
    public string Name => feed.Name;

    public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.Run(async () =>
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            string metadataPath = MetadataPath;
            if (File.Exists(metadataPath))
            {
                try
                {
                    await LoadPublishedCacheAsync(cancellationToken, isStartup: true);
                    return;
                }
                catch (Exception error) when (error is IOException or XmlException or JsonException or InvalidDataException or ArgumentException)
                {
                    // Raw generations remain independently reparsable if normalized metadata is incompatible.
                }
            }
            if (Directory.Exists(cacheDirectory))
            {
                foreach (string path in Directory.EnumerateFiles(cacheDirectory, "*.raw").Where(path => feed.IsOwnedRaw(Path.GetFileName(path))).OrderByDescending(File.GetLastWriteTimeUtc).Take(3))
                {
                    try
                    {
                        byte[] raw = await ReadRawAsync(Path.GetFileName(path), cancellationToken);
                        IReadOnlyList<RemoteModEntry> entries = RemoteModCatalogAdapter.Parse(raw, feed.SourceId, out _, null);
                        lastGoodRawFile = Path.GetFileName(path);
                        snapshot = new(entries, null, false, true, "Cached catalog loaded; its last successful validation time is unknown.");
                        return;
                    }
                    catch (Exception error) when (error is IOException or XmlException or InvalidDataException)
                    {
                    }
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            snapshot = snapshot with { Error = "The cached catalog could not be read. Refresh to try again." };
        }
        finally
        {
            gate.Release();
        }
    }, cancellationToken);

    internal async Task ObservePublishedCacheAsync(CancellationToken cancellationToken)
    {
        if (!await gate.WaitAsync(0, cancellationToken))
        {
            return;
        }
        try
        {
            if (File.Exists(MetadataPath) && File.GetLastWriteTimeUtc(MetadataPath) > observedMetadataWrite)
            {
                await LoadPublishedCacheAsync(cancellationToken, isStartup: false);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or XmlException or JsonException or InvalidDataException or ArgumentException)
        {
            // A concurrent publication, a cache eviction or a damaged cache can retry on the next poll.
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task LoadPublishedCacheAsync(CancellationToken cancellationToken, bool isStartup)
    {
        string path = MetadataPath;
        DateTime writeTime = File.GetLastWriteTimeUtc(path);
        using FileStream file = new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (file.Length > MaximumMetadataBytes)
        {
            throw new InvalidDataException("Catalog metadata exceeds its size limit.");
        }
        CacheMetadata saved = await JsonSerializer.DeserializeAsync<CacheMetadata>(file, cancellationToken: cancellationToken) ?? throw new InvalidDataException("Catalog metadata is empty.");
        if (saved.SchemaVersion != 1 || string.IsNullOrEmpty(saved.RawSha256) || saved.RawSha256.Length != 64 || !saved.RawSha256.All(Uri.IsHexDigit) || saved.RawFile != feed.RawFile(saved.RawSha256) || saved.Entries == null || saved.Entries.Any(entry => entry is null || entry.SourceId != feed.SourceId) || saved.LastValidatedAt == default)
        {
            throw new InvalidDataException("Catalog metadata schema is unsupported.");
        }
        if (isStartup || saved.LastValidatedAt > snapshot.LastValidatedAt || snapshot.LastValidatedAt is null)
        {
            byte[] raw = await ReadRawAsync(saved.RawFile, cancellationToken);
            if (!Digest(raw).Equals(saved.RawSha256, StringComparison.Ordinal))
            {
                throw new InvalidDataException("Catalog cache identity does not match.");
            }
            IReadOnlyList<RemoteModEntry> entries = RemoteModCatalogAdapter.Parse(raw, feed.SourceId, out int rejected, saved.Entries);
            metadata = saved;
            lastGoodRawFile = saved.RawFile;
            snapshot = new(entries, saved.FetchedAt, false, isStartup, RejectionMessage(rejected, entries)) { LastValidatedAt = saved.LastValidatedAt };
        }
        observedMetadataWrite = writeTime;
    }

    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (!await gate.WaitAsync(0, cancellationToken))
        {
            return;
        }
        snapshot = snapshot with { IsRefreshing = true };
        try
        {
            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            Directory.CreateDirectory(cacheDirectory);
            using FileStream? cacheLock = await OfficialModCatalog.AcquireCacheLock(Path.Combine(cacheDirectory, feed.CacheName + ".lock"), timeout.Token);
            if (cacheLock is null)
            {
                snapshot = snapshot with { IsRefreshing = false };
                return;
            }
            string metadataPath = MetadataPath;
            string? publishedRawFile = null;
            if (File.Exists(metadataPath) && new FileInfo(metadataPath).Length <= MaximumMetadataBytes)
            {
                try
                {
                    publishedRawFile = JsonSerializer.Deserialize<CacheMetadata>(await File.ReadAllBytesAsync(metadataPath, timeout.Token))?.RawFile;
                    if (metadata?.RawFile != publishedRawFile)
                    {
                        metadata = null;
                    }
                }
                catch (JsonException)
                {
                }
            }
            bool conditional = metadata != null;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                using HttpResponseMessage response = await ModDownloadTransport.OpenAsync(client, feed.Uri, null, null, false, timeout.Token, conditional ? metadata?.ETag : null, conditional ? metadata?.LastModified : null);
                if (response.StatusCode == HttpStatusCode.NotModified)
                {
                    bool valid = false;
                    if (conditional && metadata != null)
                    {
                        try
                        {
                            valid = Digest(await ReadRawAsync(metadata.RawFile, timeout.Token)) == metadata.RawSha256;
                        }
                        catch (IOException)
                        {
                        }
                    }
                    if (!valid)
                    {
                        conditional = false;
                        if (attempt == 0)
                        {
                            continue;
                        }
                        throw new InvalidDataException("The server returned an unchanged catalog without a valid local cache.");
                    }
                    CacheMetadata updated = metadata! with { LastValidatedAt = DateTimeOffset.UtcNow, ETag = response.Headers.ETag?.ToString() ?? metadata!.ETag, LastModified = response.Content.Headers.LastModified ?? metadata!.LastModified };
                    await SaveMetadataAsync(updated, timeout.Token);
                    metadata = updated;
                    snapshot = snapshot with { IsRefreshing = false, IsStale = false, LastValidatedAt = updated.LastValidatedAt, Error = snapshot.Entries.Any(entry => entry.IsStale) ? "Some catalog entries retain previous metadata as stale." : null };
                    return;
                }
                response.EnsureSuccessStatusCode();
                if (response.StatusCode != HttpStatusCode.OK || response.Content.Headers.ContentEncoding.Count > 0 || response.Content.Headers.ContentLength > RemoteModCatalogAdapter.MaximumCatalogBytes)
                {
                    throw new InvalidDataException("Catalog response metadata is unsupported.");
                }
                using Stream body = await response.Content.ReadAsStreamAsync(timeout.Token);
                using MemoryStream buffer = new();
                byte[] chunk = new byte[65536];
                int count;
                while ((count = await body.ReadAsync(chunk, timeout.Token)) > 0)
                {
                    if (buffer.Length + count > RemoteModCatalogAdapter.MaximumCatalogBytes)
                    {
                        throw new InvalidDataException("Catalog exceeds its size limit.");
                    }
                    buffer.Write(chunk, 0, count);
                }
                byte[] raw = buffer.ToArray();
                int rejected = 0;
                IReadOnlyList<RemoteModEntry> candidate = await Task.Run(() => RemoteModCatalogAdapter.Parse(raw, feed.SourceId, out rejected, snapshot.Entries), timeout.Token);
                string digest = Digest(raw);
                string rawFile = feed.RawFile(digest);
                // Content-addressed raw generations are written before the atomic metadata pointer changes.
                // An interruption leaves the preceding metadata and raw generation usable.
                await WriteAtomicAsync(Path.Combine(cacheDirectory, rawFile), raw, timeout.Token);
                DateTimeOffset now = DateTimeOffset.UtcNow;
                CacheMetadata next = new(1, rawFile, digest, now, now, response.Headers.ETag?.ToString(), response.Content.Headers.LastModified, candidate);
                await SaveMetadataAsync(next, timeout.Token);
                metadata = next;
                snapshot = new(candidate, now, false, false, RejectionMessage(rejected, candidate)) { LastValidatedAt = now };
                PruneRawGenerations(rawFile, publishedRawFile, lastGoodRawFile);
                lastGoodRawFile = rawFile;
                return;
            }
        }
        catch (Exception error) when (error is HttpRequestException or IOException or UnauthorizedAccessException or XmlException or JsonException or InvalidDataException or OperationCanceledException)
        {
            string message = snapshot.Entries.Count == 0 ? "Catalog unavailable. Retry Refresh." : "Catalog unavailable. Showing the last saved entries.";
            snapshot = snapshot with { IsRefreshing = false, IsStale = true, Error = message };
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<byte[]> ReadRawAsync(string file, CancellationToken token)
    {
        string path = Path.Combine(cacheDirectory, file);
        using FileStream input = new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 65536, FileOptions.Asynchronous);
        if (input.Length > RemoteModCatalogAdapter.MaximumCatalogBytes)
        {
            throw new InvalidDataException("Cached catalog exceeds its size limit.");
        }
        byte[] raw = new byte[input.Length];
        await input.ReadExactlyAsync(raw, token);
        return raw;
    }

    private void PruneRawGenerations(string current, string? previouslyPublished, string? lastKnown)
    {
        try
        {
            foreach (string path in Directory.EnumerateFiles(cacheDirectory, "*.raw"))
            {
                string file = Path.GetFileName(path);
                if (feed.IsOwnedRaw(file) && file != current && file != previouslyPublished && file != lastKnown)
                {
                    File.Delete(path);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A cache reader may still have the older generation open. A later refresh can remove it.
        }
    }

    private async Task SaveMetadataAsync(CacheMetadata value, CancellationToken token)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(value);
        if (bytes.Length > MaximumMetadataBytes)
        {
            throw new InvalidDataException("Catalog metadata exceeds its size limit.");
        }
        await WriteAtomicAsync(MetadataPath, bytes, token);
    }

    private static async Task WriteAtomicAsync(string path, byte[] data, CancellationToken token)
    {
        string temporary = path + ".writing-" + Guid.NewGuid().ToString("N");
        try
        {
            using (FileStream output = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await output.WriteAsync(data, token);
                await output.FlushAsync(token);
                output.Flush(true);
            }
            ModPackageInstaller.PublishAtomicFile(temporary, path);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static string Digest(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
    private static string? RejectionMessage(int rejected, IReadOnlyList<RemoteModEntry> entries) => rejected > 0 ? $"{rejected} invalid catalog entries; {entries.Count(entry => entry.IsStale)} previous records retained as stale." : null;
}
