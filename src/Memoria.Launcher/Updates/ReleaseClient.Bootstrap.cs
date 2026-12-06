using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace Memoria.Launcher;

internal sealed partial class ReleaseClient
{
    internal const int BootstrapProtocol = 2;
    internal const string BootstrapFeed = "https://github.com/Albeoris/Memoria.FF8/releases/latest/download/updates-v2.json";
    internal static readonly Uri ReleasesPage = new("https://github.com/Albeoris/Memoria.FF8/releases");
    private const int MaximumReleaseMetadata = 128 * 1024;
    private const string ArtifactManifestName = "release-artifacts.json";
    private const string BridgeTag = "v0.10.3";
    private const string ManualPageDataKey = "Memoria.ReleasePage";
    private static readonly JsonDocumentOptions ReleaseJson = new() { AllowDuplicateProperties = false };

    public async Task<UpdateRelease?> GetBootstrapAsync(UpdateChannel channel, CancellationToken cancellationToken)
    {
        string key = channel switch
        {
            UpdateChannel.Release => "release",
            UpdateChannel.Nightly => "nightly",
            _ => throw new ArgumentOutOfRangeException(nameof(channel))
        };
        using HttpResponseMessage response = await SendReleaseDownloadAsync(new Uri(BootstrapFeed), "application/json", cancellationToken).ConfigureAwait(false);
        EnsureSuccess(response);
        byte[] bytes = await ReadMetadataAsync(response, cancellationToken).ConfigureAwait(false);
        using JsonDocument document = JsonDocument.Parse(bytes, ReleaseJson);
        JsonElement index = document.RootElement;
        if (!HasInteger(index, "schemaVersion", BootstrapProtocol) || !index.TryGetProperty("channels", out JsonElement channels) || channels.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("The update index is invalid or requires a newer launcher.");
        }
        if (!channels.TryGetProperty(key, out JsonElement entry))
        {
            return null;
        }
        if (entry.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("The update index has an invalid channel.");
        }
        string tag = ReadString(entry, "tag");
        string build = ReadString(entry, "buildId");
        string digest = ReadString(entry, "sha256");
        string expectedManifestUrl = ReleaseAssetUri(tag, ArtifactManifestName).AbsoluteUri;
        if ((channel == UpdateChannel.Release ? !IsStableTag(tag) : tag != "nightly") || !IsBuildId(build) ||
            !IsHex(digest, 64) || ReadString(entry, "manifestUrl") != expectedManifestUrl)
        {
            throw new InvalidDataException("The update index does not identify a trusted release manifest.");
        }
        try
        {
            return await ReadArtifactManifestAsync(tag, channel, digest, build, historicalSelection: false, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is InvalidDataException or HttpRequestException or JsonException)
        {
            exception.Data[ManualPageDataKey] = PageForTag(tag);
            throw;
        }
    }

    public Task<UpdateRelease?> GetBootstrapByTagAsync(string tag, CancellationToken cancellationToken)
    {
        RequireTag(tag);
        return tag == "nightly"
            ? GetBootstrapAsync(UpdateChannel.Nightly, cancellationToken)
            : GetReleaseAsync("tags/" + Uri.EscapeDataString(tag), UpdateChannel.Release, tag, cancellationToken, inspectArtifactManifest: true);
    }

    internal static Uri PageForTag(string tag)
    {
        RequireTag(tag);
        return new($"{ReleasesPage.AbsoluteUri}/tag/{Uri.EscapeDataString(tag)}");
    }

    internal static Uri? VerifiedReleasePage(Exception exception) => exception.Data[ManualPageDataKey] as Uri;

    private async Task<UpdateRelease?> GetTaggedArtifactAsync(UpdateChannel channel, string tag, JsonElement assets, CancellationToken token)
    {
        JsonElement? manifest = null;
        foreach (JsonElement asset in assets.EnumerateArray())
        {
            if (asset.ValueKind == JsonValueKind.Object && asset.TryGetProperty("name", out JsonElement name) && name.ValueKind == JsonValueKind.String && name.GetString() == ArtifactManifestName)
            {
                if (manifest is not null)
                {
                    throw new InvalidDataException("The selected release has duplicate artifact manifests.");
                }
                manifest = asset;
            }
        }
        if (manifest is null)
        {
            return null;
        }
        string digest = ReadString(manifest.Value, "digest");
        if (ReadString(manifest.Value, "state") != "uploaded" || !digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) || !IsHex(digest.AsSpan(7), 64))
        {
            throw new InvalidDataException("GitHub did not provide a valid SHA-256 digest for the selected artifact manifest.");
        }
        return await ReadArtifactManifestAsync(tag, channel, digest[7..], null, historicalSelection: true, token).ConfigureAwait(false);
    }

    private async Task<UpdateRelease?> ReadArtifactManifestAsync(string tag, UpdateChannel channel, string digest, string? expectedBuild, bool historicalSelection, CancellationToken token)
    {
        using HttpResponseMessage response = await SendReleaseDownloadAsync(ReleaseAssetUri(tag, ArtifactManifestName), "application/json", token).ConfigureAwait(false);
        EnsureSuccess(response);
        byte[] bytes = await ReadMetadataAsync(response, token).ConfigureAwait(false);
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes), Convert.FromHexString(digest)))
        {
            throw new InvalidDataException("The release manifest failed SHA-256 verification. Check for updates again.");
        }
        using JsonDocument document = JsonDocument.Parse(bytes, ReleaseJson);
        JsonElement manifest = document.RootElement;
        if (historicalSelection && IsHistoricalManifest(manifest, tag))
        {
            // These releases have no target-version updater contract. The tag-specific legacy
            // path still checks GitHub's archive digest and its native distribution inventory.
            return null;
        }
        if (!HasInteger(manifest, "schemaVersion", BootstrapProtocol) ||
            !manifest.TryGetProperty("minBootstrapProtocol", out JsonElement minimum) || minimum.ValueKind != JsonValueKind.Number ||
            !minimum.TryGetInt32(out int protocol) || protocol != BootstrapProtocol)
        {
            throw new InvalidDataException("The selected release requires a compatible launcher. Install it from its release page.");
        }
        string build = ReadString(manifest, "source");
        Uri page = PageForTag(tag);
        if (ReadString(manifest, "tag") != tag || !IsBuildId(build) || (expectedBuild is not null && !build.Equals(expectedBuild, StringComparison.OrdinalIgnoreCase)) ||
            ReadString(manifest, "releasePage") != page.AbsoluteUri || !manifest.TryGetProperty("artifacts", out JsonElement artifacts) || artifacts.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("The release manifest does not match the selected release or build.");
        }
        JsonElement? selected = null;
        foreach (JsonElement artifact in artifacts.EnumerateArray())
        {
            if (artifact.ValueKind == JsonValueKind.Object && artifact.TryGetProperty("rid", out JsonElement target) && target.ValueKind == JsonValueKind.String && target.GetString() == rid)
            {
                if (selected is not null)
                {
                    throw new InvalidDataException("The manifest contains multiple archives for this runtime.");
                }
                selected = artifact;
            }
        }
        if (selected is not { } package)
        {
            throw new InvalidDataException("The selected release does not offer a package for this runtime.");
        }
        string name = ReadString(package, "name");
        string sha256 = ReadString(package, "sha256");
        string updater = ReadString(package, "updater");
        Uri url = ReleaseAssetUri(tag, name);
        bool bridgeTar = tag == BridgeTag && rid != "win-x64" && name == AssetNameFor(rid);
        if ((!name.EndsWith(".zip", StringComparison.Ordinal) && !bridgeTar) ||
            ReadString(package, "url") != url.AbsoluteUri || !IsHex(sha256, 64) ||
            !package.TryGetProperty("size", out JsonElement length) || length.ValueKind != JsonValueKind.Number || !length.TryGetInt64(out long size) || size is <= 0 or > UpdateBootstrapZip.MaximumArchiveSize)
        {
            throw new InvalidDataException("The manifest does not identify a supported package for this runtime.");
        }
        UpdateBootstrapZip.ValidateRelativePath(updater);
        return new UpdateRelease(channel, tag, tag, response.Content.Headers.LastModified ?? DateTimeOffset.UtcNow, 0, size, sha256.ToLowerInvariant(), build.ToLowerInvariant())
        {
            RuntimeIdentifier = rid,
            DirectDownloadUri = url,
            ReleasePage = page,
            UpdaterEntry = bridgeTar ? null : updater,
            RequiresManualInstall = bridgeTar
        };
    }

    private async Task<HttpResponseMessage> SendReleaseDownloadAsync(Uri initial, string accept, CancellationToken token)
    {
        Uri uri = initial;
        for (int attempt = 0; attempt < 6; attempt++)
        {
            if (!IsReleaseDownloadOrigin(uri))
            {
                throw new InvalidDataException("The update request was redirected outside GitHub release storage.");
            }
            using HttpRequestMessage request = CreateRequest(uri, accept);
            request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
            HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (response.RequestMessage?.RequestUri is { } final && !IsReleaseDownloadOrigin(final))
            {
                response.Dispose();
                throw new InvalidDataException("The update request left GitHub release storage.");
            }
            if (response.StatusCode is not (HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect))
            {
                return response;
            }
            using (response)
            {
                uri = response.Headers.Location is { } location ? new Uri(uri, location) : throw new InvalidDataException("The update download redirect had no location.");
            }
        }
        throw new InvalidDataException("The update download used too many redirects.");
    }

    private static bool IsReleaseDownloadOrigin(Uri uri) => uri.Scheme == "https" && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
        uri.Host is "github.com" or "api.github.com" or "release-assets.githubusercontent.com" or "objects.githubusercontent.com";

    private static Uri ReleaseAssetUri(string tag, string name)
    {
        RequireTag(tag);
        if (name.Length > 128 || name.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('.' or '-' or '_')) || name is "." or "..")
        {
            throw new InvalidDataException("The release asset has an invalid filename.");
        }
        return new(ReleaseDownloadRoot + Uri.EscapeDataString(tag) + "/" + name);
    }

    private static void RequireTag(string tag)
    {
        if (string.IsNullOrEmpty(tag) || tag.Length > 96 || !char.IsAsciiLetterOrDigit(tag[0]) ||
            tag.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('.' or '-' or '_' or '+' or '/')) ||
            tag.Split('/').Any(part => part is "" or "." or ".."))
        {
            throw new InvalidDataException("The selected release tag is unsupported.");
        }
    }

    private static bool IsBuildId(string build) => IsHex(build, 40) || IsHex(build, 64);

    private static bool IsHistoricalManifest(JsonElement manifest, string tag)
    {
        return manifest.ValueKind == JsonValueKind.Object &&
            (!manifest.TryGetProperty("schemaVersion", out _) || HasInteger(manifest, "schemaVersion", 1)) &&
            !manifest.TryGetProperty("minBootstrapProtocol", out _) && !manifest.TryGetProperty("releasePage", out _) &&
            manifest.TryGetProperty("channel", out JsonElement channel) && channel.ValueKind == JsonValueKind.String && channel.GetString() == tag &&
            manifest.TryGetProperty("source", out JsonElement source) && source.ValueKind == JsonValueKind.String && IsBuildId(source.GetString()!) &&
            manifest.TryGetProperty("artifacts", out JsonElement artifacts) && artifacts.ValueKind == JsonValueKind.Array && artifacts.GetArrayLength() > 0 &&
            artifacts.EnumerateArray().All(artifact => artifact.ValueKind == JsonValueKind.Object &&
                artifact.TryGetProperty("name", out JsonElement name) && name.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(name.GetString()) &&
                artifact.TryGetProperty("sha256", out JsonElement digest) && digest.ValueKind == JsonValueKind.String && IsHex(digest.GetString(), 64) &&
                !artifact.TryGetProperty("updater", out _) && !artifact.TryGetProperty("rid", out _));
    }

    private static bool HasInteger(JsonElement element, string property, int expected)
    {
        return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out JsonElement value) &&
            value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) && number == expected;
    }

    private static async Task<byte[]> ReadMetadataAsync(HttpResponseMessage response, CancellationToken token)
    {
        await response.Content.LoadIntoBufferAsync(MaximumReleaseMetadata, token).ConfigureAwait(false);
        return await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
    }
}
