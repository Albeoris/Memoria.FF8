using System.IO.Compression;
using System.Net;
using System.Text;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

public sealed class ModWorkspaceInputTests
{
    [Fact]
    public async Task InstalledKeyboardSearchAndCardCommandsOnlyChangeTheSelectedPackage()
    {
        RemoteModEntry first = Entry("Amber instruments", "amber");
        RemoteModEntry selected = Entry("Blue menu", "blue");
        await using Workspace workspace = new([first, selected]);
        string firstSettings = InstallLocal(first, "Amber");
        string selectedSettings = InstallLocal(selected, "Blue");
        Assert.True(workspace.Runtime.PreparePending(force: true));
        Assert.True(workspace.Runtime.CommitPending());
        workspace.Menu.Open("mods");
        workspace.Clipboard = "Blue";

        workspace.Key(Keys.LeftControl, Keys.F);
        Assert.Equal("mod-search", workspace.View().FocusedElement?.Id);
        workspace.Key(Keys.LeftControl, Keys.V);
        workspace.Key(Keys.Enter);
        Assert.DoesNotContain(workspace.Menu.Entries, entry => entry.Label == first.Name);
        Assert.Contains(workspace.Menu.Entries, entry => entry.Label == selected.Name);
        workspace.Key(Keys.S);
        Assert.Equal("mods-actions", workspace.Menu.ScreenId);
        workspace.Read(new KeyboardState(Keys.Escape));
        Assert.Equal("mods", workspace.Menu.ScreenId);
        workspace.Read(new KeyboardState(Keys.Escape));
        Assert.Equal("mods", workspace.Menu.ScreenId);
        workspace.Read(default);

        workspace.Key(Keys.Right);
        workspace.Key(Keys.Left);
        workspace.Pad(Buttons.DPadRight);
        workspace.Pad(Buttons.DPadLeft);
        Assert.Equal("commands", workspace.View().FocusedElement?.Id);
        Assert.Contains("enabled=0", File.ReadAllText(selectedSettings));
        workspace.Key(Keys.Enter);
        Assert.Contains("enabled=1", File.ReadAllText(selectedSettings).Replace(" ", "", StringComparison.Ordinal));
        Assert.Equal("commands", workspace.View().FocusedElement?.Id);
        workspace.Pad(Buttons.A);
        Assert.Contains("enabled=0", File.ReadAllText(selectedSettings).Replace(" ", "", StringComparison.Ordinal));
        Assert.Equal("commands", workspace.View().FocusedElement?.Id);
        Assert.Contains("enabled=0", File.ReadAllText(firstSettings));
        Assert.Empty(workspace.Library.View.Jobs);

        string InstallLocal(RemoteModEntry entry, string folder)
        {
            string path = Path.Combine(workspace.Runtime.PrimaryModsDirectory, "Junction", folder);
            Directory.CreateDirectory(path);
            File.WriteAllText(Path.Combine(path, "mod.xml"), $"<ModInfo><ID>{entry.Id}</ID><Name>{entry.Name}</Name><Version>{entry.Version}</Version></ModInfo>");
            string preferences = Path.Combine(path, "mod.ini");
            File.WriteAllText(preferences, "[Mod]\nenabled=0\n");
            return preferences;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InstalledDeletionStartsOnCancelAndCanBeRefusedFromDelete(bool controller)
    {
        RemoteModEntry local = Entry("Local package", "local");
        await using Workspace workspace = new([local]);
        string path = Directory.CreateDirectory(Path.Combine(workspace.Runtime.PrimaryModsDirectory, "Junction", "Local")).FullName;
        File.WriteAllText(Path.Combine(path, "mod.xml"), $"<ModInfo><ID>{local.Id}</ID><Name>{local.Name}</Name><Version>{local.Version}</Version></ModInfo>");
        Assert.True(workspace.Runtime.PreparePending(force: true));
        Assert.True(workspace.Runtime.CommitPending());
        workspace.Menu.Open("mods");
        string selectedId = Assert.Single(workspace.Runtime.InstalledPackages).Id;
        if (workspace.Menu.Entries.FirstOrDefault(entry => entry.Id == "installed-incompatible-group") is { Action: { } group })
        {
            workspace.Menu.Execute(group);
        }
        workspace.Menu.SelectEntry("mods", selectedId);

        OpenDeleteConfirmation();
        Press(Keys.Enter, Buttons.A);
        Assert.Equal("mods", workspace.Menu.ScreenId);
        Assert.Equal(selectedId, workspace.Menu.SelectedEntry?.Id);
        Assert.True(Directory.Exists(path));

        OpenDeleteConfirmation();
        Press(Keys.Down, Buttons.DPadDown);
        Assert.Equal("delete", workspace.View().FocusedElement?.Id);
        Press(Keys.Escape, Buttons.B);
        Assert.Equal("mods", workspace.Menu.ScreenId);
        Assert.Equal(selectedId, workspace.Menu.SelectedEntry?.Id);
        Assert.True(Directory.Exists(path));

        void OpenDeleteConfirmation()
        {
            Press(Keys.S, Buttons.X);
            Assert.Equal("mods-actions", workspace.Menu.ScreenId);
            Assert.Equal(local.Name, Assert.IsType<UiLabel>(Assert.Single(Descendants(workspace.View().Root), element => element.Id == "library-overlay-title")).Text);
            for (int step = 0; step < workspace.Menu.Entries.Count && workspace.View().FocusedElement?.Id != "delete-local"; step++)
            {
                Press(Keys.Down, Buttons.DPadDown);
            }
            Assert.Equal("delete-local", workspace.View().FocusedElement?.Id);
            Press(Keys.Enter, Buttons.A);
            Assert.Equal("mods-confirm-delete", workspace.Menu.ScreenId);
            Assert.Equal("cancel", workspace.View().FocusedElement?.Id);
        }

        void Press(Keys key, Buttons button)
        {
            if (controller)
            {
                workspace.Pad(button);
            }
            else
            {
                workspace.Key(key);
            }
        }
    }

    [Fact]
    public async Task KeyboardSearchFiltersTheCatalogAndOnlyFreshConfirmPressesCanInstall()
    {
        RemoteModEntry first = Entry("Amber instruments", "amber");
        RemoteModEntry selected = Entry("Blue menu", "blue");
        await using Workspace workspace = new([first, selected]);
        workspace.Clipboard = "Blue";
        await workspace.OpenCatalog();
        Assert.Equal(2, workspace.Menu.Entries.Count);

        workspace.Key(Keys.LeftControl, Keys.F);
        Assert.True(workspace.Menu.IsModSearchEditing);
        Assert.Equal("library-search", workspace.View().FocusedElement?.Id);
        workspace.Key(Keys.LeftControl, Keys.V);
        Assert.Equal(selected.Name, Assert.Single(workspace.Menu.Entries).Label);

        workspace.Read(new KeyboardState(Keys.Enter));
        Assert.False(workspace.Menu.IsModSearchEditing);
        workspace.Read(new KeyboardState(Keys.Enter));
        Assert.Equal("commands", workspace.View().FocusedElement?.Id);
        Assert.Empty(workspace.Library.View.Jobs);
        workspace.Read(default);

        workspace.Key(Keys.Enter);
        Assert.Equal("library-primary", workspace.View().FocusedElement?.Id);
        Assert.Empty(workspace.Library.View.Jobs);
        workspace.Key(Keys.Enter);
        await Until(() => workspace.Library.View.Jobs.SingleOrDefault()?.Phase == "Waiting to apply");
        Assert.Equal(selected.Id, Assert.Single(workspace.Library.View.Jobs).Entry.Id);
        Assert.Null(workspace.Installer.GetStatus(first));
        Assert.True(workspace.Installer.GetStatus(selected)?.RestartRequired);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OfficialSearchSummarizesMatchesAndOpensTheFirstComponentCard(bool unavailable)
    {
        RemoteModEntry first = OfficialEntry("first-find", "Audio ambience", unavailable ? "This target does not support the component." : null);
        RemoteModEntry otherMatch = OfficialEntry("last-find", "Audio layers");
        RemoteModEntry[] unrelated = Enumerable.Range(1, 16).Select(index => OfficialEntry($"unrelated-{index}", $"Artwork {index}")).ToArray();
        await using Workspace workspace = new([]);
        workspace.Menu.ConnectModLibrary(new BrowsingLibrary([.. unrelated, otherMatch, first]));
        workspace.Menu.Open("mods");
        workspace.Key(Keys.G);
        Assert.Equal("mods-catalog", workspace.Menu.ScreenId);
        workspace.Clipboard = "Audio";
        workspace.Key(Keys.LeftControl, Keys.F);
        workspace.Key(Keys.LeftControl, Keys.V);
        workspace.Key(Keys.Enter);
        Assert.Equal("Memoria", Assert.Single(workspace.Menu.Entries).Label);
        workspace.Key(Keys.Enter);
        UiView catalog = workspace.View();
        UiElement description = Assert.Single(Descendants(catalog.Root), element => element.Id == "library-description");
        string visible = string.Join("\n", Descendants(description).OfType<UiLabel>().Select(label => label.Text));
        Assert.Contains("Components: 2", visible);
        Assert.Contains(unavailable ? "Unavailable: 1" : "Unavailable: 0", visible);
        Assert.DoesNotContain(first.Name, visible);
        Assert.DoesNotContain(otherMatch.Name, visible);
        Assert.DoesNotContain(unrelated[0].Name, visible);

        if (unavailable)
        {
            workspace.Pad(Buttons.X);
            workspace.FocusWithTab("library-components");
            workspace.Pad(Buttons.A);
        }
        else
        {
            Assert.Equal("library-primary", catalog.FocusedElement?.Id);
            workspace.Key(Keys.Enter);
        }
        Assert.Equal("mod-settings", workspace.Menu.ScreenId);
        const string firstComponent = "official-first-find";
        Assert.Equal(firstComponent, workspace.Menu.SelectedEntry?.Id);
        UiView settings = workspace.View();
        UiElement target = Assert.Single(Descendants(settings.Root), element => element.Id == firstComponent);
        UiElement options = Assert.Single(Descendants(settings.Root), element => element.Id == "mod-settings-options");
        Assert.False(options.Bounds.Intersect(target.Bounds).IsEmpty);
        Assert.Same(target, settings.FocusedElement);
        workspace.Key(Keys.Tab);
        Assert.Equal(firstComponent + "-actions", workspace.View().FocusedElement?.Id);
        if (unavailable)
        {
            workspace.Pad(Buttons.X);
            Assert.Equal("mods-library-actions", workspace.Menu.ScreenId);
            Assert.DoesNotContain(Descendants(workspace.View().Root), element => element.Id == "official-action-enable");
            workspace.Pad(Buttons.B);
        }
        else
        {
            workspace.Key(Keys.S);
            Assert.Equal("mods-library-actions", workspace.Menu.ScreenId);
            Assert.Contains(Descendants(workspace.View().Root), element => element.Id == "official-action-enable");
            workspace.Key(Keys.Escape);
        }
        Assert.Equal("mod-settings", workspace.Menu.ScreenId);
        Assert.Equal(firstComponent, workspace.View().FocusedElement?.Id);
        workspace.FocusWithTab("mod-settings-category-Items");
        workspace.Pad(Buttons.DPadLeft);
        Assert.DoesNotContain(workspace.Menu.Entries, entry => entry.Id == firstComponent);
        workspace.Pad(Buttons.DPadRight);
        Assert.Contains(workspace.Menu.Entries, entry => entry.Id == firstComponent);
    }

    [Fact]
    public async Task GamepadSearchCanTypeCyrillicWithoutLeavingTheCatalog()
    {
        RemoteModEntry first = Entry("Alpha", "alpha");
        RemoteModEntry selected = Entry("Бета", "beta");
        await using Workspace workspace = new([first, selected]);
        await workspace.OpenCatalog();
        workspace.FocusWithTab("library-search");
        workspace.Pad(Buttons.A);
        Assert.Equal("mods-catalog-search", workspace.Menu.ScreenId);
        Assert.True(workspace.Menu.IsModSearchEditing);
        HashSet<string> pages = [];
        while (!workspace.Menu.Entries.Any(entry => entry.Label == "Б"))
        {
            Assert.True(pages.Add(workspace.Menu.Entries.Single(entry => entry.Id == "alphabet").Label));
            workspace.Pad(Buttons.RightShoulder);
            Assert.Equal("mods-catalog-search", workspace.Menu.ScreenId);
        }
        Assert.Equal("А", workspace.Menu.SelectedEntry?.Label);
        workspace.Pad(Buttons.DPadRight);
        Assert.Equal("Б", workspace.Menu.SelectedEntry?.Label);
        workspace.Pad(Buttons.A);
        workspace.Pad(Buttons.B);
        Assert.Equal("mods-catalog", workspace.Menu.ScreenId);
        Assert.Equal(selected.Name, Assert.Single(workspace.Menu.Entries).Label);
        Assert.Empty(workspace.Library.View.Jobs);
    }

    [Fact]
    public async Task DownloadsKeepTheirSelectionAcrossTabsAndSelectTheNeighborAfterDeletion()
    {
        RemoteModEntry[] entries = [Entry("Amber", "amber"), Entry("Blue", "blue"), Entry("Coral", "coral"), Entry("Denim", "denim")];
        ModLibraryJob[] jobs = entries.Select(entry => new ModLibraryJob(Guid.NewGuid(), entry, "Ready to install", 1024, 1024, 0, null, null, false, false, false, true, false) { CanDeleteDownload = true }).ToArray();
        BrowsingLibrary library = new(entries, jobs);
        await using Workspace workspace = new(entries);
        workspace.Menu.ConnectModLibrary(library);
        workspace.Menu.Open("mods");
        workspace.Key(Keys.G);
        workspace.Key(Keys.G);
        Assert.Equal("mods-downloads", workspace.Menu.ScreenId);
        workspace.Key(Keys.Down);
        workspace.Key(Keys.Down);
        Assert.Equal(entries[2].Name, workspace.Menu.CurrentScreen.Details(workspace.Menu).First());

        workspace.Pad(Buttons.LeftShoulder);
        Assert.Equal("mods-catalog", workspace.Menu.ScreenId);
        workspace.Pad(Buttons.RightShoulder);
        Assert.Equal(entries[2].Name, workspace.Menu.CurrentScreen.Details(workspace.Menu).First());
        workspace.Pad(Buttons.X);
        workspace.FocusWithTab("library-delete-download");
        workspace.Pad(Buttons.A);
        Assert.Equal("mods-library-confirm", workspace.Menu.ScreenId);
        workspace.FocusWithTab("library-confirm-action");
        workspace.Pad(Buttons.A);
        Assert.DoesNotContain(library.View.Jobs, job => job.Id == jobs[2].Id);
        Assert.Equal(entries[3].Name, workspace.Menu.CurrentScreen.Details(workspace.Menu).First());

        workspace.Pad(Buttons.LeftShoulder);
        Assert.Equal("mods-catalog", workspace.Menu.ScreenId);
        workspace.Pad(Buttons.X);
        workspace.FocusWithTab("library-more");
        workspace.Pad(Buttons.A);
        Assert.Equal("mods-library-details", workspace.Menu.ScreenId);
        string details = string.Join("\n", Descendants(workspace.View().Root).OfType<UiLabel>().Select(label => label.Text));
        Assert.Contains(entries[0].Name, details);
        Assert.DoesNotContain(entries[3].Name, details);
    }

    [Fact]
    public async Task GamepadCardComparesSelectedRowsAndQueuesOnlyAfterAcceptingTheDownload()
    {
        RemoteModEntry first = Entry("Amber instruments", "amber");
        RemoteModEntry second = Entry("Blue menu", "blue");
        TaskCompletionSource downloading = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int requests = 0;
        await using Workspace workspace = new([first, second], async (_, token) =>
        {
            if (Interlocked.Increment(ref requests) == 1)
            {
                downloading.SetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }
        });
        await workspace.OpenCatalog();
        workspace.Pad(Buttons.X);
        Assert.Equal("mods-library-actions", workspace.Menu.ScreenId);
        workspace.FocusWithTab("library-compare-two");
        workspace.Pad(Buttons.A);
        Assert.Equal("mods-compare-select", workspace.Menu.ScreenId);
        UiList options = Assert.IsType<UiList>(workspace.View().FocusedElement);
        Assert.Equal(second.Name, Assert.Single(options.Items));
        workspace.Pad(Buttons.A);
        Assert.Equal("mods-compare-cards", workspace.Menu.ScreenId);
        Assert.Equal("library-card-left", workspace.View().FocusedElement?.Id);
        workspace.Pad(Buttons.RightTrigger);
        Assert.Equal("library-card-right", workspace.View().FocusedElement?.Id);
        workspace.Pad(Buttons.B);
        Assert.Equal("mods-compare-select", workspace.Menu.ScreenId);
        workspace.Pad(Buttons.B);
        Assert.Equal("mods-catalog", workspace.Menu.ScreenId);
        Assert.Empty(workspace.Library.View.Jobs);

        workspace.Key(Keys.S);
        Assert.Equal("mods-library-actions", workspace.Menu.ScreenId);
        Assert.DoesNotContain(Descendants(workspace.View().Root), element => element.Id == "library-compare-original");
        workspace.FocusWithTab("library-download-compare");
        workspace.Pad(Buttons.A);
        Assert.Equal("mods-library-confirm", workspace.Menu.ScreenId);
        Assert.Equal("library-back", workspace.View().FocusedElement?.Id);
        workspace.HoldPad(Buttons.A, 2);
        Assert.Equal("mods-catalog", workspace.Menu.ScreenId);
        Assert.Empty(workspace.Library.View.Jobs);
        Assert.Equal(0, requests);

        workspace.Pad(Buttons.X);
        workspace.FocusWithTab("library-download-compare");
        workspace.Pad(Buttons.A);
        workspace.FocusWithTab("library-confirm-action");
        workspace.Pad(Buttons.A);
        await downloading.Task.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
        await Until(() => workspace.Library.View.Jobs.SingleOrDefault()?.CanPause == true);
        Guid job = Assert.Single(workspace.Library.View.Jobs).Id;
        workspace.Pad(Buttons.RightShoulder);
        Assert.Equal("mods-downloads", workspace.Menu.ScreenId);
        workspace.Pad(Buttons.X);
        workspace.FocusWithTab("library-pause");
        workspace.Pad(Buttons.A);
        await Until(() => workspace.Library.View.Jobs.SingleOrDefault()?.CanResume == true);
        workspace.Pad(Buttons.X);
        workspace.FocusWithTab("library-resume");
        workspace.Pad(Buttons.A);
        await Until(() => workspace.Library.View.Jobs.SingleOrDefault()?.CanPreview == true);
        ModLibraryJob checkedJob = Assert.Single(workspace.Library.View.Jobs);
        Assert.Equal(job, checkedJob.Id);
        Assert.Equal(first.Id, checkedJob.Entry.Id);
        Assert.True(checkedJob.CanInstall);
        Assert.Equal("mods-downloads", workspace.Menu.ScreenId);
        Assert.Null(workspace.Installer.GetStatus(first));
        Assert.Null(workspace.Installer.GetStatus(second));
        Assert.Equal(2, requests);
    }

    [Fact]
    public async Task ShouldersNavigateAllDestinationsAndWorkshopConfirmOpensAnIndependentDraft()
    {
        await using Workspace workspace = new([Entry("Example", "example")]);
        int saveCalls = 0;
        var source = GuardianForceAbilityEditorTests.Source();
        workspace.Menu.ConnectGuardianForceEditor(() => new(source, null, [], [], []), id => "GF" + id, id => "Ability" + id, id => "Description" + id, action => action.ToString(),
            (_, _, _) => throw new InvalidOperationException("Opening an independent draft does not require review."),
            _ => throw new InvalidOperationException("Opening an independent draft does not apply data."),
            (_, _, _) =>
            {
                saveCalls++;
                return null;
            });
        workspace.Menu.Open("mods");
        workspace.Pad(Buttons.RightShoulder);
        Assert.Equal("mods-catalog", workspace.Menu.ScreenId);
        workspace.Pad(Buttons.RightShoulder);
        Assert.Equal("mods-downloads", workspace.Menu.ScreenId);
        workspace.Pad(Buttons.RightShoulder);
        Assert.Equal("mods-create", workspace.Menu.ScreenId);
        workspace.Pad(Buttons.LeftShoulder);
        Assert.Equal("mods-downloads", workspace.Menu.ScreenId);
        workspace.Pad(Buttons.RightShoulder);
        Assert.Equal("mods-create", workspace.Menu.ScreenId);
        workspace.Pad(Buttons.RightShoulder);
        Assert.Equal("mods-diagnostics", workspace.Menu.ScreenId);
        workspace.Pad(Buttons.LeftShoulder);
        Assert.Equal("mods-create", workspace.Menu.ScreenId);

        workspace.FocusWithTab("workshop-family-gf");
        workspace.Pad(Buttons.A);
        workspace.Pad(Buttons.X);
        Assert.Equal("mods-create-new", workspace.View().FocusedElement?.Id);
        Assert.False(workspace.Menu.Entries.Single(entry => entry.Id == "mods-edit-playthrough").Enabled);
        workspace.Pad(Buttons.A);
        Assert.Equal("gf-ability-editor", workspace.Menu.ScreenId);
        Assert.False(ModWorkspaceInput.Handles(workspace.Menu));
        Assert.Equal(0, saveCalls);
        Assert.DoesNotContain(workspace.Runtime.InstalledPackages, package => !package.IsBundled);
    }

    private static RemoteModEntry Entry(string name, string file) => new(RemoteModCatalogAdapter.SourceId, Guid.NewGuid(), name, "1") { Links = [$"iroj://Url/https$example.test/{file}.zip"] };

    private static RemoteModEntry OfficialEntry(string id, string name, string? unavailable = null)
    {
        OfficialModArtifact artifact = new($"https://example.test/{id}.zip", 1000, 1200, new('a', 64));
        OfficialModComponent component = OfficialModCatalog.GirlNextDoor with
        {
            Id = id,
            Name = name,
            RuntimePackageId = "Memoria/" + id,
            SettingsKey = id,
            Description = "Example component.",
            Latest = new("1.0.0", "[0.8.10,)", id, "", artifact)
        };
        return new(OfficialModCatalog.SourceId, component.CatalogId, name, "1.0.0") { Official = component, Links = [artifact.Url], CompatibilityError = unavailable };
    }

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

    private static async Task Until(Func<bool> ready)
    {
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        while (!ready())
        {
            await Task.Delay(20, timeout.Token);
        }
    }

    private sealed class Workspace : IAsyncDisposable
    {
        private readonly KeyboardInput keyboard = new();
        private readonly HttpClient client;
        private long frame;
        private GamePadState neutralPad;

        public ModRuntime Runtime { get; }
        public ModPackageInstaller Installer { get; }
        public ModLibraryService Library { get; }
        public MenuController Menu { get; } = new();
        public string Clipboard { get; set; } = "";

        public Workspace(RemoteModEntry[] entries, Func<HttpRequestMessage, CancellationToken, Task>? waitForDownload = null)
        {
            string root = TestResources.ArtifactFile("workspace-input-" + Guid.NewGuid().ToString("N"));
            string mods = Path.Combine(root, "Mods");
            const string profile = "Classic/en/test";
            Runtime = new(root, watch: false, modsDirectory: mods);
            Installer = new(Path.Combine(root, "state"), mods, profile);
            client = new(new DownloadHandler(entries, waitForDownload));
            Library = new(Path.Combine(root, "cache"), Installer, Runtime, profile, true, client);
            Menu.ConnectMods(Runtime);
            Menu.ConnectModLibrary(Library);
            Menu.ConnectModPreview(new(root));
            Menu.ConnectModSearchClipboard(() => Clipboard, value => Clipboard = value);
            Menu.ConnectControls(() => keyboard.Profile, _ => { }, inputDevice: () => keyboard.LastInputDevice);
        }

        public async Task OpenCatalog()
        {
            Menu.Open("mods");
            Key(Keys.G);
            Assert.Equal("mods-catalog", Menu.ScreenId);
            await Until(() => Library.View.Catalog.FetchedAt is not null);
            Menu.RefreshModView();
        }

        public UiView View()
        {
            Menu.RefreshModView();
            Menu.PrepareViewport(1280, 900);
            UiView view = Menu.BuildView();
            view.Resize(1280, 900);
            return view;
        }

        public bool Read(KeyboardState keys, GamePadState? pad = null)
        {
            if (Menu.IsOpen)
            {
                View();
            }
            keyboard.ModsManagerEnabled = ModWorkspaceInput.Handles(Menu);
            keyboard.TextEntryEnabled = Menu.IsModSearchEditing;
            long currentFrame = ++frame;
            InputFrame input = keyboard.Read(keys, pad ?? neutralPad, true, TimeSpan.FromMilliseconds(currentFrame * 18));
            return ModWorkspaceInput.TryDispatch(Menu, keyboard, input, currentFrame);
        }

        public void Key(params Keys[] keys)
        {
            Assert.True(Read(new KeyboardState(keys)));
            Read(default);
        }

        public void Pad(Buttons button) => HoldPad(button, 1);

        public void HoldPad(Buttons button, int frames)
        {
            if (!neutralPad.IsConnected)
            {
                neutralPad = new(Vector2.Zero, Vector2.Zero, 0, 0, []);
                Read(default);
            }
            for (int index = 0; index < frames; index++)
            {
                Assert.True(Read(default, new GamePadState(Vector2.Zero, Vector2.Zero, button == Buttons.LeftTrigger ? 1 : 0, button == Buttons.RightTrigger ? 1 : 0, button)));
            }
            Read(default);
        }

        public void FocusWithTab(string id)
        {
            HashSet<string?> visited = [];
            while (View().FocusedElement?.Id != id)
            {
                Assert.True(visited.Add(View().FocusedElement?.Id), $"Tab navigation did not reach {id} on {Menu.ScreenId}.");
                Key(Keys.Tab);
            }
        }

        public async ValueTask DisposeAsync()
        {
            Menu.DisconnectMods();
            await Library.DisposeAsync();
            client.Dispose();
            Runtime.Dispose();
        }
    }

    private sealed class DownloadHandler(RemoteModEntry[] entries, Func<HttpRequestMessage, CancellationToken, Task>? waitForDownload) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri == SeventhHeavenCatalog.QhimmFeed || request.RequestUri == SeventhHeavenCatalog.SegaFeed)
            {
                return new(HttpStatusCode.OK) { Content = new StringContent("<Catalog><Mods /></Catalog>") };
            }
            if (request.RequestUri!.Host == "codeload.github.com")
            {
                string mods = string.Concat(entries.Select(entry => $"<Mod><ID>{entry.Id}</ID><Name>{entry.Name}</Name><LatestVersion><Version>{entry.Version}</Version><Link>{entry.Links[0]}</Link></LatestVersion></Mod>"));
                return new(HttpStatusCode.OK) { Content = new ByteArrayContent(Encoding.UTF8.GetBytes($"<Catalog><Mods>{mods}</Mods></Catalog>")) };
            }
            RemoteModEntry entry = entries.Single(candidate => candidate.Links[0].EndsWith(request.RequestUri.AbsolutePath, StringComparison.Ordinal));
            if (waitForDownload is not null)
            {
                await waitForDownload(request, cancellationToken);
            }
            using MemoryStream payload = new();
            using (ZipArchive archive = new(payload, ZipArchiveMode.Create, true))
            {
                using StreamWriter manifest = new(archive.CreateEntry("mod.xml").Open());
                manifest.Write($"<ModInfo><ID>{entry.Id}</ID><Name>{entry.Name}</Name><Version>{entry.Version}</Version></ModInfo>");
            }
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(payload.ToArray()) };
        }
    }

    private sealed class BrowsingLibrary(RemoteModEntry[] entries, ModLibraryJob[]? jobs = null) : IModLibraryService
    {
        public ModLibrarySnapshot View { get; private set; } = new(1, new(entries, DateTimeOffset.UtcNow, false, false, null), jobs ?? [], "Classic/en/test", true) { OfficialSupported = true };

        public void RefreshCatalog() { }
        public void Queue(RemoteModEntry entry) => throw new InvalidOperationException("These scenarios browse existing state without starting downloads.");
        public void Pause(Guid id) => throw new InvalidOperationException();
        public void Resume(Guid id) => throw new InvalidOperationException();
        public void Cancel(Guid id) => throw new InvalidOperationException();
        public void Install(Guid id) => throw new InvalidOperationException();
        public void Retry(Guid id) => throw new InvalidOperationException();
        public void DeleteDownload(Guid id) => View = View with { Revision = View.Revision + 1, Jobs = View.Jobs.Where(job => job.Id != id).ToArray() };
    }
}
