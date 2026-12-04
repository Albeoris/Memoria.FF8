using System.IO.Compression;
using System.Net;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Ui;
using Bitmap = SkiaSharp.SKBitmap;

namespace Memoria.FF8.App.Tests;

public sealed class ModCatalogUiTests
{
    [Fact]
    public void CatalogGroupsOfficialComponentsFirstAndOpensSharedSettings()
    {
        Library service = new();
        service.UseOfficialProfile();
        OfficialModComponent girl = OfficialModCatalog.GirlNextDoor;
        OfficialModArtifact artifact = new("https://example.invalid/component.zip", 1000, 1200, new('a', 64));
        girl = girl with { Latest = new("1.0.0", "[0.8.10,)", "memoria-girl-next-door-v1.0.0", "", artifact) };
        RemoteModEntry official = new(OfficialModCatalog.SourceId, girl.CatalogId, girl.Name, "1.0.0") { Official = girl, Links = [artifact.Url] };
        OfficialModComponent another = girl with { Id = "another-cover", RuntimePackageId = "Memoria/Another", SettingsKey = "Another", Name = "Another" };
        RemoteModEntry second = official with { Id = another.CatalogId, Official = another, Name = another.Name };
        RemoteModEntry external = service.View.Catalog.Entries[0] with { Name = "AAA external", Author = "Memoria" };
        service.Publish(entries: [external, second, official]);
        MenuController menu = Menu(service);
        Assert.Equal(["Memoria", "AAA external"], menu.Entries.Select(entry => entry.Label));
        UiView view = Arrange(menu);
        using Bitmap bitmap = new(1280, 896);
        using (PreviewCanvas canvas = new(bitmap))
        {
            view.Draw(canvas, new UiTheme());
        }
        Assert.Equal("Components", Assert.IsType<UiButton>(Element(view, "library-primary")).Text);
        Assert.Contains(menu.CurrentScreen.Details(menu), line => line.Contains(girl.Name));
        Element(view, "library-primary").Key(UiKey.Confirm);
        Assert.Equal("mod-settings", menu.ScreenId);
        Assert.Contains(menu.Entries, entry => entry.Id == "official-memoria-girl-next-door");
        Assert.Contains(menu.Entries, entry => entry.Id == "official-another-cover");
        menu.Execute(new("official-setting", official.SourceId + ":" + official.Id, Value: "enable"));
        Assert.Equal(["enable:Girl Next Door"], service.Commands);
        menu.Back();
        service.Publish(entries: [official, external, second]);
        menu.RefreshModView();
        Assert.Equal("Components", Assert.IsType<UiButton>(Element(Arrange(menu), "library-primary")).Text);
        menu.Push("mods-catalog-search");
        foreach (char letter in girl.Name)
        {
            menu.EnterModSearchCharacter(letter);
        }
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("Memoria", Assert.Single(menu.Entries).Label);
        Guid jobId = Guid.NewGuid();
        service.Publish(jobs: [Job(jobId, official, "Downloading", pause: true)]);
        menu.RefreshModView();
        menu.Push("mods-downloads");
        Arrange(menu);
        Assert.Equal(girl.Name, Assert.Single(menu.Entries).Label);
        Assert.Contains(girl.Name, menu.CurrentScreen.Details(menu));
    }

    [Fact]
    public void NamespacedCatalogMatchesInstalledPreviousDescriptorWithoutDuplicateRow()
    {
        string root = Path.Combine(Path.GetTempPath(), "mod-catalog-identity-" + Guid.NewGuid().ToString("N"));
        string folder = Path.Combine(root, "Mods", "Memoria", "Retained Folder");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "mod.json"), """{"id":"girl-next-door","name":"Girl Next Door","package":"Memoria","description":{"en":"Read the magazine."}}""");
        try
        {
            Library service = new();
            OfficialModComponent component = OfficialModCatalog.GirlNextDoor;
            service.UseOfficialProfile();
            service.Publish(entries: [new(OfficialModCatalog.SourceId, component.CatalogId, component.Name, "") { Official = component }]);
            using ModRuntime mods = new(root, watch: false);
            Assert.True(mods.PreparePending(force: true));
            Assert.True(mods.CommitPending());
            MenuController menu = new();
            menu.ConnectMods(mods);
            menu.ConnectModLibrary(service);
            menu.Open("mods");
            menu.Execute(new("mod-settings-open", "Memoria"));
            UiView view = Arrange(menu);
            Assert.Contains(Descendants(view.Root), element => element.Id == "mod-setting-component/girl-next-door");
            Assert.DoesNotContain(Descendants(view.Root), element => element.Id == "official-memoria-girl-next-door");
            menu.DisconnectMods();
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OfficialSettingsRemainVisibleOfflineAndFollowStableIdentityDuringDownload()
    {
        Library service = new();
        OfficialModComponent girl = OfficialModCatalog.GirlNextDoor;
        RemoteModEntry seed = new(OfficialModCatalog.SourceId, girl.CatalogId, girl.Name, "") { Official = girl, CompatibilityError = "Refresh the official catalog when online." };
        service.UseOfficialProfile();
        service.Publish(entries: [seed]);
        using ModRuntime mods = new(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")), watch: false);
        MenuController menu = new();
        menu.ConnectMods(mods);
        menu.ConnectModLibrary(service);
        menu.Open("mods");
        Assert.Contains(menu.Entries, entry => entry.Id == "Memoria" && entry.Help.Contains("Not downloaded"));
        menu.Execute(new("mod-settings-open", "Memoria"));
        Assert.Equal("mod-settings", menu.ScreenId);
        UiButton unavailable = Assert.IsType<UiButton>(Element(Arrange(menu), "official-memoria-girl-next-door"));
        Assert.False(unavailable.Enabled);
        Assert.Contains("Girl Next Door", unavailable.Text);

        OfficialModArtifact artifact = new("https://example.invalid/cover.zip", 1000, 1200, new('a', 64));
        girl = girl with { Latest = new("1.0.0", "[0.8.10,)", "memoria-girl-next-door-v1.0.0", "", artifact) };
        RemoteModEntry available = seed with { Official = girl, Version = "1.0.0", CompatibilityError = null, Links = [artifact.Url] };
        service.Publish(entries: [available]);
        menu.RefreshModView();
        UiView ready = Arrange(menu);
        UiButton action = Assert.IsType<UiButton>(Element(ready, "official-memoria-girl-next-door"));
        ready.Focus(action);
        Assert.Contains("Download & enable", action.Text);
        action.Key(UiKey.Confirm);
        Assert.Equal(["enable:Girl Next Door"], service.Commands);

        OfficialModComponent another = girl with { Id = "another-cover", RuntimePackageId = "Memoria/Another", SettingsKey = "Another", Name = "Another" };
        Guid jobId = Guid.NewGuid();
        service.Publish(entries: [available with { Id = another.CatalogId, Official = another, Name = another.Name }, available], jobs: [Job(jobId, available, "Downloading", pause: true, cancel: true)]);
        menu.RefreshModView();
        Assert.Equal("official-memoria-girl-next-door", Arrange(menu).FocusedElement?.Id);
        Assert.Contains("Downloading", Assert.IsType<UiButton>(Element(Arrange(menu), "official-memoria-girl-next-door")).Text);
        menu.DisconnectMods();
    }

    [Fact]
    public void InstalledKeepsPendingDownloadActivityReachable()
    {
        Library service = new();
        service.Publish(jobs: [Job(Guid.NewGuid(), service.View.Catalog.Entries[0], "Downloading", pause: true)]);
        using ModRuntime mods = new(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")), watch: false);
        MenuController menu = new();
        menu.ConnectMods(mods);
        menu.ConnectModLibrary(service);
        menu.Open("mods");
        UiView view = Arrange(menu);
        UiButton activity = Assert.IsType<UiButton>(Element(view, "downloads-tab"));
        Assert.True(activity.Bounds.Width > 0);
        Assert.Contains("1", activity.Text);
        activity.Key(UiKey.Confirm);
        Assert.Equal("mods-downloads", menu.ScreenId);
        menu.DisconnectMods();
    }

    [Fact]
    public async Task InstalledInspectorConfirmsLocalDeletionAndPreservesNeighborFiles()
    {
        string root = Path.Combine(Path.GetTempPath(), "mod-local-delete-ui-" + Guid.NewGuid().ToString("N"));
        string junction = Path.Combine(root, "Mods", "Junction");
        string package = Path.Combine(junction, "Local");
        Directory.CreateDirectory(package);
        File.WriteAllText(Path.Combine(package, "mod.xml"), $"<ModInfo><ID>{Guid.NewGuid()}</ID><Name>Local package</Name><Version>1</Version></ModInfo>");
        string neighbor = Path.Combine(junction, "notes.txt");
        File.WriteAllText(neighbor, "Keep this file.");
        try
        {
            using ModRuntime mods = new(root, watch: false);
            mods.PreparePending(true);
            mods.CommitPending();
            MenuController menu = new();
            menu.ConnectMods(mods);
            menu.Open("mods");

            Element(Arrange(menu), "mod-actions").Key(UiKey.Confirm);
            menu.Execute(Assert.Single(menu.Entries, action => action.Id == "delete-local").Action!);
            Assert.Equal("mods-confirm-delete", menu.ScreenId);
            menu.Navigate(MenuInput.Confirm);
            Assert.Equal("mods", menu.ScreenId);
            Assert.True(Directory.Exists(package));

            Element(Arrange(menu), "mod-actions").Key(UiKey.Confirm);
            menu.Execute(Assert.Single(menu.Entries, action => action.Id == "delete-local").Action!);
            menu.Navigate(MenuInput.Down);
            menu.Navigate(MenuInput.Confirm);
            using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            while (menu.Message.Length == 0)
            {
                menu.RefreshModView();
                await Task.Delay(20, deadline.Token);
            }
            Assert.Equal("Mod removed.", menu.Message);
            Assert.False(Directory.Exists(package));
            Assert.Equal("Keep this file.", File.ReadAllText(neighbor));
            menu.DisconnectMods();
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void InstalledPackageActionsExposeReinstallAndUninstallDespiteAnOldDownload()
    {
        string root = Path.Combine(Path.GetTempPath(), "mod-installed-actions-" + Guid.NewGuid().ToString("N"));
        string folder = Path.Combine(root, "Mods", "Junction", "Installed");
        Directory.CreateDirectory(folder);
        Library library = new();
        RemoteModEntry entry = library.View.Catalog.Entries[0];
        File.WriteAllText(Path.Combine(folder, "mod.xml"), $"<ModInfo><ID>{entry.Id}</ID><Name>{entry.Name}</Name><Version>{entry.Version}</Version></ModInfo>");
        try
        {
            using ModRuntime mods = new(root, watch: false);
            mods.PreparePending(true);
            mods.CommitPending();
            ModPackage package = Assert.Single(mods.InstalledPackages);
            library.Managed(entry, entry.Version, packageId: package.Id);
            library.AllowUninstall();
            library.Publish(jobs: [Job(Guid.NewGuid(), entry, "Installed")]);
            MenuController menu = new();
            menu.ConnectMods(mods);
            menu.ConnectModLibrary(library);
            menu.Open("mods");
            Element(Arrange(menu), "mod-actions").Key(UiKey.Confirm);

            MenuEntry reinstall = Assert.Single(menu.Entries, action => action.Label == "Reinstall");
            menu.Execute(reinstall.Action!);
            if (menu.ScreenId == "mods")
            {
                Element(Arrange(menu), "mod-actions").Key(UiKey.Confirm);
            }
            MenuEntry uninstall = Assert.Single(menu.Entries, action => action.Id == "package-uninstall");
            menu.Execute(uninstall.Action!);
            Assert.Equal("mods-library-confirm", menu.ScreenId);
            Assert.Single(library.Commands);
            Element(Arrange(menu), "library-confirm-action").Key(UiKey.Confirm);
            Assert.Equal(["download-and-Reinstall:" + entry.Name, "uninstall:" + entry.Name], library.Commands);
            menu.DisconnectMods();
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void SelectionInspectsSafelyAndInstallRequestsDownloadAndInstallation()
    {
        Library service = new();
        MenuController menu = Menu(service);
        UiView view = Arrange(menu);
        UiElement table = Element(view, "commands");
        table.Key(UiKey.Down);
        Element(Arrange(menu), "commands").Key(UiKey.Confirm);
        Assert.Empty(service.Commands);
        Assert.Contains("Package 02", menu.CurrentScreen.Details(menu));
        Element(Arrange(menu), "library-primary").Key(UiKey.Confirm);
        Assert.Equal(["download-and-install:Package 02"], service.Commands);
    }

    [Fact]
    public void DownloadWithoutInstallingWaitsForAnExplicitInstall()
    {
        Library service = new();
        MenuController menu = Menu(service);
        Element(Arrange(menu), "library-actions").Key(UiKey.Confirm);
        Element(Arrange(menu), "library-download-only").Key(UiKey.Confirm);
        Assert.Equal(["queue:Package 01"], service.Commands);
        RemoteModEntry entry = service.View.Catalog.Entries[0];
        Guid id = Guid.NewGuid();
        service.Publish(jobs: [Job(id, entry, "Ready to install", install: true)]);
        menu.RefreshModView();
        Assert.Equal("Install", Assert.IsType<UiButton>(Element(Arrange(menu), "library-primary")).Text);
        Assert.Single(service.Commands);
        Element(Arrange(menu), "library-primary").Key(UiKey.Confirm);
        Assert.Equal("install:" + id, service.Commands.Last());
    }

    [Fact]
    public void GalleryCatalogAllowsReadingWithoutSendingLivePackageCommands()
    {
        Library service = new();
        service.MarkStale();
        MenuController menu = new();
        menu.ConnectModLibrary(service);
        menu.ConnectModPreview(new(Path.GetTempPath()));
        menu.Open("debug-gallery", demo: true);
        menu.Push("mods-catalog");

        UiView view = Arrange(menu);
        Assert.Equal("mods-catalog", menu.ScreenId);
        Assert.Contains("Package 01", menu.CurrentScreen.Details(menu));
        Assert.False(Element(view, "library-refresh").Key(UiKey.Confirm));
        Assert.False(Element(view, "library-primary").Key(UiKey.Confirm));
        Assert.DoesNotContain(Descendants(view.Root), element => element.Id == "library-preview");

        Element(view, "library-actions").Key(UiKey.Confirm);
        view = Arrange(menu);
        Assert.False(Element(view, "library-download-only").Key(UiKey.Confirm));
        Element(view, "library-compare-two").Key(UiKey.Confirm);
        Assert.Equal("mods-compare-select", menu.ScreenId);
        Assert.Empty(service.Commands);
    }

    [Fact]
    public void CardsCompareCatalogMetadataAndOpenEitherModWithoutDownloading()
    {
        Library service = new();
        MenuController menu = Menu(service);
        Element(Arrange(menu), "library-actions").Key(UiKey.Confirm);
        Element(Arrange(menu), "library-compare-two").Key(UiKey.Confirm);
        Assert.Equal("mods-compare-select", menu.ScreenId);
        UiList candidates = Assert.IsType<UiList>(Element(Arrange(menu), "library-overlay-options"));
        Assert.Equal("Package 02", candidates.Items[0]);
        Assert.DoesNotContain("Package 01", candidates.Items);
        candidates.Key(UiKey.Confirm);
        Assert.Equal("mods-compare-cards", menu.ScreenId);
        UiView view = Arrange(menu, 640, 448);
        Assert.Contains(Descendants(Element(view, "library-card-left")).OfType<UiLabel>(), label => label.Text.Contains("Author 01"));
        Assert.Contains(Descendants(Element(view, "library-card-right")).OfType<UiLabel>(), label => label.Text.Contains("Author 02"));
        Element(view, "library-open-card-right").Key(UiKey.Confirm);
        Assert.Equal("mods-catalog", menu.ScreenId);
        Assert.Contains("Package 02", menu.CurrentScreen.Details(menu));
        Assert.Empty(service.Commands);
    }

    [Fact]
    public void AvailableArtworkUsesBothTheCardAndThumbnailAndMissingArtworkReclaimsReadingSpace()
    {
        Library service = new();
        RemoteModEntry first = service.View.Catalog.Entries[0] with { PreviewUrl = "https://example.invalid/fixture.png" };
        service.Publish(entries: [first, .. service.View.Catalog.Entries.Skip(1)]);
        MenuController menu = Menu(service);
        UiView view = Arrange(menu, 1280, 720);
        List<UiRect> artwork = [];
        using Bitmap bitmap = new(1280, 720);
        using (PreviewCanvas available = new(bitmap, (url, bounds) =>
        {
            Assert.Equal(first.PreviewUrl, url);
            artwork.Add(bounds);
            return true;
        }))
        {
            view.Draw(available, new VectorUiTheme());
        }
        Assert.Equal(2, artwork.Count);
        Assert.True(artwork[0].Width >= artwork[1].Width * 4);
        UiElement description = Element(view, "library-description");
        Assert.True(description.Bounds.Y >= artwork[0].Bottom);
        float coveredStart = description.Bounds.Y;

        using PreviewCanvas missing = new(bitmap);
        view.Draw(missing, new VectorUiTheme());
        Assert.True(description.Bounds.Y < coveredStart);
        Assert.Empty(service.Commands);
        RenderCatalogArtworkFixtureIfConfigured(menu);
    }

    [Fact]
    public void FiltersAndSortStayAvailableFromACompactToolbar()
    {
        Library service = new();
        MenuController menu = Menu(service);
        Element(Arrange(menu, 640, 448), "library-filters").Key(UiKey.Confirm);
        Assert.Equal("mods-library-filters", menu.ScreenId);
        UiView filters = Arrange(menu, 640, 448);
        Element(filters, "library-sort").Key(UiKey.Right);
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("Package 24", menu.Entries[0].Label);
        Assert.Empty(service.Commands);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OriginalComparisonOpensOnlyWhileItsSelectedCardRemainsOpen(bool stayOnCard)
    {
        string root = Path.Combine(Path.GetTempPath(), "mod-catalog-compare-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            Guid id = Guid.NewGuid();
            string catalog = $"<Catalog><Mods><Mod><ID>{id}</ID><Name>Comparison fixture</Name><LatestVersion><Version>1</Version><Link>iroj://Url/https$example.test/comparison.zip</Link></LatestVersion></Mod></Mods></Catalog>";
            using MemoryStream package = new();
            using (ZipArchive archive = new(package, ZipArchiveMode.Create, leaveOpen: true))
            {
                using StreamWriter manifest = new(archive.CreateEntry("mod.xml").Open());
                manifest.Write($"<ModInfo><ID>{id}</ID><Name>Comparison fixture</Name><Version>1</Version></ModInfo>");
            }
            TaskCompletionSource releaseDownload = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using HttpClient client = new(new ComparisonDownloadHandler(catalog, package.ToArray(), releaseDownload.Task));
            const string profile = "Classic/en/test";
            using ModRuntime mods = new(root, watch: false);
            ModPackageInstaller installer = new(Path.Combine(root, "state"), Path.Combine(root, "Mods"), profile);
            await using ModLibraryService library = new(Path.Combine(root, "cache"), installer, mods, profile, true, client);
            MenuController menu = new();
            menu.ConnectModLibrary(library);
            menu.ConnectModPreview(new(root));
            menu.Open("mods-catalog");
            using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(15));
            await WaitFor(() => library.View.Catalog.Entries.Count == 1);
            Element(Arrange(menu, 640, 448), "commands").Key(UiKey.Confirm);
            Element(Arrange(menu, 640, 448), "library-preview").Key(UiKey.Confirm);
            Assert.Equal("mods-library-confirm", menu.ScreenId);
            Assert.Empty(library.View.Jobs);
            Assert.Equal("library-back", Arrange(menu, 640, 448).FocusedElement?.Id);
            Element(Arrange(menu, 640, 448), "library-confirm-action").Key(UiKey.Confirm);
            Assert.Equal("mods-catalog", menu.ScreenId);
            if (!stayOnCard)
            {
                menu.Navigate(MenuInput.Cancel);
                Element(Arrange(menu, 640, 448), "commands").Key(UiKey.Confirm);
            }
            releaseDownload.SetResult();
            await WaitFor(() => library.View.Jobs.Any(job => job.CanPreview));
            Assert.Equal(stayOnCard ? "mods-preview" : "mods-catalog", menu.ScreenId);
            Assert.Single(library.View.Jobs, job => job.CanInstall);
            Assert.Empty(library.View.Installations);
            if (stayOnCard)
            {
                menu.Back();
                Assert.Equal("mods-catalog", menu.ScreenId);
            }

            async Task WaitFor(Func<bool> ready)
            {
                while (!ready())
                {
                    await Task.Delay(20, deadline.Token);
                }
                menu.RefreshModView();
            }
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void SnapshotRevisionPreservesSelectionAndDoesNotRebuildOnUnchangedFrame()
    {
        Library service = new();
        MenuController menu = Menu(service);
        UiView view = Arrange(menu);
        Element(view, "commands").Key(UiKey.Down);
        view = Arrange(menu);
        menu.RefreshModView();
        Assert.Same(view, menu.BuildView());
        service.Publish(entries: service.View.Catalog.Entries.Reverse().ToArray());
        menu.RefreshModView();
        Assert.Contains("Package 02", menu.CurrentScreen.Details(menu));
        Assert.Empty(service.Commands);
        service.Publish(entries: service.View.Catalog.Entries.Where(entry => entry.Name != "Package 02").ToArray());
        menu.RefreshModView();
        Arrange(menu);
        Assert.Contains("Package 02", menu.CurrentScreen.Details(menu));
    }

    [Fact]
    public void SearchOwnsTextAndFiltersSavedCatalogWithoutRefresh()
    {
        Library service = new();
        MenuController menu = Menu(service);
        menu.Push("mods-catalog-search");
        Assert.True(menu.IsModSearchEditing);
        foreach (char letter in "Author 02")
        {
            Assert.True(menu.EnterModSearchCharacter(letter));
        }
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("Package 02", Assert.Single(menu.Entries).Label);
        Assert.Empty(service.Commands);
    }

    [Fact]
    public void KeyboardCatalogSearchEditsInlineAndSupportsCaretDeletionAndSelectAll()
    {
        Library service = new();
        MenuController menu = Menu(service);
        Element(Arrange(menu, 1280, 720), "library-search").Key(UiKey.Confirm);
        Assert.Equal("mods-catalog", menu.ScreenId);
        Assert.True(menu.IsCatalogSearchEditing);
        foreach (char letter in "Author X02")
        {
            Assert.True(menu.EnterModSearchCharacter(letter));
        }
        UiView view = Arrange(menu, 1280, 720);
        Assert.IsType<UiMultilineEditor>(view.FocusedElement);
        menu.EditCatalogSearch(UiEditCommand.Home, false);
        for (int index = 0; index < 7; index++)
        {
            menu.EditCatalogSearch(UiEditCommand.Right, false);
        }
        menu.EditCatalogSearch(UiEditCommand.Delete, false);
        Assert.Equal("Package 02", Assert.Single(menu.Entries).Label);
        menu.EditCatalogSearch(UiEditCommand.SelectAll, false);
        menu.EditCatalogSearch(UiEditCommand.Backspace, false);
        Assert.Equal(service.View.Catalog.Entries.Count, menu.Entries.Count);
        menu.Navigate(MenuInput.Confirm);
        Assert.False(menu.IsCatalogSearchEditing);
        Assert.Equal("commands", Arrange(menu, 1280, 720).FocusedElement!.Id);
        Assert.Empty(service.Commands);
    }

    [Fact]
    public void ExpandedErrorIsOneScrollViewWithReachableEndingAt720()
    {
        Library service = new();
        string error = string.Join("\n", Enumerable.Repeat("The provider stopped before checking the file.", 90)) + "\nFinal diagnostic line.";
        ModLibraryJob failed = Job(Guid.NewGuid(), service.View.Catalog.Entries[0], "Needs attention") with { Error = error };
        service.Publish(jobs: [failed]);
        MenuController menu = Menu(service, "mods-downloads");
        Element(Arrange(menu, 1280, 720), "library-actions").Key(UiKey.Confirm);
        Element(Arrange(menu, 1280, 720), "library-more").Key(UiKey.Confirm);
        Assert.Equal("mods-library-details", menu.ScreenId);
        Assert.Empty(menu.Entries);
        UiView view = Arrange(menu, 1280, 720);
        using Bitmap bitmap = new(1280, 720);
        using PreviewCanvas canvas = new(bitmap);
        view.Draw(canvas, new VectorUiTheme());
        UiScrollPanel scroll = Assert.IsType<UiScrollPanel>(Element(view, "library-details-scroll"));
        Assert.Contains("Final diagnostic line.", Assert.IsType<UiLabel>(Assert.Single(scroll.Children)).Text);
        Assert.True(scroll.MaximumOffset > 0);
        menu.Navigate(MenuInput.Down);
        float offset = scroll.Offset;
        Assert.True(offset > 0);
        menu.HandleModsWheel(500, 450, -120);
        Assert.True(scroll.Offset > offset);
        for (int page = 0; page < 20; page++)
        {
            menu.Navigate(MenuInput.PageDown);
        }
        Assert.Equal(scroll.MaximumOffset, scroll.Offset);
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("mods-downloads", menu.ScreenId);
    }

    [Fact]
    public void ListPagingAndShoulderTabsHaveSeparateMeanings()
    {
        Library service = new();
        MenuController menu = Menu(service);
        UiView view = Arrange(menu);
        Element(view, "commands").Key(UiKey.PageDown);
        Assert.Equal("mods-catalog", menu.ScreenId);
        Assert.DoesNotContain("Package 01", menu.CurrentScreen.Details(menu));
        menu.Navigate(MenuInput.PageRight);
        Assert.Equal("mods-downloads", menu.ScreenId);
        menu.Navigate(MenuInput.PageLeft);
        Assert.Equal("mods-catalog", menu.ScreenId);
        Assert.Empty(service.Commands);
    }

    [Fact]
    public void DownloadActionsRespectCapabilitiesAndUnknownTotalRemainsUnknown()
    {
        Library service = new();
        Guid id = Guid.NewGuid();
        service.Publish(jobs: [Job(id, service.View.Catalog.Entries[0], "Downloading", pause: true, cancel: true)]);
        MenuController menu = Menu(service, "mods-downloads");
        Arrange(menu);
        Assert.Contains(menu.CurrentScreen.Details(menu), line => line.Contains("total unknown"));
        Element(Arrange(menu), "commands").Key(UiKey.Confirm);
        Element(Arrange(menu), "library-primary").Key(UiKey.Confirm);
        Element(Arrange(menu), "library-actions").Key(UiKey.Confirm);
        Element(Arrange(menu), "library-cancel-job").Key(UiKey.Confirm);
        Assert.Single(service.Commands);
        Element(Arrange(menu), "library-confirm-action").Key(UiKey.Confirm);
        Assert.Equal(["pause:" + id, "cancel:" + id], service.Commands);
    }

    [Fact]
    public void CompletedDownloadHasDistinctDeleteAndManagedUninstallActions()
    {
        Library service = new();
        RemoteModEntry entry = service.View.Catalog.Entries[0];
        service.Managed(entry, entry.Version);
        service.AllowUninstall();
        Guid id = Guid.NewGuid();
        service.Publish(jobs: [Job(id, entry, "Installed", cancel: true) with { CanDeleteDownload = true }]);
        MenuController menu = Menu(service, "mods-downloads");
        Element(Arrange(menu), "commands").Key(UiKey.Confirm);
        Element(Arrange(menu), "library-actions").Key(UiKey.Confirm);
        UiButton delete = Assert.IsType<UiButton>(Element(Arrange(menu), "library-delete-download"));
        Assert.True(delete.Visible);
        Assert.Equal("Delete downloaded archive…", delete.Text);
        delete.Key(UiKey.Confirm);
        Assert.Equal("library-back", Arrange(menu).FocusedElement?.Id);
        Assert.Empty(service.Commands);
        Element(Arrange(menu), "library-confirm-action").Key(UiKey.Confirm);
        Element(Arrange(menu), "library-actions").Key(UiKey.Confirm);
        UiButton uninstall = Assert.IsType<UiButton>(Element(Arrange(menu), "library-uninstall"));
        Assert.Equal("Remove installed mod…", uninstall.Text);
        uninstall.Key(UiKey.Confirm);
        Assert.Single(service.Commands);
        menu.Navigate(MenuInput.Confirm);
        Assert.Single(service.Commands);
        Assert.Equal("mods-downloads", menu.ScreenId);
        Element(Arrange(menu), "library-actions").Key(UiKey.Confirm);
        Element(Arrange(menu), "library-uninstall").Key(UiKey.Confirm);
        Element(Arrange(menu), "library-confirm-action").Key(UiKey.Confirm);
        Assert.Equal(["delete:" + id, "uninstall:" + entry.Name], service.Commands);
    }

    [Fact]
    public void UnmanagedCatalogEntryDoesNotOfferUninstall()
    {
        Library service = new();
        MenuController menu = Menu(service);
        Element(Arrange(menu), "commands").Key(UiKey.Confirm);
        Element(Arrange(menu), "library-actions").Key(UiKey.Confirm);
        Assert.DoesNotContain(Descendants(Arrange(menu).Root), element => element.Id is "library-uninstall" or "library-delete-download");
        Assert.Empty(service.Commands);
    }

    [Fact]
    public void OpeningStaleCatalogRefreshesOnceAndFramePollingDoesNotRetry()
    {
        Library service = new();
        service.MarkStale();
        MenuController menu = Menu(service);
        Assert.Equal(["refresh"], service.Commands);
        for (int frame = 0; frame < 10; frame++)
        {
            menu.RefreshModView();
            Arrange(menu);
        }
        Assert.Equal(["refresh"], service.Commands);
    }

    [Fact]
    public void InteractiveProviderPageRequiresExplicitLabeledAction()
    {
        Library service = new();
        Guid id = Guid.NewGuid();
        service.Publish(jobs: [Job(id, service.View.Catalog.Entries[0], "Needs user action") with { CanOpenDownloadPage = true }]);
        MenuController menu = Menu(service, "mods-downloads");
        Element(Arrange(menu), "commands").Key(UiKey.Confirm);
        Assert.Empty(service.Commands);
        UiButton action = Assert.IsType<UiButton>(Element(Arrange(menu), "library-primary"));
        Assert.Equal("Open download page", action.Text);
        action.Key(UiKey.Confirm);
        Assert.Equal(["open:" + id], service.Commands);
    }

    [Theory]
    [InlineData("Installed", "1.0", "Update")]
    [InlineData("Paused", "1.0", "Update")]
    [InlineData("Cancelled", "1.0", "Update")]
    [InlineData("Installed", "2.4", "Reinstall")]
    [InlineData("Cancelled", "2.4", "Reinstall")]
    public void ManagedReplacementUsesTheCurrentReleaseAndOffersDownloadOnly(string oldJobPhase, string installedVersion, string action)
    {
        Library service = new();
        RemoteModEntry entry = service.View.Catalog.Entries[0];
        service.Managed(entry, installedVersion);
        service.AllowUninstall();
        service.Publish(jobs: [Job(Guid.NewGuid(), entry with { Version = installedVersion }, oldJobPhase)]);
        MenuController menu = Menu(service);
        UiView view = Arrange(menu);
        Element(view, "commands").Key(UiKey.Confirm);
        UiButton primary = Assert.IsType<UiButton>(Element(Arrange(menu), "library-primary"));
        Assert.Equal(action, primary.Text);
        primary.Key(UiKey.Confirm);
        Assert.Equal(["download-and-" + action + ":Package 01"], service.Commands);
        Element(Arrange(menu), "library-actions").Key(UiKey.Confirm);
        Element(Arrange(menu), "library-download-only").Key(UiKey.Confirm);
        Assert.Equal(["download-and-" + action + ":Package 01", action + ":Package 01"], service.Commands);
    }

    [Theory]
    [InlineData("Installed")]
    [InlineData("Cancelled")]
    public void MissingManagedPayloadOffersExplicitRepairWithoutInstalling(string previousPhase)
    {
        Library service = new();
        RemoteModEntry entry = service.View.Catalog.Entries[0];
        service.Managed(entry, entry.Version, available: false);
        service.Publish(jobs: [Job(Guid.NewGuid(), entry, previousPhase)]);
        MenuController menu = Menu(service);
        UiView view = Arrange(menu);
        Assert.Contains("Repair required", menu.Entries[0].Help);
        Assert.Contains("Synthetic missing package.", menu.CurrentScreen.Details(menu));
        Element(view, "commands").Key(UiKey.Confirm);
        UiButton action = Assert.IsType<UiButton>(Element(Arrange(menu), "library-primary"));
        Assert.Equal("Download & check repair", action.Text);
        Assert.Empty(service.Commands);
        action.Key(UiKey.Confirm);
        Assert.Equal(["queue:Package 01"], service.Commands);
    }

    [Fact]
    public void CancelledJobRemainsHistoryWithoutAppearingAsActiveActivity()
    {
        Library service = new();
        service.Publish(jobs: [Job(Guid.NewGuid(), service.View.Catalog.Entries[0], "Cancelled")]);
        MenuController menu = Menu(service, "mods-downloads");
        UiView view = Arrange(menu);
        Assert.Single(menu.Entries);
        Assert.Equal("Downloads", Assert.IsType<UiButton>(Element(view, "downloads-tab")).Text);
    }

    [Theory]
    [InlineData(640, 448)]
    [InlineData(1280, 720)]
    [InlineData(1280, 896)]
    [InlineData(1920, 1080)]
    [InlineData(1280, 800)]
    public void CatalogAndDownloadsRenderBothThemesAndTextScalesWithoutOverlappingControls(int width, int height)
    {
        string? output = Environment.GetEnvironmentVariable("MEMORIA_MOD_CATALOG_PREVIEW_OUTPUT");
        foreach (bool vector in new[] { false, true })
        {
            foreach (string scale in new[] { "100%", "150%" })
            {
                foreach (string screen in new[] { "mods-catalog", "mods-downloads" })
                {
                    Library service = new();
                    service.Publish(jobs: [Job(Guid.NewGuid(), service.View.Catalog.Entries[0], "Downloading", pause: true, cancel: true), Job(Guid.NewGuid(), service.View.Catalog.Entries[1], "Ready to install", install: true)]);
                    MenuController menu = Menu(service, screen);
                    menu.Presentation = vector ? MenuPresentation.Vector : MenuPresentation.Classic;
                    menu.Data.Settings["Text scale"] = scale;
                    UiView view = Arrange(menu, width, height);
                    UiElement table = Element(view, "commands");
                    Assert.True(Element(view, "library-refresh").Bounds.Bottom <= table.Bounds.Y);
                    Assert.True(table.Bounds.Height > 64);
                    Assert.True(Element(view, "library-prev").Bounds.Y >= table.Bounds.Bottom);
                    UiElement[] visible = Descendants(view.Root).Where(element => element is UiButton or UiChoiceRow && element.Visible && !element.Bounds.IsEmpty).ToArray();
                    for (int left = 0; left < visible.Length; left++)
                    {
                        for (int right = left + 1; right < visible.Length; right++)
                        {
                            Assert.False(Overlap(visible[left].Bounds, visible[right].Bounds), visible[left].Id + " overlaps " + visible[right].Id);
                        }
                    }
                    using Bitmap bitmap = new(width, height, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Unpremul);
                    using (PreviewCanvas canvas = new(bitmap))
                    {
                        view.Draw(canvas, vector ? new VectorUiTheme() : new UiTheme());
                    }
                    UiElement toolbar = Element(view, "library-refresh");
                    float workWidth = table.Bounds.Width + (width >= 940 ? Element(view, "library-description").Bounds.Width : 0);
                    float workHeight = Element(view, "library-prev").Bounds.Bottom - toolbar.Bounds.Y;
                    float ratio = workWidth * workHeight / (view.Root.Bounds.Width * view.Root.Bounds.Height);
                    Assert.True(ratio >= 0.75f, $"Visible workspace at {width}x{height}, {scale}, {screen}: {ratio:P1}");
                    if (!string.IsNullOrWhiteSpace(output))
                    {
                        Directory.CreateDirectory(output);
                        bitmap.SavePng(Path.Combine(output, $"{screen}-{(vector ? "vector" : "classic")}-{width}x{height}-{scale.TrimEnd('%')}.png"));
                    }
                    table.Key(UiKey.Confirm);
                    view = Arrange(menu, width, height);
                    Assert.True(Element(view, "library-primary").Visible);
                    if (width == 640)
                    {
                        Assert.False(Element(view, "commands").Visible);
                        Assert.True(Element(view, "library-list").Visible);
                        Assert.True(Element(view, "library-primary").Bounds.Y >= Element(view, "library-list").Bounds.Bottom);
                    }
                    using (PreviewCanvas canvas = new(bitmap))
                    {
                        view.Draw(canvas, vector ? new VectorUiTheme() : new UiTheme());
                    }
                    if (!string.IsNullOrWhiteSpace(output))
                    {
                        bitmap.SavePng(Path.Combine(output, $"{screen}-details-{(vector ? "vector" : "classic")}-{width}x{height}-{scale.TrimEnd('%')}.png"));
                    }
                    if (width == 640)
                    {
                        menu.Navigate(MenuInput.Cancel);
                        Assert.Equal(screen, menu.ScreenId);
                        Assert.True(Element(Arrange(menu, width, height), "commands").Visible);
                    }
                    Assert.Empty(service.Commands);
                }
            }
        }
    }

    private static void RenderCatalogArtworkFixtureIfConfigured(MenuController menu)
    {
        string? output = Environment.GetEnvironmentVariable("MEMORIA_MOD_CATALOG_PREVIEW_OUTPUT");
        string? artworkPath = Environment.GetEnvironmentVariable("MEMORIA_MOD_CATALOG_PREVIEW_ARTWORK");
        if (string.IsNullOrEmpty(output) || string.IsNullOrEmpty(artworkPath))
        {
            return;
        }
        using Bitmap source = Bitmap.Decode(artworkPath) ?? throw new InvalidDataException("Unable to decode the catalog artwork fixture.");
        string language = "ru";
        menu.ConnectLocalizationText((key, original) => Memoria.FF8.Resources.Localization.SystemTextCatalog.TranslateCatalogKey(null, key, original, language), () => language);
        menu.ConnectModPreview(new(Path.GetTempPath()));
        menu.Data.Settings["Text scale"] = "150%";
        Directory.CreateDirectory(output);
        foreach ((int width, int height) in new[] { (1280, 720), (640, 448) })
        {
            UiView view = Arrange(menu, width, height);
            if (width < 940)
            {
                Element(view, "commands").Key(UiKey.Confirm);
                view = Arrange(menu, width, height);
            }
            using Bitmap capture = new(width, height);
            using PreviewCanvas canvas = new(capture, (_, bounds) =>
            {
                UiRect fit = UiImage.Fit(bounds, source.Width, source.Height);
                using SkiaSharp.SKCanvas painter = new(capture);
                painter.DrawBitmap(source, new SkiaSharp.SKRect(fit.X, fit.Y, fit.Right, fit.Bottom));
                return true;
            });
            view.Draw(canvas, new VectorUiTheme());
            capture.SavePng(Path.Combine(output, $"catalog-artwork-{width}x{height}-150-ru.png"));
        }
    }

    private static bool Overlap(UiRect a, UiRect b) => a.X < b.Right && a.Right > b.X && a.Y < b.Bottom && a.Bottom > b.Y;
    private static MenuController Menu(Library service, string screen = "mods-catalog")
    {
        MenuController menu = new();
        menu.ConnectModLibrary(service);
        menu.Open(screen);
        return menu;
    }

    private static UiView Arrange(MenuController menu, int width = 1280, int height = 896)
    {
        menu.PrepareViewport(width, height);
        UiView view = menu.BuildView();
        view.Resize(width, height);
        return view;
    }

    private static UiElement Element(UiView view, string id) => Assert.Single(Descendants(view.Root), element => element.Id == id);
    private static IEnumerable<UiElement> Descendants(UiElement element)
    {
        yield return element;
        foreach (UiElement child in element.Children)
        {
            foreach (UiElement descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }

    private static ModLibraryJob Job(Guid id, RemoteModEntry entry, string phase, bool pause = false, bool cancel = false, bool install = false) => new(id, entry, phase, 1234567, null, 0, null, "Checked package report. Install disabled by preference.", pause, false, cancel, install, false);

    private sealed class ComparisonDownloadHandler(string catalog, byte[] package, Task release) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri?.Host == "codeload.github.com")
            {
                return new(HttpStatusCode.OK) { Content = new StringContent(catalog) };
            }
            if (request.RequestUri?.Host != "example.test")
            {
                return new(HttpStatusCode.NotFound);
            }
            await release.WaitAsync(cancellationToken);
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(package) };
        }
    }

    private sealed class PreviewCanvas(Bitmap bitmap, Func<string, UiRect, bool>? artwork = null) : IUiCanvas, IDisposable
    {
        private readonly BattlePreviewCanvas canvas = new(bitmap, Path.GetTempPath());
        public bool ModPreview(string url, UiRect bounds) => artwork?.Invoke(url, bounds) ?? false;
        public void Fill(UiRect bounds, UiColor color) => canvas.Fill(bounds, color);
        public void Paper(UiRect bounds, UiColor color) => canvas.Paper(bounds, color);
        public void Text(string text, float size, UiRect bounds, UiColor color) => canvas.Text(text, size, bounds, color);
        public void Text(string text, float size, UiRect bounds, UiColor color, UiAlignment alignment) => canvas.Text(text, size, bounds, color, alignment);
        public void Text(string text, float size, UiRect bounds, UiColor color, UiAlignment alignment, UiTextFlow flow) => canvas.Text(text, size, bounds, color, alignment, flow);
        public void Text(string text, float size, UiRect bounds, UiColor color, string? family) => canvas.Text(text, size, bounds, color, family);
        public void Text(string text, float size, UiRect bounds, UiColor color, string? family, UiAlignment alignment, UiTextFlow flow) => canvas.Text(text, size, bounds, color, family, alignment, flow);
        public UiSize MeasureText(string text, float size, float width) => canvas.MeasureText(text, size, width);
        public UiSize MeasureText(string text, float size, float width, string? family) => canvas.MeasureText(text, size, width, family);
        public void Line(float x1, float y1, float x2, float y2, UiColor color, float thickness) => canvas.Line(x1, y1, x2, y2, color, thickness);
        public void PushClip(UiRect bounds) => canvas.PushClip(bounds);
        public void PopClip() => canvas.PopClip();
        public void Image(UiImageSource source, UiRect bounds) => throw new InvalidOperationException("Synthetic previews must not read game artwork.");
        public void MenuPointer(UiRect bounds)
        {
            canvas.Line(bounds.X, bounds.Y, bounds.Right, bounds.Y + bounds.Height / 2, new UiColor(255, 255, 255), 2);
            canvas.Line(bounds.Right, bounds.Y + bounds.Height / 2, bounds.X, bounds.Bottom, new UiColor(255, 255, 255), 2);
        }
        public void Dispose() => canvas.Dispose();
    }

    private sealed class Library : IModLibraryService
    {
        public ModLibrarySnapshot View { get; private set; } = new(1, new(Enumerable.Range(1, 24).Select(index => new RemoteModEntry("fixture", new Guid(index, 0, 0, new byte[8]), $"Package {index:D2}", "2.4")
        {
            Author = $"Author {index:D2}", Category = index % 2 == 0 ? "World" : "Audio", Description = "A synthetic catalog package with a readable description and no remote artwork dependency.", Links = ["https://example.invalid/package.iroj"]
        }).ToArray(), DateTimeOffset.Parse("2026-01-01T00:00:00Z"), false, false, null), [], "Steam 2013 · English", true);
        public List<string> Commands { get; } = [];
        public void UseOfficialProfile() => View = View with { TargetProfile = "Classic/fr/test", OfficialSupported = true };
        public void MarkStale() => View = View with { Catalog = View.Catalog with { IsStale = true, Error = "Source unavailable" } };
        public void Managed(RemoteModEntry entry, string version, bool available = true, string packageId = "local-package") => View = View with { Installations = [new(entry.SourceId, entry.Id, version, packageId, false) { Available = available, Error = available ? null : "Synthetic missing package." }] };
        public void AllowUninstall() => View = View with { Installations = View.Installations.Select(item => item with { CanUninstall = true }).ToArray() };
        public void Publish(IReadOnlyList<RemoteModEntry>? entries = null, IReadOnlyList<ModLibraryJob>? jobs = null) => View = View with { Revision = View.Revision + 1, Catalog = View.Catalog with { Entries = entries ?? View.Catalog.Entries }, Jobs = jobs ?? View.Jobs };
        public void RefreshCatalog() => Commands.Add("refresh");
        public void Queue(RemoteModEntry entry) => Commands.Add("queue:" + entry.Name);
        public void QueueReplacement(RemoteModEntry entry, ModPackageReplacement replacement) => Commands.Add(replacement + ":" + entry.Name);
        public void DownloadAndInstall(RemoteModEntry entry) => Commands.Add("download-and-install:" + entry.Name);
        public void QueueReplacementAndInstall(RemoteModEntry entry, ModPackageReplacement replacement) => Commands.Add("download-and-" + replacement + ":" + entry.Name);
        public void DownloadAndEnable(RemoteModEntry entry) => Commands.Add("enable:" + entry.Name);
        public void Pause(Guid id) => Commands.Add("pause:" + id);
        public void Resume(Guid id) => Commands.Add("resume:" + id);
        public void Cancel(Guid id) => Commands.Add("cancel:" + id);
        public void DeleteDownload(Guid id) => Commands.Add("delete:" + id);
        public void Uninstall(RemoteModEntry entry) => Commands.Add("uninstall:" + entry.Name);
        public void Install(Guid id) => Commands.Add("install:" + id);
        public void Retry(Guid id) => Commands.Add("retry:" + id);
        public void OpenDownloadPage(Guid id) => Commands.Add("open:" + id);
    }
}
