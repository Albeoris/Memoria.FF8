using System.Net;
using System.Text.Json;
using Memoria.FF8.Platform;

namespace Memoria.FF8.Mods.Tests;

public sealed class Ff7LanguageAcquisitionTests
{
    private const string Id = "ff7-russian-ffrtt";
    private const string Version = "1.3.6";
    private const string Digest = "6b987663eb8cf45abde9a75ca2bb564c3e676888cf26c77b195307ed77d9e68e";
    private static readonly GameLanguageProfile English = new(ModLibraryProfile.Ff7Edition, "en");
    private static readonly OfficialModComponent Translation = new(Id, "Memoria", "Memoria/" + Id, Id, "FINAL FANTASY VII · FFRTT", "Russian text", "FFVII", "memoria-native", "download", true,
        new("FFVIII", ["Classic", "Remastered"], ["*"]), new(Version, "[0.9.40,)", Id + "-v" + Version, "", new("https://example.test/translation.zip", 9992879, 9991065, Digest)))
    {
        RequiresExplicitEnable = true
    };

    [Fact]
    public void ReviewedTranslationRequiresTheExactOfficialReleaseAndKeepsItsOriginalDescriptor()
    {
        RemoteModEntry original = Translation.ToEntry();
        RemoteModEntry projected = Assert.IsType<RemoteModEntry>(LanguagePackages.LanguageEntry(original));
        Assert.False(LanguagePackages.IsLanguage(original));
        Assert.True(LanguagePackages.IsLanguage(projected));
        Assert.Same(original.Official, projected.Official);
        Assert.Null(projected.Official!.LanguageOffers);
        Assert.True(projected.Official.RequiresExplicitEnable);
        Assert.True(original.IsSameRelease(projected));
        LanguageOfferMetadata metadata = Assert.Single(projected.LanguageOffers);
        Assert.Equal("ru", metadata.Locale);
        Assert.True(Assert.Single(metadata.NativeVariants).Matches(English));

        OfficialModRelease release = Translation.Latest!;
        Assert.Null(LanguagePackages.LanguageEntry((Translation with { Latest = release with { Version = "1.3.7" } }).ToEntry()));
        Assert.Null(LanguagePackages.LanguageEntry((Translation with { Latest = release with { Artifact = release.Artifact with { Sha256 = new string('a', 64) } } }).ToEntry()));
        Assert.Null(LanguagePackages.LanguageEntry((Translation with { Id = "different-translation" }).ToEntry()));
        Assert.Null(LanguagePackages.LanguageEntry((Translation with { Category = "Memoria" }).ToEntry()));
        Assert.Null(LanguagePackages.LanguageEntry((Translation with { Latest = null }).ToEntry()));
        Assert.Null(LanguagePackages.LanguageEntry(original with { SourceId = RemoteModCatalogAdapter.SourceId }));
    }

    [Fact]
    public void LanguageFeedValidatesTheNativeFf7BaseAgainstTheComponentTarget()
    {
        OfficialModComponent component = Translation with
        {
            DefaultEnabled = false,
            RequiresExplicitEnable = false,
            Target = Translation.Target with { Languages = ["en"] },
            LanguageOffers = [new("ru", "Translation", "ru", [new(ModLibraryProfile.Ff7Edition, "en")])]
        };
        OfficialCatalogSnapshot catalog = OfficialModCatalog.Parse(Catalog(component), languageIndex: true);
        RemoteModEntry entry = Assert.Single(catalog.LanguageEntries());
        Assert.True(Assert.Single(Assert.Single(entry.LanguageOffers).NativeVariants).Matches(English));
        Assert.Null(entry.ProjectedLanguageOffers);
        Assert.Throws<InvalidDataException>(() => OfficialModCatalog.Parse(Catalog(component with { Target = component.Target with { Languages = ["de"] } }), languageIndex: true));
        Assert.Throws<InvalidDataException>(() => OfficialModCatalog.Parse(Catalog(component with { Category = "Localization" }), languageIndex: true));
        Assert.Throws<InvalidDataException>(() => OfficialModCatalog.Parse(Catalog(component with { LanguageOffers = [new("ru", "Translation", "ru", [new("Classic", "en")])] }), languageIndex: true));
    }

    [Fact]
    public async Task OrdinaryReleaseAppearsInBothViewsAndCancelledAcquisitionLeavesNoInstallation()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        using TempDirectory temp = new();
        string cache = Directory.CreateDirectory(Path.Combine(temp.Path, "catalog")).FullName;
        File.WriteAllBytes(OfficialModCatalog.CachePath(cache, false), Catalog(Translation));
        string mods = Path.Combine(temp.Path, "Mods");
        const string profile = "FFVII/en/fixture";
        using ModRuntime runtime = new(temp.Path, ModCompatibility.IsCompatibleWithFf7, watch: false, modsDirectory: mods, edition: English.Edition, language: English.ResourceLanguage);
        ModPackageInstaller installer = new(ModPackageInstaller.StateDirectoryFor(mods), mods, profile, junctionSupported: false);
        using PendingArchive server = new();
        using HttpClient client = new(server);
        await using ModLibraryService library = new(Path.Combine(temp.Path, "library"), installer, runtime, profile, false, client, officialCacheDirectory: cache, officialSupported: true);
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        while (library.View.Revision == 0)
        {
            await Task.Delay(25, timeout.Token);
        }
        ModLibrarySnapshot snapshot = library.View;
        RemoteModEntry original = Assert.Single(snapshot.Catalog.Entries, entry => entry.Id == Translation.CatalogId);
        RemoteModEntry projected = Assert.Single(snapshot.LanguageEntries, entry => entry.Id == Translation.CatalogId);
        Assert.Same(original.Official, projected.Official);
        Assert.Null(installer.CompatibilityError(original));
        Assert.True(new ModCatalogScope(ModCatalogGame.Ff7, profile).Includes(original));
        GameLanguageOffer offer = Assert.Single(Ff7LanguageSelection.CreateInventory("en", runtime, snapshot).Groups.SelectMany(group => group.Offers), item => !item.IsOriginal);
        Assert.True(offer.CanSelect);
        Assert.True(offer.RequiresAcquisition);
        Assert.Equal(Translation.Latest!.Artifact.Size, offer.DownloadBytes);
        GameLanguageOffer unsupported = Assert.Single(Ff7LanguageSelection.CreateInventory("fr", runtime, snapshot).Groups.SelectMany(group => group.Offers), item => !item.IsOriginal);
        Assert.False(unsupported.CanSelect);
        GameLanguageProfile classic = new("Classic", "en");
        Assert.All(GameLanguageInventory.Create([classic], classic, [], [], snapshot.LanguageEntries).Groups.SelectMany(group => group.Offers), item => Assert.True(item.IsOriginal));

        GameLanguageOffer stale = offer with { Release = projected with { Version = "1.0.0" } };
        await Assert.ThrowsAsync<InvalidOperationException>(() => library.AcquireLanguageAsync(stale, installer, timeout.Token));
        ModPackageInstaller wrongBase = new(ModPackageInstaller.StateDirectoryFor(mods), mods, "FFVII/fr/fixture", junctionSupported: false);
        await Assert.ThrowsAsync<NotSupportedException>(() => library.AcquireLanguageAsync(offer, wrongBase, timeout.Token));
        Assert.False(server.Requested.Task.IsCompleted);
        using CancellationTokenSource cancellation = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        Task<string?> acquisition = library.AcquireLanguageAsync(offer, installer, cancellation.Token);
        await server.Requested.Task.WaitAsync(timeout.Token);
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => acquisition);
        Assert.Null(installer.GetStatus(original));
        Assert.False(Directory.Exists(Path.Combine(mods, "Memoria", Id)));

        library.DownloadAndInstall(original);
        while (!library.View.Jobs.Any(job => job.Entry.Id == original.Id && job.CanPause) || !library.View.LanguageJobs.Any(job => job.Entry.Id == projected.Id && job.CanResume))
        {
            await Task.Delay(25, timeout.Token);
        }
        Assert.NotEqual(Assert.Single(library.View.Jobs).Id, Assert.Single(library.View.LanguageJobs).Id);
    }

    private static byte[] Catalog(OfficialModComponent component)
    {
        return JsonSerializer.SerializeToUtf8Bytes(new { schemaVersion = 1, sourceId = OfficialModCatalog.SourceId, revision = 1, publishedAt = DateTimeOffset.UnixEpoch, components = new[] { component } }, OfficialModCatalog.Json);
    }

    private sealed class PendingArchive : HttpMessageHandler
    {
        public TaskCompletionSource Requested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsoluteUri == Translation.Latest!.Artifact.Url)
            {
                Requested.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            return new(HttpStatusCode.NotFound);
        }
    }

    private sealed class TempDirectory : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("ff7-acquire-").FullName;

        public void Dispose()
        {
            Directory.Delete(Path, true);
        }
    }
}
