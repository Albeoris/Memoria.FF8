using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Memoria.FF8.Mods;
using Memoria.FF8.Mods.Localization;
using Memoria.FF8.Resources.Localization;
using IO = System.IO;

namespace Memoria.FF8.Tests;

/// <summary>Isolated official feed and downloadable FFVII text package. All HTTP requests stay in memory.</summary>
public sealed class Ff7LanguageFixture : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly DirectoryInfo root = TestResources.CreatePhysicalTempSubdirectory("memoria-ff7-language-");
    private readonly HttpClient client;
    private readonly FixtureServer server;
    public string Directory => root.FullName;
    public ModRuntime Mods { get; }
    public ModLibraryService Library { get; }
    public int Downloads => server.Downloads;

    public Ff7LanguageFixture(bool useReadGenerations = false)
    {
        string cache = root.CreateSubdirectory("catalog").FullName;
        string mods = root.CreateSubdirectory("Mods").FullName;
        string content = Path.Combine(Directory, "translation");
        LocalizationProject project = new()
        {
            Manifest = new() { TargetLanguage = "ru", MappingVersion = "ff7-1", CompatibleVariants = ["FF7:en"] },
            Entries = [new() { Category = "FF7", File = "ff7.credits", Key = "$en_ff7.credits_6", Source = "Credits", Target = "Титры" }]
        };
        Ff7Localization.WriteNew(project, content, "json", "single");
        const string id = "ff7-translation";
        OfficialModComponent component = new(id, "Memoria", "Memoria/" + id, id, "Translation", "FFVII test translation", "FFVII", "memoria-native", "download", false,
            new("FFVIII", ["Classic", "Remastered"], ["en"]), new("1.0.0", "[0.9.40,)", id + "-v1.0.0", "", new("https://example.test/translation.zip", 0, 0, "")))
        {
            LanguageOffers = [new("ru", "Translation", "ru", [new(ModLibraryProfile.Ff7Edition, "en")])],
            Dependencies = []
        };
        File.WriteAllBytes(Path.Combine(content, "mod.json"), JsonSerializer.SerializeToUtf8Bytes(new
        {
            component.Id, component.Name, package = "Localization", description = new { en = component.Description }, kind = "language", component.LanguageOffers
        }, Json));
        Dictionary<string, byte[]> payload = IO.Directory.EnumerateFiles(content, "*", SearchOption.AllDirectories)
            .Where(file => Path.GetFileName(file) != "mod.ini")
            .ToDictionary(file => Path.GetRelativePath(content, file).Replace('\\', '/'), File.ReadAllBytes);
        byte[] manifest = JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = 1, sourceId = OfficialModCatalog.SourceId, componentId = id, component.RuntimePackageId, component.Latest!.Version,
            component.Latest.EngineVersionRange, component.Target,
            files = payload.Select(item => new OfficialModFile(item.Key, item.Value.Length, Digest(item.Value), false))
        }, Json);
        using MemoryStream stream = new();
        using (ZipArchive zip = new(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "mod.manifest.json", manifest);
            foreach ((string name, byte[] bytes) in payload)
            {
                Add(zip, "payload/" + name, bytes);
            }
        }
        byte[] archive = stream.ToArray();
        OfficialModArtifact artifact = component.Latest.Artifact with { Size = archive.Length, UnpackedSize = manifest.Length + payload.Values.Sum(bytes => bytes.Length), Sha256 = Digest(archive) };
        component = component with { Latest = component.Latest with { Artifact = artifact } };
        File.WriteAllBytes(Path.Combine(cache, "languages-v1.json"), JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = 1, sourceId = OfficialModCatalog.SourceId, revision = 1, publishedAt = DateTimeOffset.UnixEpoch, components = new[] { component }
        }, Json));
        OfficialModCatalog.Parse(File.ReadAllBytes(Path.Combine(cache, "languages-v1.json")), languageIndex: true);
        server = new(artifact.Url, archive);
        client = new(server);
        Mods = new(Directory, ModCompatibility.IsCompatibleWithFf7, watch: useReadGenerations, modsDirectory: mods, edition: ModLibraryProfile.Ff7Edition, language: "en", useReadGenerations: useReadGenerations, observePackagePublications: !useReadGenerations);
        Mods.PreparePending(force: true);
        Mods.CommitPending();
        ModPackageInstaller installer = ModLibraryProfile.CreateInstaller(mods, Directory, ModLibraryProfile.Ff7Edition, "en", false, Mods.PreferencesDirectory);
        Library = new(Path.Combine(Directory, "library"), installer, Mods, "FFVII/en/" + ModLibraryProfile.Identity(mods, Directory, ModLibraryProfile.Ff7Edition, "en"), false, client, officialCacheDirectory: cache, officialSupported: true);
    }

    public async Task<GameLanguageOffer> RussianAsync(CancellationToken token)
    {
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        while (true)
        {
            GameLanguageInventory inventory = Ff7LanguageSelection.CreateInventory("en", Mods, Library.View);
            if (inventory.Groups.SingleOrDefault(group => group.DisplayTag == "ru") is { } group)
            {
                return group.Offers.Single();
            }
            await Task.Delay(25, timeout.Token).ConfigureAwait(false);
        }
    }

    private static string Digest(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static void Add(ZipArchive zip, string name, byte[] bytes)
    {
        using Stream entry = zip.CreateEntry(name).Open();
        entry.Write(bytes);
    }

    private sealed class FixtureServer(string url, byte[] archive) : HttpMessageHandler
    {
        public int Downloads;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri?.AbsoluteUri != url)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }
            Interlocked.Increment(ref Downloads);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(archive) });
        }
    }

    public void Dispose()
    {
        Library.StopAsync().GetAwaiter().GetResult();
        Mods.Dispose();
        client.Dispose();
        root.Delete(recursive: true);
    }
}
