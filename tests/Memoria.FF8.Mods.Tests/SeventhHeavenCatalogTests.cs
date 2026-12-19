using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace Memoria.FF8.Mods.Tests;

public sealed class SeventhHeavenCatalogTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "shared-catalog-" + Guid.NewGuid().ToString("N"));
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void LanguageProvidersMatchTheGameAsWellAsTheModId()
    {
        RemoteModEntry junction = new(RemoteModCatalogAdapter.SourceId, Guid.Parse("3d7436a1-2cd7-4503-821a-910b0f7aa7e3"), "Language", "1.8");
        ModPackage ff7 = new("SeventhHeaven/sample", "Example", ModFormat.SeventhHeaven, null, false, ModEffectiveStatus.Disabled, "")
        {
            JunctionMetadata = new() { Id = junction.Id, Version = junction.Version }
        };
        Assert.True(LanguagePackages.IsLanguage(junction));
        Assert.True(LanguagePackages.IsLanguage(ff7 with { Format = ModFormat.Junction }, [junction]));
        Assert.False(LanguagePackages.IsLanguage(ff7));
        Assert.False(LanguagePackages.IsLanguage(ff7, [junction]));
    }

    [Fact]
    public void ReadsReleaseMirrorsAndMetadataWithoutTreatingTheHomepageAsADownload()
    {
        string xml = $"""
            <Catalog Name="Example Catalog">
              <Mods>
                <Mod>
                  <ID>{Guid.NewGuid()}</ID>
                  <Name>Sample</Name>
                  <Link>https://example.test/mod</Link>
                  <GameLanguage>en, ja</GameLanguage>
                  <GameLanguage>EN, fr</GameLanguage>
                  <Requirement><ModID>{Guid.NewGuid()}</ModID></Requirement>
                  <LatestVersion>
                    <Version>1.10</Version>
                    <DownloadSize>2048</DownloadSize>
                    <Link>iros://Url/https$example.test/folder name/pack.iro.7z</Link>
                    <Link>iros://GDrive/file-id</Link>
                    <CompatibleGameVersions>Steam</CompatibleGameVersions>
                    <ExtractSubFolder>payload</ExtractSubFolder>
                  </LatestVersion>
                </Mod>
              </Mods>
            </Catalog>
            """;
        RemoteModEntry entry = Assert.Single(SeventhHeavenCatalog.Parse(Encoding.UTF8.GetBytes(xml)));
        Assert.Equal(SeventhHeavenCatalog.SourceId, entry.SourceId);
        Assert.Equal("1.10", entry.Version);
        Assert.Equal("2048 KB", entry.PublishedSize);
        Assert.Equal("Steam", entry.Edition);
        Assert.Equal(["EN", "JA", "FR"], entry.GameLanguages);
        Assert.Equal("EN, JA, FR", entry.Language);
        Assert.Contains("ModID", entry.Requirements);
        Assert.Contains("ExtractSubFolder", entry.UnsupportedMetadata);
        Assert.Equal(2, entry.Links.Count);
        Assert.Equal((new Uri("https://example.test/folder%20name/pack.iro.7z"), false), ModDownloadTransport.DecodeLink(entry.Links[0]));
        Assert.Equal((new Uri("https://drive.google.com/uc?export=download&id=file-id"), true), ModDownloadTransport.DecodeLink(entry.Links[1]));
    }

    [Theory]
    [InlineData("iros://Url/https://example.test/a$b.iro", "https://example.test/a$b.iro")]
    [InlineData("iros://Url/http$sega.7thheaven.rocks/sample.7z", "https://sega.7thheaven.rocks/sample.7z")]
    [InlineData("iroj://Url/https$example.test/sample.iroj", "https://example.test/sample.iroj")]
    public void DecodesDirectLocations(string link, string expected)
    {
        Assert.Equal((new Uri(expected), false), ModDownloadTransport.DecodeLink(link));
    }

    [Fact]
    public async Task SubscriptionsValidateIndependentlyAndKeepTheLastGoodCatalogOnFailure()
    {
        Guid sharedId = Guid.NewGuid();
        Guid segaId = Guid.NewGuid();
        int round = 0;
        using HttpClient client = new(new Handler(request =>
        {
            bool junction = request.RequestUri == RemoteModCatalogAdapter.DefaultFeed;
            bool qhimm = request.RequestUri == SeventhHeavenCatalog.QhimmFeed;
            Assert.True(junction || qhimm || request.RequestUri == SeventhHeavenCatalog.SegaFeed);
            string label = junction ? "Junction" : qhimm ? "Qhimm" : "Sega";
            if (round == 0)
            {
                Assert.Empty(request.Headers.IfNoneMatch);
                return Catalog(label, junction || qhimm ? sharedId : segaId, "1.0");
            }
            Assert.Equal($"\"{label}\"", Assert.Single(request.Headers.IfNoneMatch).Tag);
            if (round == 1 && qhimm)
            {
                return new(HttpStatusCode.ServiceUnavailable);
            }
            if (round == 1 && junction)
            {
                return Catalog(label, sharedId, "2.0");
            }
            return new(HttpStatusCode.NotModified);
        }));
        using RemoteModCatalogCoordinator catalog = new(root, client);
        using RemoteModCatalogCoordinator observer = new(root, client);
        await catalog.RefreshAsync(Token);
        RemoteCatalogSnapshot first = catalog.Snapshot;
        Assert.Same(first, catalog.Snapshot);
        Assert.False(first.IsStale);
        Assert.Null(first.Error);
        Assert.Equal(3, first.Entries.Count);
        Assert.Equal(2, first.Entries.Count(entry => entry.SourceId == SeventhHeavenCatalog.SourceId));
        Assert.Equal(2, first.Entries.Count(entry => entry.Id == sharedId));
        Assert.Equal(6, Directory.EnumerateFiles(root).Count(path => RemoteModCatalogCoordinator.IsRebuildableCacheFile(Path.GetFileName(path))));
        await observer.ObservePublishedCacheAsync(Token);
        Assert.Equal(3, observer.Snapshot.Entries.Count);
        Assert.False(observer.Snapshot.IsStale);

        round++;
        await catalog.RefreshAsync(Token);
        RemoteCatalogSnapshot partial = catalog.Snapshot;
        Assert.True(partial.IsStale);
        Assert.Contains("Qhimm", partial.Error);
        Assert.Equal(3, partial.Entries.Count);
        Assert.True(partial.RequiresValidation(partial.Entries.Single(entry => entry.Name == "Qhimm")));
        Assert.False(partial.RequiresValidation(partial.Entries.Single(entry => entry.Name == "Sega")));
        RemoteModEntry fresh = partial.Entries.Single(entry => entry.SourceId == RemoteModCatalogAdapter.SourceId);
        Assert.False(partial.RequiresValidation(fresh));
        Assert.Equal("2.0", fresh.Version);

        using RemoteModCatalogCoordinator restored = new(root, client);
        await restored.InitializeAsync(Token);
        Assert.Equal(3, restored.Snapshot.Entries.Count);
        Assert.All(restored.Snapshot.Entries, entry => Assert.True(restored.Snapshot.RequiresValidation(entry)));
        round++;
        await restored.RefreshAsync(Token);
        Assert.False(restored.Snapshot.IsStale);
        Assert.Null(restored.Snapshot.Error);
        Assert.All(restored.Snapshot.Entries, entry => Assert.False(restored.Snapshot.RequiresValidation(entry)));
    }

    [Fact]
    public async Task StandaloneSubscriptionsSelectTheNewestReleaseAndRecoverOnlyTheirOwnRawData()
    {
        Guid id = Guid.NewGuid();
        using HttpClient client = new(new Handler(request =>
        {
            Assert.NotEqual(RemoteModCatalogAdapter.DefaultFeed, request.RequestUri);
            return request.RequestUri == SeventhHeavenCatalog.QhimmFeed ? Catalog("Qhimm", id, "1.0") : Catalog("Sega", id, "1.2");
        }));
        using RemoteModCatalogCoordinator catalog = new(root, client, includeJunction: false);
        await catalog.RefreshAsync(Token);
        Assert.Equal("1.2", Assert.Single(catalog.Snapshot.Entries).Version);
        foreach (string metadata in Directory.EnumerateFiles(root, "*.json"))
        {
            File.Delete(metadata);
        }
        using RemoteModCatalogCoordinator junction = new(root, client, includeSeventhHeaven: false);
        await junction.InitializeAsync(Token);
        Assert.Empty(junction.Snapshot.Entries);
        using RemoteModCatalogCoordinator standalone = new(root, client, includeJunction: false);
        await standalone.InitializeAsync(Token);
        Assert.Equal("1.2", Assert.Single(standalone.Snapshot.Entries).Version);
        Assert.True(standalone.Snapshot.IsStale);
        Assert.Null(standalone.Snapshot.LastValidatedAt);
    }

    private static HttpResponseMessage Catalog(string label, Guid id, string version)
    {
        string scheme = label == "Junction" ? "iroj" : "iros";
        string xml = $"<Catalog><Mods><Mod><ID>{id}</ID><Name>{label}</Name><LatestVersion><Version>{version}</Version><Link>{scheme}://Url/https$example.test/{label}.iro</Link></LatestVersion></Mod></Mods></Catalog>";
        return new(HttpStatusCode.OK) { Content = new StringContent(xml), Headers = { ETag = new EntityTagHeaderValue($"\"{label}\"") } };
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(respond(request));
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, true);
        }
    }
}
