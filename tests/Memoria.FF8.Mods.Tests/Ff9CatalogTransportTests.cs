using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Text;

namespace Memoria.FF8.Mods.Tests;

public sealed class Ff9CatalogTransportTests
{
    [Theory]
    [InlineData("https://drive.google.com/uc?export=download&id=file", true)]
    [InlineData("https://drive.usercontent.google.com/download?id=file&confirm=t", true)]
    [InlineData("https://drive.google.com/file/d/file/view", false)]
    [InlineData("https://drive.google.com.example.invalid/uc?id=file", false)]
    public void DirectLinksKeepThePublishedQueryAndRecognizeDriveDownloads(string link, bool drive)
    {
        Assert.Equal((new Uri(link), drive), ModDownloadTransport.DecodeLink("Url/" + link));
    }

    [Fact]
    public void OnlyDeclaredFfixResourcesCanArriveWithoutAnArchive()
    {
        RemoteModEntry file = new(Ff9ModCatalog.SourceId, Guid.NewGuid(), "Table", "1.0") { SingleFileDestination = "StreamingAssets/table.csv" };
        Assert.True(ModDownloadTransport.MatchesPayload(file, Provider.Payload));
        Assert.False(ModDownloadTransport.MatchesPayload(file with { SingleFileDestination = null }, Provider.Payload));
        Assert.False(ModDownloadTransport.MatchesPayload(file with { SourceId = RemoteModCatalogAdapter.SourceId }, Provider.Payload));
        Assert.False(ModDownloadTransport.MatchesPayload(file, "\uFEFF  <!DOCTYPE html><html>"u8));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LauncherRefreshValidatesOnlyTheFfixFeedAndTransfersTheSelectedFile(bool singleFile)
    {
        const string profile = "FFIX/US/fixture";
        string root = Directory.CreateTempSubdirectory("ffix-catalog-").FullName;
        try
        {
            string mods = Path.Combine(root, "Mods");
            using Provider provider = new(singleFile);
            using HttpClient client = new(provider);
            using ModRuntime runtime = new(modsDirectory: mods, watch: false, edition: ModLibraryProfile.Ff9Edition, language: "US");
            string state = ModPackageInstaller.StateDirectoryFor(mods);
            ModPackageInstaller installer = new(state, mods, profile, junctionSupported: false);
            await using ModLibraryService library = new(Path.Combine(root, "cache"), installer, runtime, profile, false, client, officialCacheDirectory: Path.Combine(root, "official"), officialSupported: false, refreshCatalogOnStartup: true, downloadsDirectory: Path.Combine(root, "transfers"));
            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            await WaitFor(view => view.Catalog.LastValidatedAt.HasValue);
            RemoteModEntry entry = Assert.Single(library.View.Catalog.Entries);
            Assert.Equal(Ff9ModCatalog.SourceId, entry.SourceId);
            DateTimeOffset? first = library.View.Catalog.LastValidatedAt;
            library.RefreshCatalog();
            await WaitFor(view => view.Catalog.LastValidatedAt > first);
            Assert.False(library.View.Catalog.RequiresValidation(entry));
            library.Queue(entry);
            await WaitFor(view => view.Jobs.Any(job => job.CanInstall || job.Error != null || job.CanRetry));
            ModLibraryJob job = Assert.Single(library.View.Jobs);
            Assert.True(job.CanInstall && job.CanPreview, job.Details ?? job.Error ?? job.Phase);
            Assert.Equal(provider.Package.Length, job.ReceivedBytes);
            AssertDownloadOnly();

            using (ModPreviewDocument preview = await library.OpenPreviewAsync(entry, null, timeout.Token))
            {
                Assert.Equal(Provider.Resource, Assert.Single(preview.Entries).Id);
                ModFile file = Assert.Single(preview.PackageCatalog.Files);
                Assert.Equal(Provider.Resource, file.RelativePath);
                Assert.Equal(Provider.Payload, file.ReadBytes());
                AssertDownloadOnly();
            }
            AssertDownloadOnly();

            library.Install(job.Id);
            await WaitFor(view => view.Jobs.Any(item => item.Phase == "Waiting to apply" || item.Error != null || item.CanRetry));
            ModLibraryJob pending = Assert.Single(library.View.Jobs);
            Assert.Null(pending.Error);
            Assert.Equal("Waiting to apply", pending.Phase);
            ModPackageInstallResult result = Assert.Single(installer.RecoverAndApply());
            Assert.True(result.Installed, result.Error);
            string installed = Path.Combine(mods, result.PackageId, singleFile ? Provider.Resource : "Table/" + Provider.Resource);
            Assert.Equal(Provider.Payload, await File.ReadAllBytesAsync(installed, timeout.Token));
            Assert.Null(Assert.Single(installer.CompleteStartupApplications([result.PackageId])).Error);
            Assert.Equal([Ff9ModCatalog.Feed, Ff9ModCatalog.Feed, provider.Source, provider.Download], provider.Requests);

            void AssertDownloadOnly()
            {
                Assert.Null(installer.GetStatus(entry));
                string prepared = Path.Combine(state, "prepared");
                if (Directory.Exists(prepared))
                {
                    Assert.Empty(Directory.EnumerateFileSystemEntries(prepared));
                }
            }

            async Task WaitFor(Func<ModLibrarySnapshot, bool> condition)
            {
                while (!condition(library.View))
                {
                    Assert.Null(library.View.Error);
                    Assert.Null(library.View.Catalog.Error);
                    await Task.Delay(20, timeout.Token);
                }
            }
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private sealed class Provider(bool singleFile) : HttpMessageHandler
    {
        internal const string Resource = "StreamingAssets/Data/Characters/Abilities/AbilityGems.csv";
        internal readonly Uri Source = new(singleFile ? "https://drive.usercontent.google.com/download?id=fixture&export=download" : "https://example.invalid/table.zip");
        internal readonly Uri Download = new(singleFile ? "https://drive.usercontent.google.com/download?id=fixture&confirm=token" : "https://cdn.example.invalid/table.zip");
        internal static readonly byte[] Payload = "First;0;1\n"u8.ToArray();
        internal readonly byte[] Package = singleFile ? Payload : Archive();
        internal readonly ConcurrentQueue<Uri> Requests = new();

        private static byte[] Archive()
        {
            using MemoryStream data = new();
            using (ZipArchive archive = new(data, ZipArchiveMode.Create, leaveOpen: true))
            {
                using Stream output = archive.CreateEntry("Table/" + Resource).Open();
                output.Write(Payload);
            }
            return data.ToArray();
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Uri uri = request.RequestUri!;
            Requests.Enqueue(uri);
            if (uri == Ff9ModCatalog.Feed)
            {
                if (request.Headers.IfNoneMatch.Any(tag => tag.Tag == "\"feed\""))
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotModified));
                }
                string format = singleFile ? "SingleFileWithPath:" + Resource : "Zip";
                string xml = $"<ModCatalog><Mod><Name>Table</Name><InstallationPath>Table</InstallationPath><Version>1.0</Version><DownloadFormat>{format}</DownloadFormat><DownloadUrl>{WebUtility.HtmlEncode(Source.AbsoluteUri)}</DownloadUrl></Mod></ModCatalog>";
                HttpResponseMessage feed = new(HttpStatusCode.OK) { Content = new StringContent(xml, Encoding.UTF8, "text/plain") };
                feed.Headers.ETag = new("\"feed\"", isWeak: true);
                return Task.FromResult(feed);
            }
            if (uri == Source)
            {
                if (!singleFile)
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = Download } });
                }
                const string form = """<form action="https://drive.usercontent.google.com/download"><input name="id" value="fixture"><input name="confirm" value="token"></form>""";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(form, Encoding.UTF8, "text/html") });
            }
            return Task.FromResult(uri == Download
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Package) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
