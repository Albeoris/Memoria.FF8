using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Ui;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;

namespace Memoria.FF8.App.Tests;

public sealed class ModMenuTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "ff8-mod-menu-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void TypedPackageStateAndConstructorLabelsUseCurrentSemanticCatalog()
    {
        Write("Demaster/example/test.png", "metadata only");
        using ModRuntime runtime = Runtime();
        Publish(runtime);
        MenuController menu = Menu(runtime);
        string active = "有効";
        menu.ConnectLocalizationText((key, original) => key == SystemTextCatalog.Key("mods.state.active") ? active : key == SystemTextCatalog.Key("mods.library.installed") ? "インストール済み" : original);
        menu.Open("mods");
        Assert.Equal("有効", Assert.Single(menu.Entries, row => row.Id == "Demaster/example").Help);
        UiView view = menu.BuildView()!;
        IEnumerable<UiElement> Descendants(UiElement element)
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
        Assert.Contains(Descendants(view.Root).OfType<UiButton>(), button => button.Id == "installed-tab" && button.Text == "インストール済み");
        active = "Активен";
        Assert.Equal("Активен", Assert.Single(menu.Entries, row => row.Id == "Demaster/example").Help);
        Assert.Equal(ModEffectiveStatus.Active, Assert.Single(runtime.Catalog.Packages).Status);
        Assert.True(Assert.Single(runtime.Catalog.Packages).RequestedEnabled);
    }

    [Fact]
    public void ModsEntryIsAvailableInMainMenuAndShowsPackageState()
    {
        Write("Demaster/example/test.png", "metadata only");
        using ModRuntime runtime = Runtime();
        Publish(runtime);
        MenuController menu = Menu(runtime);
        menu.Open("main");
        MenuEntry entry = Assert.Single(menu.Entries, entry => entry.Id == "mods");
        Assert.Equal("Mods", entry.Label);
        Assert.Equal("mods", entry.Destination);
        menu.Open("mods");
        Assert.DoesNotContain(menu.Entries, entry => entry.Id == "mod-refresh");
        Assert.Contains(menu.Entries, entry => entry.Id == "mod-filter" && entry.Destination == "mods-installed-filters");
        Assert.Contains(menu.Entries, entry => entry.Id == "Demaster/example" && entry.Label == "example" && entry.Help == "Active");
        Assert.NotNull(menu.BuildView());
    }

    [Fact]
    public void ManualTogglePersistsBeforeCatalogChangesAndShowsPendingThenDisabled()
    {
        Write("Demaster/example/test.png", "metadata only");
        using ModRuntime runtime = Runtime();
        Publish(runtime);
        MenuController menu = Menu(runtime);
        menu.Open("mods");
        menu.Execute(new("mod-toggle", "Demaster/example"));
        Assert.Contains("enabled = 0", File.ReadAllText(Path.Combine(root, "Mods/Demaster/example/mod.ini")));
        Assert.True(runtime.Catalog.Packages[0].RequestedEnabled);
        Assert.Empty(menu.Message);
        Assert.Contains("In use: Active \u00b7 disabling\u2026", menu.CurrentScreen.Details(menu));
        Publish(runtime);
        Assert.Contains(menu.Entries, entry => entry.Id == "Demaster/example" && entry.Label == "example" && entry.Help == "Disabled");
    }

    [Fact]
    public void InstalledDemasterUsesTheOrdinaryModMenuToggle()
    {
        const string id = ModRuntime.InstalledDemasterPackageId;
        string export = Path.Combine(root, "DEMASTER_EXP", "textures");
        Directory.CreateDirectory(export);
        File.WriteAllText(Path.Combine(export, "sample.png"), "metadata only");
        using ModRuntime runtime = new(root, watch: false, edition: "Remastered", remasteredGameDirectory: root);
        Publish(runtime);
        MenuController menu = Menu(runtime);
        menu.Open("mods");
        Assert.Equal("Installed Demaster (DEMASTER_EXP)", Assert.Single(menu.Entries, entry => entry.Id == id).Label);

        menu.Execute(new("mod-toggle", id));
        Publish(runtime);
        Assert.Equal("Disabled", Assert.Single(menu.Entries, entry => entry.Id == id).Help);

        menu.Execute(new("mod-toggle", id));
        Publish(runtime);
        Assert.Equal("Active", Assert.Single(menu.Entries, entry => entry.Id == id).Help);
    }

    [Fact]
    public void IncompatiblePackageCheckboxIsDisabledAndPreferenceSurvivesConfirmation()
    {
        Write("Tonberry/incompatible/mod.ini", "enabled = 0\n");
        Write("Tonberry/incompatible/hashmap/test.csv", "not parsed");
        using ModRuntime runtime = Runtime(compatible: format => format != ModFormat.Tonberry);
        Publish(runtime);
        MenuController menu = Menu(runtime);
        menu.Open("mods");
        MenuEntry group = Assert.Single(menu.Entries, entry => entry.Id == "installed-incompatible-group");
        Assert.Equal("Packages: 1", group.Help);
        menu.Execute(group.Action!);
        MenuEntry package = menu.Entries.Single(entry => entry.Id == "Tonberry/incompatible");
        Assert.True(package.Enabled);
        Assert.Equal("Incompatible edition", package.Help);
        menu.SelectEntry("mods", "Tonberry/incompatible", allowDisabled: true);
        menu.Navigate(MenuInput.Confirm);
        Assert.Contains(menu.CurrentScreen.Details(menu), line => line.Contains("Incompatible edition", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("enabled = 0", File.ReadAllText(Path.Combine(root, "Mods/Tonberry/incompatible/mod.ini")));
        Assert.False(runtime.IsReloadPending);
    }

    [Fact]
    public void IncompatibleGroupFindsUnusablePackagesAndShowsTheirOwnDetails()
    {
        Write("Tonberry/Edition mismatch/hashmap/test.csv", "not parsed");
        Write("Demaster/Empty package/mod.ini", "enabled = 1\n");
        Write("Demaster/Operating package/test.png", "metadata only");
        using ModRuntime runtime = Runtime(compatible: format => format != ModFormat.Tonberry);
        Publish(runtime);
        MenuController menu = Menu(runtime);
        menu.Open("mods");
        Assert.Equal("Packages: 2", Assert.Single(menu.Entries, entry => entry.Id == "installed-incompatible-group").Help);
        Assert.DoesNotContain(menu.Entries, entry => entry.Id is "Demaster/Empty package" or "Tonberry/Edition mismatch");
        Assert.True(menu.TryBeginModSearch());
        foreach (char letter in "Empty package")
        {
            Assert.True(menu.EnterModSearchCharacter(letter));
        }
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("Packages: 1", Assert.Single(menu.Entries, entry => entry.Id == "installed-incompatible-group").Help);
        MenuEntry match = Assert.Single(menu.Entries, entry => entry.Id == "Demaster/Empty package");
        Assert.Equal("No usable entries", match.Help);
        menu.Execute(match.Action!);
        Assert.Contains("This package has no usable entries for the current configuration.", menu.CurrentScreen.Details(menu));
        Assert.DoesNotContain(menu.Entries, entry => entry.Id is "Demaster/Operating package" or "Tonberry/Edition mismatch");
    }

    [Fact]
    public void MemoriaGroupUsesAggregateCountsAndKeepsComponentReasonsOnTheirOwnCards()
    {
        Write("Memoria/First/mod.json", """{"id":"first","package":"Memoria","name":"Unavailable component","description":{"en":"The first component description"}}""");
        Write("Memoria/Second/mod.json", """{"id":"second","package":"Memoria","name":"Available component","description":{"en":"The second component description"}}""");
        Write("Memoria/Second/content.txt", "metadata only");
        using ModRuntime runtime = Runtime();
        Publish(runtime);
        runtime.ReportFailure(new("fixture-failure", "The first component reason", "Memoria/first"));
        ModPackageView groupView = Assert.Single(runtime.View.Packages, view => view.Package.Id == ModRuntime.MemoriaPackageId);
        Assert.Null(groupView.Problem);
        Assert.Null(groupView.CommittedStatus);
        Assert.Equal(2, groupView.Components.Count);
        MenuController menu = Menu(runtime);
        menu.Open("mods");
        MenuEntry group = Assert.Single(menu.Entries, entry => entry.Id == ModRuntime.MemoriaPackageId);
        Assert.Equal("Memoria", group.Label);
        Assert.Equal("Components: 2 · Unavailable: 1", group.Help);
        menu.Execute(group.Action!);
        Assert.Equal(["Memoria", "Components: 2 · Unavailable: 1"], menu.CurrentScreen.Details(menu));
        menu.Execute(new("mod-open-card", "installed-incompatible-group"));
        menu.Execute(Assert.Single(menu.Entries, entry => entry.Id == "Memoria/first").Action!);
        Assert.Contains("The first component description", menu.CurrentScreen.Details(menu));
        Assert.Contains("The first component reason", menu.CurrentScreen.Details(menu));
    }

    [Fact]
    public void RejectedReloadShowsInstalledPreferenceAndKeepsPublishedCatalog()
    {
        Write("Demaster/example/test.png", "metadata only");
        bool reject = false;
        using ModRuntime runtime = Runtime(prepare: _ => new(!reject));
        Publish(runtime);
        MenuController menu = Menu(runtime);
        menu.Open("mods");
        reject = true;
        menu.Execute(new("mod-toggle", "Demaster/example"));
        Assert.False(runtime.PreparePending(force: true));
        menu.RefreshModView();
        Assert.Contains(menu.Entries, entry => entry.Id == "Demaster/example" && entry.Label == "example" && entry.Help == "Active \u00b7 disable failed");
        Assert.True(Assert.Single(runtime.Catalog.Packages).RequestedEnabled);
        Assert.Contains(menu.CurrentScreen.Details(menu), text => text.Contains("failed", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void NewPackageAwaitingGuardianReviewRemainsVisibleWithItsReasonAndCanBeDisabled()
    {
        using ModRuntime runtime = Runtime(prepare: catalog => catalog.Files.Count == 0 ? ModPreparationResult.Accepted : new(false, Diagnostics: [new("Memoria.GuardianForceReview", "GF changes await review.")]));
        Publish(runtime);
        MenuController menu = Menu(runtime);
        menu.Open("mods");
        Write("Memoria/Example/gameplay/gf-abilities.json", "{}");
        runtime.Refresh();
        Assert.False(runtime.PreparePending(force: true));
        menu.RefreshModView();
        Assert.Empty(runtime.Catalog.Packages);
        Assert.Contains(menu.Entries, entry => entry.Id == "Memoria/Example" && entry.Help == "Not active \u00b7 review required");
        Assert.Contains(menu.Entries, entry => entry.Id == "gf-review" && entry.Label.Contains("Pending", StringComparison.Ordinal));
        menu.SelectEntry("mods", "Memoria/Example");
        Assert.Contains(menu.CurrentScreen.Details(menu), detail => detail.Contains("require GF review", StringComparison.OrdinalIgnoreCase));
        menu.Execute(new("mod-toggle", "Memoria/Example"));
        Publish(runtime);
        Assert.Contains(menu.Entries, entry => entry.Id == "Memoria/Example" && entry.Help == "Disabled");
    }

    [Fact]
    public void GlobalOffInFiltersUpdatesInheritedPackageWithoutWritingExplicitChoice()
    {
        Write("Demaster/example/test.png", "metadata only");
        using ModRuntime runtime = Runtime();
        Publish(runtime);
        MenuController menu = Menu(runtime);
        menu.Open("mods");
        menu.Push("mods-installed-filters");
        Assert.Equal("Filters & settings", menu.CurrentScreen.Title);
        Assert.Equal("status", menu.BuildView().FocusedElement?.Id);
        MenuEntry policy = Assert.Single(menu.Entries, entry => entry.Id == "policy");
        Assert.Contains("Automatically enable new mods", policy.Label);
        menu.SelectEntry("mods-installed-filters", "policy");
        menu.Navigate(MenuInput.Confirm);
        Assert.False(runtime.AutoEnableNewMods);
        Assert.False(File.Exists(Path.Combine(root, "Mods/Demaster/example/mod.ini")));
        Publish(runtime);
        Assert.StartsWith("☐", Assert.Single(menu.Entries, entry => entry.Id == "policy").Label);
        Assert.False(runtime.Catalog.Packages[0].RequestedEnabled);
        Assert.Null(runtime.Catalog.Packages[0].ExplicitEnabled);
        Assert.Equal("policy", menu.BuildView().FocusedElement?.Id);
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("mods", menu.ScreenId);
    }

    [Fact]
    public void PackageOwnedFailureKeepsCommittedStatusAndDisplaysProblemWithoutChangingPublishedCatalog()
    {
        Write("Demaster/example/test.png", "metadata only");
        using ModRuntime runtime = Runtime();
        Publish(runtime);
        ModCatalogSnapshot catalog = runtime.Catalog;
        MenuController menu = Menu(runtime);
        menu.Open("mods");
        runtime.ReportFailure(new("replacement-failed", "The image is incomplete.", "Demaster/example", "test.png"));
        menu.RefreshModView();
        MenuEntry entry = menu.Entries.Single(entry => entry.Id == "Demaster/example");
        Assert.Equal("Active · warning", entry.Help);
        Assert.DoesNotContain(menu.Entries, row => row.Id == "installed-incompatible-group");
        Assert.Equal("example", entry.Label);
        menu.SelectEntry("mods", "Demaster/example");
        Assert.Contains("The image is incomplete.", menu.CurrentScreen.Details(menu));
        Assert.Same(catalog, runtime.Catalog);
        Assert.Equal(ModEffectiveStatus.Active, runtime.Catalog.Packages[0].Status);
    }

    [Fact]
    public void SearchAndRequestedStateFilterKeepPackageIdentityAndServicePolicy()
    {
        Write("Demaster/alpha/test.png", "metadata only");
        Write("Demaster/beta/test.png", "metadata only");
        using ModRuntime runtime = Runtime();
        Publish(runtime);
        MenuController menu = Menu(runtime);
        menu.Open("mods");
        menu.SelectEntry("mods", "Demaster/beta");
        _ = menu.CurrentScreen.Details(menu);
        menu.SelectEntry("mods", "mod-search");
        menu.Navigate(MenuInput.Confirm);
        foreach (char letter in "beta")
        {
            Assert.True(menu.EnterModSearchCharacter(letter));
        }
        menu.Navigate(MenuInput.Cancel);
        Assert.Contains(menu.Entries, entry => entry.Id == "Demaster/beta");
        Assert.DoesNotContain(menu.Entries, entry => entry.Id == "Demaster/alpha");
        Assert.Equal("Demaster/beta", menu.SelectedEntry!.Id);
        menu.Execute(new MenuAction("mod-filter"));
        Assert.Contains(menu.Entries, entry => entry.Id == "Demaster/beta");
        menu.Execute(new MenuAction("mod-filter"));
        Assert.DoesNotContain(menu.Entries, entry => entry.Action?.Kind == "mod-open-card");
        Assert.True(runtime.AutoEnableNewMods);
        Assert.False(runtime.IsReloadPending);
        Assert.DoesNotContain(menu.Entries, entry => entry.Id == "mod-refresh");
        Assert.NotNull(menu.BuildView());
    }

    [Fact]
    public void DiagnosticsGroupPackageIdsCaseInsensitivelyAndKeepMessagesSeparate()
    {
        using ModRuntime runtime = Runtime();
        Publish(runtime);
        runtime.ReportFailure(new("duplicate-package", "First problem.", "Tonberry/alpha", "hashmap/alpha.csv"));
        runtime.ReportFailure(new("duplicate-package", "Second problem.", "tonberry/ALPHA", "hashmap/beta.csv"));
        runtime.ReportFailure(new("resource-rejected", "Other mod problem.", "Demaster/beta"));
        runtime.ReportFailure(new("reload-failed", "Global problem."));
        MenuController menu = Menu(runtime);
        menu.Open("mods-diagnostics");
        Assert.Equal(3, menu.Entries.Count);
        Assert.Contains(menu.Entries, entry => entry.Label == "Tonberry/alpha");
        Assert.DoesNotContain(menu.Entries, entry => entry.Label.Contains("duplicate", StringComparison.Ordinal));
        menu.SelectEntry("mods-diagnostics", "diagnostic-mod-Tonberry/alpha");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("mods-package-diagnostics", menu.ScreenId);
        Assert.Equal(2, menu.Entries.Count);
        menu.SelectEntry(menu.ScreenId, "diagnostic-1");
        Assert.Equal("Duplicate mod", menu.SelectedEntry!.Label);
        Assert.Equal(new[] { "Tonberry/alpha", "Second problem.", "hashmap/beta.csv" }, menu.CurrentScreen.Details(menu));
        Assert.NotNull(menu.BuildView());
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("diagnostic-mod-Tonberry/alpha", menu.SelectedEntry!.Id);
        menu.SelectEntry(menu.ScreenId, "diagnostic-mod-Demaster/beta");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("Resource could not load", menu.SelectedEntry!.Label);
        Assert.Contains("Other mod problem.", menu.CurrentScreen.Details(menu));
        Assert.DoesNotContain("First problem.", menu.CurrentScreen.Details(menu));
        menu.Navigate(MenuInput.Cancel);
        menu.SelectEntry(menu.ScreenId, "diagnostic-mod-");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("Changes could not apply", menu.SelectedEntry!.Label);
        Assert.Equal(new[] { "Mod manager", "Global problem." }, menu.CurrentScreen.Details(menu));
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, true);
        }
    }

    private ModRuntime Runtime(Func<ModFormat, bool>? compatible = null, Func<ModCatalogSnapshot, ModPreparationResult>? prepare = null)
    {
        return new(root, compatible, prepare, watch: false, debounce: TimeSpan.Zero);
    }

    private static MenuController Menu(IModService service)
    {
        MenuController menu = new();
        menu.ConnectMods(service);
        return menu;
    }

    private void Write(string relative, string contents)
    {
        string path = Path.Combine(root, "Mods", relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, contents);
    }

    private static void Publish(ModRuntime runtime)
    {
        Assert.True(runtime.PreparePending(force: true));
        Assert.True(runtime.CommitPending());
    }
}
