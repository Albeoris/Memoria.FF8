using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Memoria.FF8.Platform;

namespace Memoria.Launcher.Tests;

public sealed class UpdateBootstrapProtocolTests : IDisposable
{
    private const string Tag = "v1.4.0";
    private const string Manifest = "https://github.com/Albeoris/Memoria.FF8/releases/download/" + Tag + "/release-artifacts.json";
    private const string Asset = "https://github.com/Albeoris/Memoria.FF8/releases/download/" + Tag + "/differently-named.zip";
    private const string ManualPage = "https://github.com/Albeoris/Memoria.FF8/releases/tag/" + Tag;
    private const string Updater = "new layout/platform runner/custom-name.exe";
    private static readonly string Build = new('a', 40);
    private readonly string directory = DistributionPaths.GetFullPath(Directory.CreateTempSubdirectory("memoria-update-bootstrap-").FullName);

    [Fact]
    public async Task PointerDigestDownloadAndDispatcherUseTheManifestArtifactAndNestedUpdater()
    {
        Assert.SkipWhen(OperatingSystem.IsMacOS(), "This synthetic updater is not a signed macOS application.");
        string rid = ReleaseClient.CurrentRuntimeIdentifier;
        byte[] zip = Zip((Updater, "target-version updater", 0x81ed), ("unexpected engine layout/payload.bin", "engine", 0x81a4));
        byte[] manifest = ArtifactManifest(zip, rid);
        const string cdn = "https://release-assets.githubusercontent.com/github-production-release-asset/index";
        List<string> requests = [];
        using HttpClient http = new(new Handler(uri =>
        {
            requests.Add(uri);
            return uri switch
            {
                ReleaseClient.BootstrapFeed => Redirect(cdn),
                cdn => Response(Index(manifest)),
                Manifest => Response(manifest),
                Asset => Response(zip),
                _ => throw new InvalidOperationException("Unexpected URL " + uri)
            };
        }));
        ReleaseClient client = new(http);
        CancellationToken token = TestContext.Current.CancellationToken;
        UpdateRelease release = Assert.IsType<UpdateRelease>(await client.GetBootstrapAsync(UpdateChannel.Release, token));
        Assert.Equal(ManualPage, release.ReleasePage!.AbsoluteUri);
        string install = Path.Combine(directory, "current install");
        string archive = await UpdatePackageCache.GetArchiveAsync(install, client, release, cancellationToken: token);
        string work = Path.Combine(directory, "workspace");
        string executable;
        using (UpdateBootstrapWorkspace staged = UpdateBootstrapWorkspace.Extract(archive, release, token, work))
        {
            var start = staged.CreateStartInfo(install, 41, 101);
            executable = start.FileName;
            Assert.EndsWith(Updater.Replace('/', Path.DirectorySeparatorChar), executable, StringComparison.Ordinal);
            Assert.Equal("target-version updater", File.ReadAllText(executable));
            Assert.Equal(new[] { TargetVersionUpdate.ApplyCommand, install, rid, Build }, start.ArgumentList.Take(4));
            Assert.True(Guid.TryParseExact(start.ArgumentList[4], "N", out _));
            Assert.Equal(new[] { "41", "101" }, start.ArgumentList.Skip(5));
            Assert.False(start.UseShellExecute);
        }
        Assert.False(File.Exists(executable));
        Assert.Equal([ReleaseClient.BootstrapFeed, cdn, Manifest, Asset], requests);
    }

    [Theory]
    [InlineData("manifest digest")]
    [InlineData("source SHA")]
    [InlineData("protocol")]
    [InlineData("archive origin")]
    [InlineData("updater traversal")]
    [InlineData("runtime")]
    public async Task CorruptOrUnsupportedMetadataNeverTriggersArchiveDownloadOrLegacyFallback(string defect)
    {
        const string rid = "win-x64";
        byte[] manifest = ArtifactManifest([1, 2, 3], defect == "runtime" ? "linux-x64" : rid,
            build: defect == "source SHA" ? new string('b', 40) : Build,
            minimum: defect == "protocol" ? 9 : ReleaseClient.BootstrapProtocol,
            url: defect == "archive origin" ? "https://example.invalid/else.zip" : Asset,
            updater: defect == "updater traversal" ? "../updater" : Updater);
        using HttpClient http = new(new Handler(uri => uri switch
        {
            ReleaseClient.BootstrapFeed => Response(Index(manifest, defect == "manifest digest" ? new string('b', 64) : null)),
            Manifest => Response(manifest),
            _ => throw new InvalidOperationException("Unexpected fallback request " + uri)
        }));
        InvalidDataException failure = await Assert.ThrowsAsync<InvalidDataException>(() => new ReleaseClient(http, rid).GetBootstrapAsync(UpdateChannel.Release, TestContext.Current.CancellationToken));
        Assert.Equal(ManualPage, ReleaseClient.VerifiedReleasePage(failure)?.AbsoluteUri);
    }

    [Fact]
    public async Task ExplicitNightlySelectionStillUsesThePinnedChannel()
    {
        const string nightlyManifest = "https://github.com/Albeoris/Memoria.FF8/releases/download/nightly/release-artifacts.json";
        const string rid = "win-x64";
        byte[] manifest = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(ArtifactManifest([1, 2, 3], rid)).Replace(Tag, "nightly", StringComparison.Ordinal));
        byte[] index = JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = 2,
            channels = new { nightly = new { tag = "nightly", buildId = Build, manifestUrl = nightlyManifest, sha256 = Hash(manifest) } }
        });
        using HttpClient http = new(new Handler(uri => uri switch
        {
            ReleaseClient.BootstrapFeed => Response(index),
            nightlyManifest => Response(manifest),
            _ => throw new InvalidOperationException("Mutable nightly asset lookup " + uri)
        }));
        UpdateRelease release = Assert.IsType<UpdateRelease>(await new ReleaseClient(http, rid).GetBootstrapByTagAsync("nightly", TestContext.Current.CancellationToken));
        Assert.Equal(UpdateChannel.Nightly, release.Channel);
        Assert.Equal(Build, release.BuildId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExplicitVersionTagUsesLegacyArchiveOnlyForRecognizedHistoricalManifest(bool historical)
    {
        const string legacyAsset = "Memoria-FF8-win-x64.zip";
        const string uri = "https://api.github.com/repos/Albeoris/Memoria.FF8/releases/tags/" + Tag;
        byte[] manifest = historical
            ? JsonSerializer.SerializeToUtf8Bytes(new { source = Build, channel = Tag, artifacts = new[] { new { name = legacyAsset, sha256 = Hash([1, 2, 3]) } } })
            : ArtifactManifest([1, 2, 3], "win-x64", minimum: 9);
        byte[] metadata = JsonSerializer.SerializeToUtf8Bytes(new
        {
            tag_name = Tag,
            draft = false,
            assets = new object[]
            {
                new { name = "release-artifacts.json", state = "uploaded", digest = "sha256:" + Hash(manifest) },
                new { id = 42, name = legacyAsset, state = "uploaded", size = 3, digest = "sha256:" + Hash([1, 2, 3]), updated_at = "2026-11-15T12:00:00Z", label = "Windows_x64_" + Build }
            }
        });
        using HttpClient http = new(new Handler(url => url switch
        {
            uri => Response(metadata),
            Manifest => Response(manifest),
            _ => throw new InvalidOperationException("Unexpected request " + url)
        }));
        ReleaseClient client = new(http, "win-x64");
        if (historical)
        {
            UpdateRelease release = Assert.IsType<UpdateRelease>(await client.GetBootstrapByTagAsync(Tag, TestContext.Current.CancellationToken));
            Assert.Equal(42, release.AssetId);
            Assert.Equal(Build, release.BuildId);
            Assert.Null(release.UpdaterEntry);
        }
        else
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => client.GetBootstrapByTagAsync(Tag, TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public void MacSignatureRoutingSelectsTheNearestBundleOrTheStandaloneExecutable()
    {
        string payload = Path.Combine(directory, "payload");
        string outer = Path.Combine(payload, "Outer.app");
        string inner = Path.Combine(outer, "Nested", "Inner.app");
        Assert.Equal(inner, UpdateBootstrapWorkspace.EnclosingBundle(directory, Path.Combine(inner, "Contents", "MacOS", "updater")));
        Assert.Null(UpdateBootstrapWorkspace.EnclosingBundle(directory, Path.Combine(payload, "arbitrary folder", "updater")));
    }

    [Fact]
    public async Task RedirectOutsideReleaseStorageNeverReceivesARequest()
    {
        using HttpClient http = new(new Handler(uri =>
        {
            Assert.Equal(ReleaseClient.BootstrapFeed, uri);
            return Redirect("https://example.invalid/updates-v2.json");
        }));
        await Assert.ThrowsAsync<InvalidDataException>(() => new ReleaseClient(http, "win-x64").GetBootstrapAsync(UpdateChannel.Release, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("../out", 0x81a4)]
    [InlineData("new layout/platform runner/Custom-Name.exe", 0x81a4)]
    [InlineData("link", 0xa1ff)]
    [InlineData("new layout/platform runner", 0x81a4)]
    public void ZipRejectsUnsafeEntriesBeforeCreatingExtraction(string unsafePath, int attributes)
    {
        string archive = Path.Combine(directory, "invalid.zip");
        byte[] contents = Zip((Updater, "updater", 0x81ed), (unsafePath, "invalid", attributes));
        File.WriteAllBytes(archive, contents);
        UpdateRelease release = new(UpdateChannel.Release, Tag, Tag, DateTimeOffset.UtcNow, 0, contents.Length, Hash(contents), Build) { UpdaterEntry = Updater };
        string extraction = Path.Combine(directory, "unopened");
        Assert.Throws<InvalidDataException>(() => UpdateBootstrapZip.Extract(archive, extraction, release, TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(extraction));
    }

    private static byte[] Index(byte[] manifest, string? digest = null)
    {
        return JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = 2,
            channels = new { release = new { tag = Tag, buildId = Build, manifestUrl = Manifest, sha256 = digest ?? Hash(manifest) } }
        });
    }

    private static byte[] ArtifactManifest(byte[] archive, string rid, string? build = null, int minimum = 2, string url = Asset, string updater = Updater)
    {
        return JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = 2,
            source = build ?? Build,
            tag = Tag,
            minBootstrapProtocol = minimum,
            releasePage = ManualPage,
            artifacts = new object[] { new { name = "install.sh" }, new { rid, name = "differently-named.zip", url, size = archive.Length, sha256 = Hash(archive), updater } }
        });
    }

    private static byte[] Zip(params (string Path, string Content, int Mode)[] files)
    {
        using MemoryStream bytes = new();
        using (ZipArchive archive = new(bytes, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var file in files)
            {
                ZipArchiveEntry entry = archive.CreateEntry(file.Path);
                entry.ExternalAttributes = file.Mode << 16;
                using Stream output = entry.Open();
                output.Write(Encoding.UTF8.GetBytes(file.Content));
            }
        }
        return bytes.ToArray();
    }

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static HttpResponseMessage Response(byte[] body) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
    private static HttpResponseMessage Redirect(string url) => new(HttpStatusCode.Found) { Headers = { Location = new Uri(url) } };

    private sealed class Handler(Func<string, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(respond(request.RequestUri!.AbsoluteUri));
        }
    }

    public void Dispose()
    {
        Directory.Delete(directory, recursive: true);
    }
}
