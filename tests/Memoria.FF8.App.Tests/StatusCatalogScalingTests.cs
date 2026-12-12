using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class StatusCatalogScalingTests
{
    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData(32)]
    [InlineData(512)]
    public void FullStatusBuildAndFocusedSelectionUseOneCurrentEntrySnapshot(int count)
    {
        (MenuController menu, MenuCharacter owner) = Create(count);
        MenuScreenDefinition original = menu.CurrentScreen;
        int reads = 0;
        menu.Register(new() { Id = original.Id, Title = original.Title, Help = original.Help, Layout = original.Layout, Entries = controller =>
        {
            reads++;
            return original.Entries(controller);
        } });
        menu.SelectEntry(menu.ScreenId, $"move-{count - 1}");
        reads = 0;
        UiView view = menu.BuildView();
        Assert.Equal(1, reads);
        Assert.Equal($"move-{count - 1}", view.FocusedElement?.Id);
        reads = 0;
        Assert.Equal($"move-{count - 1}", menu.SelectedEntry?.Id);
        Assert.Equal(1, reads);
        reads = 0;
        menu.Navigate(MenuInput.Up);
        Assert.Equal(1, reads);
        Assert.Equal($"move-{count - 2}", menu.BuildView().FocusedElement?.Id);
        menu.SelectEntry(menu.ScreenId, $"move-{count - 1}");
        menu.BuildView();

        owner.LimitMoves[^1].Name = "Changed current move";
        owner.LimitMoves[^1].Description = "Changed current effect";
        menu.InvalidateLiveData();
        reads = 0;
        view = menu.BuildView();
        Assert.Equal(1, reads);
        Assert.Equal("Changed current move", menu.SelectedEntry?.Label);
        Assert.Equal("Changed current effect", menu.SelectedEntry?.Help);
        Assert.Contains(Labels(view.Root), label => label.Text == "Changed current move");
        Assert.Contains(Labels(view.Root), label => label.Id == "status-help" && label.Text == "Changed current effect");

        MenuLimitMove learning = new() { Id = "newly-known", Name = "Newly learned move", Description = "Newly learned effect", Learned = false };
        owner.LimitMoves.Add(learning);
        menu.InvalidateLiveData();
        Assert.DoesNotContain(menu.Entries, entry => entry.Id == learning.Id);
        learning.Learned = true;
        menu.InvalidateLiveData();
        menu.SelectEntry(menu.ScreenId, learning.Id);
        Assert.Equal(learning.Id, menu.BuildView().FocusedElement?.Id);
        Assert.Equal("Newly learned effect", menu.SelectedEntry?.Help);
        owner.LimitMoves.Remove(learning);
        menu.InvalidateLiveData();
        Assert.Equal($"move-{count - 1}", menu.BuildView().FocusedElement?.Id);

        owner.LimitMoves.RemoveAt(count - 1);
        menu.InvalidateLiveData();
        Assert.Equal($"move-{count - 2}", menu.BuildView().FocusedElement?.Id);
        owner.NativeLimitCommand = 11;
        owner.LimitBreak = "Duel";
        menu.InvalidateLiveData();
        Assert.Equal("status-limit", menu.ScreenId);
        Assert.Equal("status-duel", Assert.Single(menu.Entries).Destination);
        menu.BuildView();
    }

    [Trait("Category", "GameplayRegression")]
    [Fact]
    public void FullControllerAllocationGrowthIsLinearForAnExtendedTechniqueCatalog()
    {
        long small = BuildAllocation(64);
        long large = BuildAllocation(256);
        Assert.True(large <= small * 7, $"64 moves allocated {small} bytes; 256 moves allocated {large} bytes.");
    }

    [Trait("Category", "GameplayRegression")]
    [Fact]
    public void FailedCompositionDoesNotRetainAnEntrySnapshotForTheNextBuild()
    {
        (MenuController menu, MenuCharacter owner) = Create(32);
        MenuScreenDefinition original = menu.CurrentScreen;
        menu.Register(new() { Id = original.Id, Title = original.Title, Help = original.Help, Layout = original.Layout, Entries = original.Entries, BuildContent = (_, _) => throw new InvalidOperationException("Rejected presentation") });
        Assert.Throws<InvalidOperationException>(() => menu.BuildView());
        owner.LimitMoves[0].Name = "Changed after rejected presentation";
        menu.Register(original);
        Assert.Contains(Labels(menu.BuildView().Root), label => label.Text == "Changed after rejected presentation");
    }

    private static long BuildAllocation(int count)
    {
        (MenuController menu, _) = Create(count);
        menu.SelectEntry(menu.ScreenId, $"move-{count - 1}");
        menu.BuildView();
        menu.InvalidateLiveData();
        long before = GC.GetAllocatedBytesForCurrentThread();
        menu.BuildView();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    private static (MenuController Menu, MenuCharacter Owner) Create(int count)
    {
        MenuData data = new();
        MenuCharacter owner = new() { Id = "owner", Name = "Owner", InParty = true, NativeLimitCommand = 15, LimitBreak = "Blue Magic" };
        owner.LimitMoves.AddRange(Enumerable.Range(0, count).Select(index => new MenuLimitMove { Id = $"move-{index}", Name = $"Technique {index}", Description = $"Effect {index}", Learned = true }));
        data.Characters.Add(owner);
        MenuController menu = new(() => data);
        menu.Open("status-blue-magic");
        return (menu, owner);
    }

    private static IEnumerable<UiLabel> Labels(UiElement element)
    {
        if (element is UiLabel label)
        {
            yield return label;
        }
        foreach (UiElement child in element.Children)
        {
            foreach (UiLabel descendant in Labels(child))
            {
                yield return descendant;
            }
        }
    }
}
