using System.Text.Json;
using System.Text.Json.Serialization;
using NuGet.Versioning;

namespace Memoria.FF8.Mods;

public sealed record CompatibilityParent(string Format, Guid Id, string VersionRange);

public sealed record CompatibilitySection(string Id, string? WriteFingerprint, string? DirectiveFingerprint, JunctionHextContext Context);

public sealed record CompatibilitySourceProfile(string Id, IReadOnlyList<string> HextSha256, IReadOnlyDictionary<string, string> LibrarySha256, IReadOnlyList<Guid> SubstitutedRequirements);

public sealed record CompatibilityProfileAdmission(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ParentArchiveSha256,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<Guid>? SubstitutedRequirements)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<CompatibilitySourceProfile>? SourceProfiles { get; init; }
}

public sealed record CompatibilityRelease(string Id, string Kind, OfficialModTarget Target, CompatibilityParent Parent, string TargetProfile, string ExecutableSha256, string ManifestSha256, string FingerprintFormat, IReadOnlyList<string> RequiredCapabilities, IReadOnlyList<CompatibilitySection> Sections, OfficialModRelease Latest)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CompatibilityProfileAdmission? ProfileAdmission { get; init; }

    internal RemoteModEntry ToEntry()
    {
        OfficialModComponent component = new(Id, "Compatibility", NativeModDescriptor.RuntimeId(Id), Id, Id, Id, "Compatibility", "memoria-native", "download", false, Target, Latest) { Kind = Kind };
        return component.ToEntry();
    }
}

public sealed record CompatibilityCatalogSnapshot(long Revision, IReadOnlyList<CompatibilityRelease> Components, DateTimeOffset? ValidatedAt, string? Error = null);

public static partial class OfficialModCatalog
{
    private sealed record CompatibilityIndex(int SchemaVersion, string SourceId, long Revision, DateTimeOffset PublishedAt, IReadOnlyList<CompatibilityRelease> Components);
    internal static JsonSerializerOptions CompatibilityJson { get; } = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false
    };
    private const string CompatibilityIndexName = "compatibility-v2.json";
    private const string LegacyIndexName = "compatibility-v1.json";
    public static Uri CompatibilityFeed => new(Feed, CompatibilityIndexName);

    public static CompatibilityCatalogSnapshot ParseCompatibility(byte[] bytes, DateTimeOffset? validatedAt = null)
    {
        if (bytes.Length > MaximumBytes)
        {
            throw new InvalidDataException("The compatibility index exceeds its size limit.");
        }
        CompatibilityIndex? index = JsonSerializer.Deserialize<CompatibilityIndex>(bytes, CompatibilityJson);
        if (index is null || index.SchemaVersion != 1 || index.SourceId != SourceId || index.Revision < 1 || index.PublishedAt == default || index.Components is not { Count: <= 256 })
        {
            throw new InvalidDataException("The compatibility index requires a supported schema and revision.");
        }
        HashSet<(string, NuGetVersion)> releases = [];
        foreach (CompatibilityRelease release in index.Components)
        {
            ValidateCompatibilityRelease(release);
            if (!releases.Add((release.Id, NuGetVersion.Parse(release.Latest.Version))))
            {
                throw new InvalidDataException("The compatibility index contains a duplicate release.");
            }
        }
        return new(index.Revision, Array.AsReadOnly(index.Components.ToArray()), validatedAt);
    }

    internal static void ValidateCompatibilityRelease(CompatibilityRelease? release)
    {
        if (release is null || release.Kind != "compatibility" || !NativeModDescriptor.IsId(release.Id) || !NativeModDescriptor.IsId(release.TargetProfile)
            || !IsDigest(release.ExecutableSha256) || !IsDigest(release.ManifestSha256) || release.FingerprintFormat != CompatibilityPackages.FingerprintFormat
            || release.Parent is not { Format: "junction", Id: var parentId } || parentId == Guid.Empty || !CompatibilityPackages.TryParentRange(release.Parent.VersionRange, out _, out _)
            || release.RequiredCapabilities is not { Count: > 0 and <= 128 } || release.RequiredCapabilities.Any(capability => !NativeModDescriptor.IsId(capability))
            || release.RequiredCapabilities.Distinct(StringComparer.Ordinal).Count() != release.RequiredCapabilities.Count
            || release.Sections is not { Count: > 0 and <= 1024 } || release.Sections.Any(section => section is null || !NativeModDescriptor.IsId(section.Id)
                || (section.WriteFingerprint is null && section.DirectiveFingerprint is null)
                || (section.WriteFingerprint is not null && !IsDigest(section.WriteFingerprint))
                || (section.DirectiveFingerprint is not null && !IsDigest(section.DirectiveFingerprint))
                || section.Context?.ProtectionRequests is not { Count: <= 64 })
            || release.Sections.Select(section => section.Id).Distinct(StringComparer.Ordinal).Count() != release.Sections.Count
            || release.Latest is not { Artifact: { Size: > 0 and <= CompatibilityPackages.MaximumArtifactBytes, UnpackedSize: > 0 and <= CompatibilityPackages.MaximumUnpackedBytes } artifact } latest
            || !NuGetVersion.TryParse(latest.Version, out _) || latest.ReleaseTag != release.Id + "-v" + latest.Version || !IsDigest(artifact.Sha256)
            || !Uri.TryCreate(artifact.Url, UriKind.Absolute, out Uri? url) || url.Scheme != Uri.UriSchemeHttps || url.UserInfo.Length != 0
            || latest.RequiredCapabilities is { Count: > 0 } || !CompatibilityPackages.TryEngineRange(latest.EngineVersionRange, out _))
        {
            throw new InvalidDataException("Invalid compatibility release, parent, target profile, match sections or artifact.");
        }
        ValidateTarget(release.Target);
        if (release.RequiredCapabilities.Contains(CompatibilityPackages.ProfileAdmissionContract, StringComparer.Ordinal) != (release.ProfileAdmission is not null))
        {
            throw new InvalidDataException("A profile-admission release must declare its admission capability.");
        }
        bool profiles = release.RequiredCapabilities.Contains(CompatibilityPackages.SourceProfilesCapability, StringComparer.Ordinal);
        if (profiles != (release.ProfileAdmission?.SourceProfiles is not null))
        {
            throw new InvalidDataException("A source profile requires its matching capability.");
        }
        if (release.ProfileAdmission is { } admission && (!release.Target.Editions.SequenceEqual(["Classic"]) || !release.Target.Languages.SequenceEqual(["en"])
            || !ValidAdmission(admission, release.Parent)))
        {
            throw new InvalidDataException("A profile admission must identify an exact Classic English archive or distinct reviewed source profiles.");
        }
    }

    private static bool ValidAdmission(CompatibilityProfileAdmission admission, CompatibilityParent parent)
    {
        bool ValidSubstitutions(IReadOnlyList<Guid>? ids)
        {
            return ids is { Count: <= 64 } && ids.All(id => id != Guid.Empty && id != parent.Id) && ids.Distinct().Count() == ids.Count;
        }

        if (admission.SourceProfiles is not { } profiles)
        {
            return IsDigest(admission.ParentArchiveSha256) && ValidSubstitutions(admission.SubstitutedRequirements)
                && CompatibilityPackages.TryParentRange(parent.VersionRange, out string minimum, out string maximum) && minimum == maximum;
        }
        HashSet<string> ids = new(StringComparer.Ordinal);
        HashSet<string> signatures = new(StringComparer.OrdinalIgnoreCase);
        return admission.ParentArchiveSha256 is null && admission.SubstitutedRequirements is null && profiles.Count is > 0 and <= 16
            && profiles.All(profile => profile is not null && NativeModDescriptor.IsId(profile.Id) && ids.Add(profile.Id)
                && ValidSubstitutions(profile.SubstitutedRequirements)
                && profile.HextSha256 is { Count: > 0 and <= 128 } digests && digests.All(IsDigest)
                && digests.Distinct(StringComparer.OrdinalIgnoreCase).Count() == digests.Count
                && signatures.Add(string.Join(".", digests.Order(StringComparer.OrdinalIgnoreCase)))
                && profile.LibrarySha256 is { Count: <= 128 } libraries && libraries.All(pair => CompatibilityPackages.IsLibraryPath(pair.Key) && IsDigest(pair.Value)));
    }

    internal static CompatibilityCatalogSnapshot ReadCachedCompatibility(string cacheRoot)
    {
        string path = Path.Combine(cacheRoot, CompatibilityIndexName);
        if (!File.Exists(path))
        {
            path = Path.Combine(cacheRoot, LegacyIndexName);
        }
        try
        {
            ModPackageInstaller.EnsureNoLinks(path);
            using FileStream file = new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (file.Length > MaximumBytes)
            {
                throw new InvalidDataException("The compatibility index exceeds its size limit.");
            }
            byte[] raw = new byte[file.Length];
            file.ReadExactly(raw);
            return ParseCompatibility(raw, File.GetLastWriteTimeUtc(path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            return new(0, [], null, exception is FileNotFoundException or DirectoryNotFoundException ? null : exception.Message);
        }
    }

    internal static void RememberCompatibility(string cacheRoot, IEnumerable<CompatibilityRelease> accepted)
    {
        CompatibilityRelease[] releases = accepted.DistinctBy(release => release.Latest.Artifact.Sha256).ToArray();
        if (releases.Length == 0)
        {
            return;
        }
        CompatibilityCatalogSnapshot offered = ReadCachedCompatibility(cacheRoot);
        foreach (CompatibilityRelease release in releases)
        {
            if (!offered.Components.Any(candidate => CompatibilityPackages.SameRelease(candidate, release)))
            {
                continue;
            }
            string path = AcceptedCompatibilityPath(cacheRoot, release.Id, release.Latest.Artifact.Sha256);
            try
            {
                ModPackageInstaller.EnsureNoLinks(path);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                if (!File.Exists(path))
                {
                    ModConfiguration.WriteAtomic(path, JsonSerializer.SerializeToUtf8Bytes(release, CompatibilityJson));
                }
            }
            catch (Exception exception) when (ModPackageInstaller.IsCompatibilityStorageError(exception))
            {
            }
        }
    }

    internal static CompatibilityRelease? ReadRememberedCompatibility(string cacheRoot, string id, string sha256)
    {
        string path = AcceptedCompatibilityPath(cacheRoot, id, sha256);
        try
        {
            ModPackageInstaller.EnsureNoLinks(path);
            using FileStream file = new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (file.Length > MaximumBytes)
            {
                return null;
            }
            CompatibilityRelease? release = JsonSerializer.Deserialize<CompatibilityRelease>(file, CompatibilityJson);
            ValidateCompatibilityRelease(release);
            return release!.Id == id && release.Latest.Artifact.Sha256.Equals(sha256, StringComparison.OrdinalIgnoreCase) ? release : null;
        }
        catch (Exception exception) when (ModPackageInstaller.IsCompatibilityStorageError(exception))
        {
            return null;
        }
    }

    private static string AcceptedCompatibilityPath(string cacheRoot, string id, string sha256)
    {
        return Path.Combine(cacheRoot, "accepted-compatibility", id, sha256.ToLowerInvariant() + ".json");
    }

    internal static async Task<CompatibilityCatalogSnapshot> RefreshCompatibilityAsync(string cacheRoot, HttpClient? client, bool force, CancellationToken token)
    {
        CompatibilityCatalogSnapshot saved = ReadCachedCompatibility(cacheRoot);
        TimeSpan debounce = force ? TimeSpan.FromSeconds(20) : TimeSpan.FromHours(6);
        string path = Path.Combine(cacheRoot, CompatibilityIndexName);
        if (File.Exists(path) && DateTimeOffset.UtcNow - saved.ValidatedAt < debounce)
        {
            return saved;
        }
        try
        {
            string lockPath = Path.Combine(cacheRoot, "compatibility.lock");
            ModPackageInstaller.EnsureNoLinks(path);
            ModPackageInstaller.EnsureNoLinks(lockPath);
            Directory.CreateDirectory(cacheRoot);
            using FileStream? cacheLock = await AcquireCacheLock(lockPath, token).ConfigureAwait(false);
            saved = ReadCachedCompatibility(cacheRoot);
            bool hasCurrentIndex = File.Exists(path);
            if (cacheLock is null || hasCurrentIndex && DateTimeOffset.UtcNow - saved.ValidatedAt < debounce)
            {
                return saved;
            }

            using HttpClient? ownedClient = client is null ? ModDownloadTransport.CreateClient() : null;
            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(25));
            HttpClient transport = client ?? ownedClient!;
            using HttpResponseMessage current = await transport.GetAsync(CompatibilityFeed, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            using HttpResponseMessage? legacy = !hasCurrentIndex && current.StatusCode == System.Net.HttpStatusCode.NotFound
                ? await transport.GetAsync(new Uri(Feed, LegacyIndexName), HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false)
                : null;
            HttpResponseMessage response = legacy ?? current;
            response.EnsureSuccessStatusCode();
            using Stream input = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using MemoryStream buffer = new();
            byte[] chunk = new byte[16384];
            int length;
            while ((length = await input.ReadAsync(chunk, timeout.Token).ConfigureAwait(false)) > 0)
            {
                if (buffer.Length + length > MaximumBytes)
                {
                    throw new InvalidDataException("The compatibility index exceeds its size limit.");
                }
                buffer.Write(chunk, 0, length);
            }
            byte[] raw = buffer.ToArray();
            CompatibilityCatalogSnapshot next = ParseCompatibility(raw, DateTimeOffset.UtcNow);
            string priorPath = hasCurrentIndex ? path : Path.Combine(cacheRoot, LegacyIndexName);
            if (next.Revision < saved.Revision || next.Revision == saved.Revision && !raw.AsSpan().SequenceEqual(File.ReadAllBytes(priorPath)))
            {
                throw new InvalidDataException("The compatibility catalog revision conflicts with the saved index.");
            }
            foreach (CompatibilityRelease release in next.Components)
            {
                CompatibilityRelease? prior = saved.Components.FirstOrDefault(component => component.Id == release.Id && NuGetVersion.Parse(component.Latest.Version) == NuGetVersion.Parse(release.Latest.Version));
                if (prior is not null && !CompatibilityPackages.SameRelease(prior, release))
                {
                    throw new InvalidDataException("The compatibility catalog changed a pinned release without a new version.");
                }
            }
            ModConfiguration.WriteAtomic(path, raw);
            return next;
        }
        catch (Exception exception) when (exception is IOException or HttpRequestException or UnauthorizedAccessException or JsonException or InvalidDataException || exception is OperationCanceledException && !token.IsCancellationRequested)
        {
            return saved with { Error = exception.Message };
        }
    }
}
