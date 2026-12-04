using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class ModDiagnosticsTests
{
    [Fact]
    public void DiagnosticsTabSeparatesGroupCountsFromNamesAndShowsReadableTypesWithActualMessages()
    {
        using DiagnosticWorkspace workspace = new(watch: false);
        MenuController menu = workspace.Menu;
        menu.Open("mods");
        UiButton tab = Assert.IsType<UiButton>(Find(menu, "diagnostics-tab"));
        Assert.Equal("Diagnostics", tab.Text);
        Assert.Equal(new UiColor(255, 201, 88), tab.TextAccent);
        tab.Key(UiKey.Confirm);
        Assert.Equal("mods-diagnostics", menu.ScreenId);
        Assert.Equal("No current diagnostics", Assert.Single(menu.Entries).Label);
        UiView empty = menu.BuildView();
        Assert.Equal("diagnostics-tab", empty.FocusedElement?.Id);

        const string message = "This release needs a newer engine.";
        workspace.Runtime.ReportResourceRejection(new("native-availability", message, DiagnosticWorkspace.PackageId, "compatibility.json"));
        workspace.Runtime.ReportResourceRejection(new("native-descriptor", "The package declaration contains an invalid entry.", DiagnosticWorkspace.PackageId, "mod.json"));
        Assert.NotSame(empty, menu.BuildView());
        UiList groups = Assert.IsType<UiList>(Find(menu, "commands"));
        Assert.Equal("Named test mod", Assert.Single(groups.Items));
        Assert.Equal("2", Assert.Single(groups.SecondaryItems));
        Assert.Equal(UiAlignment.End, groups.SecondaryAlignment);
        Assert.Single(menu.Entries);

        Assert.Equal("commands", menu.BuildView().FocusedElement?.Id);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("mods-package-diagnostics", menu.ScreenId);
        Assert.Equal(["Compatibility", "Package metadata"], menu.Entries.Select(entry => entry.Label));
        Assert.Equal("Compatibility", menu.SelectedEntry?.Label);
        UiElement details = Find(menu, "mods-diagnostic-message");
        Assert.Contains(Descendants(details).OfType<UiLabel>(), label => label.Text == message);
        Assert.Contains(Descendants(details).OfType<UiLabel>(), label => label.Text == "compatibility.json");
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("mods-diagnostics", menu.ScreenId);
    }

    [Fact]
    public void WatchedDescriptorChangesRefreshOpenGroupsAndDetailsWithoutPublishingRejectedChanges()
    {
        using DiagnosticWorkspace workspace = new(watch: true);
        MenuController menu = workspace.Menu;
        long generation = workspace.Runtime.Catalog.Generation;
        menu.Open("mods-diagnostics");
        UiView emptyView = menu.BuildView();

        File.WriteAllText(workspace.Descriptor, """{"id":"diagnostic-example","name":false,"package":"Memoria","description":{"en":"Example"}}""");
        ModDiagnostic? first = null;
        UiView rejectedView = emptyView;
        UiList? rejectedGroups = null;
        workspace.PumpUntil(() =>
        {
            first = workspace.Runtime.Diagnostics.SingleOrDefault(diagnostic => diagnostic.Code == "native-descriptor");
            if (first is null)
            {
                return false;
            }

            rejectedView = menu.BuildView();
            rejectedGroups = Assert.IsType<UiList>(Assert.Single(Descendants(rejectedView.Root), element => element.Id == "commands"));
            // A later file notification can clear the reload-failed message while another refresh is pending.
            return rejectedGroups.SecondaryItems.SequenceEqual(["2"]);
        });
        Assert.Equal(generation, workspace.Runtime.Catalog.Generation);
        Assert.NotSame(emptyView, rejectedView);
        Assert.Equal("Named test mod", Assert.Single(rejectedGroups!.Items));

        menu.Navigate(MenuInput.FocusLeft);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("mods-package-diagnostics", menu.ScreenId);
        menu.Navigate(MenuInput.Down);
        Assert.Equal("Package metadata", menu.SelectedEntry?.Label);
        Assert.Contains(first!.Message, Details(menu));
        UiView staleDetails = menu.BuildView();

        File.WriteAllText(workspace.Descriptor, """{"id":"diagnostic-example","name":"Named test mod","package":"Memoria","description":{"en":"Example"},"unknown":true}""");
        ModDiagnostic? changed = null;
        workspace.PumpUntil(() =>
        {
            changed = workspace.Runtime.Diagnostics.SingleOrDefault(diagnostic => diagnostic.Code == "native-descriptor");
            return changed is not null && changed.Message != first.Message;
        });
        Assert.Equal(generation, workspace.Runtime.Catalog.Generation);
        Assert.NotSame(staleDetails, menu.BuildView());
        Assert.Equal("Package metadata", menu.SelectedEntry?.Label);
        Assert.Contains(changed!.Message, Details(menu));
        Assert.DoesNotContain(first.Message, Details(menu));

        File.WriteAllText(workspace.Descriptor, DiagnosticWorkspace.ValidDescriptor);
        workspace.PumpUntil(() => workspace.Runtime.Diagnostics.Count == 0);
        Assert.Equal("mods-package-diagnostics", menu.ScreenId);
        Assert.Equal("No current diagnostics", Assert.Single(menu.Entries).Label);
        Assert.False(Find(menu, "mods-diagnostic-message").Visible);
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("mods-diagnostics", menu.ScreenId);
        Assert.Equal("No current diagnostics", Assert.Single(menu.Entries).Label);
    }

    private static string[] Details(MenuController menu) => Descendants(Find(menu, "mods-diagnostic-message")).OfType<UiLabel>().Select(label => label.Text).ToArray();

    private static UiElement Find(MenuController menu, string id) => Assert.Single(Descendants(menu.BuildView().Root), element => element.Id == id);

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

    private sealed class DiagnosticWorkspace : IDisposable
    {
        internal const string PackageId = "Memoria/diagnostic-example";
        internal const string ValidDescriptor = """{"id":"diagnostic-example","name":"Named test mod","package":"Memoria","description":{"en":"Example"}}""";
        private readonly string root = Path.Combine(Path.GetTempPath(), "ff8-mod-diagnostics-" + Guid.NewGuid().ToString("N"));

        internal DiagnosticWorkspace(bool watch)
        {
            string mods = Path.Combine(root, "Mods");
            string package = Path.Combine(mods, "Memoria", "Example folder");
            Directory.CreateDirectory(package);
            Descriptor = Path.Combine(package, "mod.json");
            File.WriteAllText(Descriptor, ValidDescriptor);
            File.WriteAllText(Path.Combine(package, "content.txt"), "A package payload.");
            Runtime = new(root, modsDirectory: mods, watch: watch, debounce: TimeSpan.FromMilliseconds(20));
            Menu.ConnectMods(Runtime);
            PumpUntil(() => Runtime.Catalog.Generation > 0);
        }

        internal string Descriptor { get; }
        internal ModRuntime Runtime { get; }
        internal MenuController Menu { get; } = new();

        internal void PumpUntil(Func<bool> ready)
        {
            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            while (!ready())
            {
                if (Runtime.PreparePending())
                {
                    Runtime.CommitPending();
                }
                if (Menu.IsOpen)
                {
                    Menu.BuildView();
                }
                timeout.Token.ThrowIfCancellationRequested();
                Thread.Sleep(20);
            }
        }

        public void Dispose()
        {
            Menu.DisconnectMods();
            Runtime.Dispose();
            Directory.Delete(root, recursive: true);
        }
    }
}
