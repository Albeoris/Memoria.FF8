using Memoria.FF8.Mods;

namespace Memoria.Launcher.Tests;

public sealed class LauncherModFilterTests
{
    [Fact]
    public void MemoriaPackageIsFirstAndExpandsWithoutLosingOtherMods()
    {
        RemoteModEntry entry = new(OfficialModCatalog.SourceId, OfficialModCatalog.GirlNextDoor.CatalogId, "Girl Next Door", "1") { Official = OfficialModCatalog.GirlNextDoor };
        LauncherWindow.LauncherModRow external = new("external", "A mod", "", "Gameplay", null, null);
        LauncherWindow.LauncherModRow official = new("official", entry.Name, "", "Memoria", null, entry);
        LauncherWindow.LauncherModRow[] rows = [external, official];
        Assert.Equal(["Memoria", "A mod"], LauncherWindow.GroupLauncherModRows(rows, false).Select(row => row.Name));
        Assert.Equal(["Memoria", "Girl Next Door", "A mod"], LauncherWindow.GroupLauncherModRows(rows, true).Select(row => row.Name));
        Assert.Same(official, LauncherWindow.GroupLauncherModRows(rows, true)[1]);
        Assert.Equal([external], LauncherWindow.GroupLauncherModRows([external], false));
        Assert.Empty(LauncherWindow.GroupLauncherModRows([], false));
    }

    [Fact]
    public void InstalledBundledComponentsUseTheRuntimeGroupIdentity()
    {
        ModPackage package = new(ModRuntime.Ff7EnemyIntegrationPackageId, "FF7 Enemy Integration", ModFormat.Memoria, null, true, ModEffectiveStatus.Active, "") { IsBundled = true };
        ModPackageView installed = new(package, ModEffectiveStatus.Active, "Active", null, false, true);
        LauncherWindow.LauncherModRow row = new("installed", package.Name, "", "Memoria", installed, null);
        Assert.Equal(ModRuntime.MemoriaPackageId, ModRuntime.SettingsGroupId(package));
        Assert.True(LauncherWindow.MatchesLauncherModFilter(row.Name, "", row.Category, "FF7", null, installed: package));
        Assert.False(LauncherWindow.MatchesLauncherModFilter(row.Name, "", row.Category, "FFVIII", null, installed: package));
        Assert.False(LauncherWindow.MatchesLauncherModFilter(row.Name, "", row.Category, "7H", null, installed: package));
        Assert.Equal(["Memoria"], LauncherWindow.GroupLauncherModRows([row], false).Select(item => item.Name));
        Assert.False((row with { Installed = installed with { Package = package with { Id = "Memoria/unrelated", IsBundled = false } } }).IsMemoria);
    }

    [Theory]
    [InlineData("audio", null, true)]
    [InlineData("voices", "Audio", true)]
    [InlineData("voices", "Gameplay", false)]
    [InlineData("missing", null, false)]
    [InlineData("", "Audio", true)]
    public void SearchMatchesNamesAndDescriptionsWithinSelectedCategory(string search, string? category, bool expected)
    {
        Assert.Equal(expected, LauncherWindow.MatchesLauncherModFilter("Audio pack", "New character voices", "Audio", search, category));
    }
    [Fact]
    public void CatalogAndManualPackagesIdentifySeventhHeavenAcrossGameAndSourceSearches()
    {
        RemoteModEntry ff7 = new(SeventhHeavenCatalog.SourceId, Guid.NewGuid(), "Example", "1.0") { Links = ["iros://Url/https$example.test/file.iro"] };
        RemoteModEntry ff8 = ff7 with { SourceId = RemoteModCatalogAdapter.SourceId };
        ModPackage manual = new("SeventhHeaven/sample", ff7.Name, ModFormat.SeventhHeaven, null, true, ModEffectiveStatus.Active, "");
        LauncherWindow.LauncherModRow row = new("catalog", ff7.Name, "", "Audio", null, ff7);
        Assert.Equal("FFVII · Example", row.DisplayName);
        foreach (string query in new[] { "ff7", "FFVII", "7th Heaven", "7th-heaven", "7H" })
        {
            Assert.True(LauncherWindow.MatchesLauncherModFilter(row.Name, "", row.Category, query, "Audio", ff7));
            Assert.True(LauncherWindow.MatchesLauncherModFilter(row.Name, "", row.Category, query, "Audio", installed: manual));
            Assert.False(LauncherWindow.MatchesLauncherModFilter(row.Name, "", row.Category, query, "Field", ff7));
            Assert.False(LauncherWindow.MatchesLauncherModFilter(row.Name, "FFVIII", row.Category, query, null, ff8));
        }
        Assert.True(LauncherWindow.MatchesLauncherModFilter(row.Name, "", row.Category, "Junction VIII", null, ff8));
        Assert.False(LauncherWindow.MatchesLauncherModFilter(row.Name, "", row.Category, "FF8", null, ff7));
        ModLibrarySnapshot snapshot = new(0, new([ff7, ff8], null, false, false, null), [], "Remastered/en/test", false);
        Assert.Null(LauncherWindow.LauncherModDownloadBlocker(ff7, snapshot));
        Assert.NotNull(LauncherWindow.LauncherModDownloadBlocker(ff8, snapshot));
    }

    [Fact]
    public void CategoryCountsReflectOnlyTheProvidedTabAndSearchResults()
    {
        var categories = LauncherWindow.CreateLauncherModCategories(["Audio", "audio", "Field", ""]);
        Assert.Equal(["All categories (4)", "Audio (2)", "Field (1)"], categories.Select(category => category.ToString()));
        Assert.Equal(["All categories (0)"], LauncherWindow.CreateLauncherModCategories([]).Select(category => category.ToString()));
    }

    [Fact]
    public void SelectionSurvivesPollingAndFallsBackWhenFilteredOut()
    {
        Assert.Equal("second", LauncherWindow.SelectLauncherModKey(["first", "second"], "second"));
        Assert.Equal("first", LauncherWindow.SelectLauncherModKey(["first"], "second"));
        Assert.Null(LauncherWindow.SelectLauncherModKey([], "second"));
    }

    [Fact]
    public void OfflineOfficialSeedExplainsWhyMissingDownloadCannotBeQueued()
    {
        OfficialModComponent component = OfficialModCatalog.GirlNextDoor with { Latest = null };
        RemoteModEntry entry = new(OfficialModCatalog.SourceId, component.CatalogId, component.Name, "") { Official = component };
        ModLibrarySnapshot snapshot = new(0, new([entry], null, false, false, null), [], "Classic/en/test", true) { OfficialSupported = true };
        Assert.True(LauncherWindow.IsLauncherDownloadComponent(entry));
        Assert.Contains("No download is published", LauncherWindow.LauncherModDownloadBlocker(entry, snapshot));
        Assert.Equal("Requires a newer engine", LauncherWindow.LauncherModDownloadBlocker(entry with { CompatibilityError = "Requires a newer engine" }, snapshot));
        Assert.False(LauncherWindow.IsLauncherDownloadComponent(entry with { Official = component with { Delivery = "engine" } }));
    }

    [Fact]
    public void PublishedSupportedOfficialDownloadPassesTheSameGateAsTheBulkAction()
    {
        OfficialModArtifact artifact = new("https://example.invalid/mod.zip", 10, 20, new string('a', 64));
        OfficialModComponent component = OfficialModCatalog.GirlNextDoor with { Latest = new("1.0.0", "[1.0.0,)", "v1.0.0", "", artifact) };
        RemoteModEntry entry = new(OfficialModCatalog.SourceId, component.CatalogId, component.Name, component.Latest.Version) { Official = component, Links = [artifact.Url] };
        ModLibrarySnapshot snapshot = new(0, new([entry], null, false, false, null), [], "Classic/en/test", false) { OfficialSupported = true };
        Assert.Null(LauncherWindow.LauncherModDownloadBlocker(entry, snapshot));
        Assert.NotNull(LauncherWindow.LauncherModDownloadBlocker(entry, snapshot with { OfficialSupported = false }));
        Assert.NotNull(LauncherWindow.LauncherModDownloadBlocker(entry with { IsStale = true }, snapshot));
    }
    [Fact]
    public void DownloadedAndManagedEntriesRemainReachableWithoutTheOnlineCatalog()
    {
        RemoteModEntry retained = new("source", Guid.NewGuid(), "Installed mod", "1");
        RemoteModEntry archive = new("source", Guid.NewGuid(), "Cached mod", "1");
        RemoteModEntry cancelled = new("source", Guid.NewGuid(), "Discarded mod", "1");
        ModLibraryJob Job(RemoteModEntry entry) => new(Guid.NewGuid(), entry, "Cancelled", 0, null, 0, null, null, false, false, false, false, false);
        ModLibrarySnapshot snapshot = new(0, new([], null, false, false, null), [Job(retained), Job(archive) with { CanDeleteDownload = true }, Job(cancelled)], "Classic/en/test", true)
        {
            Installations = [new(retained.SourceId, retained.Id, "1", "owned", false) { CanUninstall = true }]
        };
        RemoteModEntry[] entries = LauncherWindow.LauncherKnownModEntries(snapshot).ToArray();
        Assert.Equal([retained.Id, archive.Id], entries.Select(entry => entry.Id));
        Assert.All(entries, entry => Assert.True(entry.IsStale));
        RemoteModEntry current = retained with { Version = "2" };
        Assert.Equal("2", LauncherWindow.LauncherKnownModEntries(snapshot with { Catalog = new([current], null, false, false, null) }).First().Version);
    }

    [Fact]
    public void Ff7TranslationListedInBothCatalogsKeepsItsOrdinaryDownloadAction()
    {
        OfficialModComponent component = new("translation", "Memoria", "Memoria/translation", "Translation", "Translation", "", "FFVII", "memoria-native", "download", false, new("FFVIII", ["Classic"], ["en"]), null);
        RemoteModEntry ordinary = new(OfficialModCatalog.SourceId, component.CatalogId, component.Name, "1") { Official = component, Links = ["https://example.test/translation.zip"] };
        RemoteModEntry language = ordinary with { Official = component with { LanguageOffers = [new("ru", "Translation", "ru", [new(ModLibraryProfile.Ff7Edition, "en")])] } };
        ModLibrarySnapshot snapshot = new(1, new([ordinary], null, false, false, null), [], "FFVII/en/test", true) { LanguageEntries = [language], OfficialSupported = true };

        Assert.Same(ordinary, Assert.Single(LauncherWindow.LauncherKnownModEntries(snapshot)));
        Assert.Null(LauncherWindow.LauncherModDownloadBlocker(ordinary, snapshot));
        Assert.Equal(Ui.Get("Mods.ManageInLanguage"), LauncherWindow.LauncherModDownloadBlocker(language, snapshot));
    }

    [Fact]
    public void OfflineLanguageJobsAndPreviouslyKnownJunctionReceiptsStayOutOfOrdinaryMods()
    {
        RemoteModEntry ilp = new(RemoteModCatalogAdapter.SourceId, Guid.Parse("3d7436a1-2cd7-4503-821a-910b0f7aa7e3"), "ILP", "1.8");
        RemoteModEntry succession = new(RemoteModCatalogAdapter.SourceId, Guid.Parse("bdd7d71d-8ffd-4aa5-93c1-bf5ae182ad66"), "Succession", "1.10");
        RemoteModEntry ordinary = new(RemoteModCatalogAdapter.SourceId, Guid.NewGuid(), "Ordinary package", "1.0");
        ModLibraryJob Job(RemoteModEntry entry) => new(Guid.NewGuid(), entry, "Paused", 0, null, 0, null, null, false, true, false, false, false);
        ModLibrarySnapshot snapshot = new(1, new([], null, false, true, "Offline"), [Job(ilp), Job(succession), Job(ordinary)], "Classic/en/test", true);

        Assert.Equal(ordinary.Id, Assert.Single(LauncherWindow.LauncherKnownModEntries(snapshot)).Id);
        Assert.Equal("Manage this package in Language.", LauncherWindow.LauncherModDownloadBlocker(ilp, snapshot));
    }
}
