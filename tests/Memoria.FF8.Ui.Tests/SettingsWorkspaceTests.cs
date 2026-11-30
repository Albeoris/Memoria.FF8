namespace Memoria.FF8.Ui.Tests;

public sealed class SettingsWorkspaceTests
{
    [Theory]
    [InlineData(1280, 720, 1, false, false)]
    [InlineData(1280, 800, 1, false, false)]
    [InlineData(1280, 720, 1.5, true, false)]
    [InlineData(1280, 720, 3, true, true)]
    [InlineData(1920, 810, 1, false, false)]
    public void NavigationCollapsesBeforeInspectorAndActionsKeepTheirSpace(int width, int height, float scale, bool compactNavigation, bool compactInspector)
    {
        UiSettingsWorkspace workspace = new()
        {
            Header = new UiButton { Height = 66 },
            Navigation = new UiElement(),
            Content = new UiElement(),
            Inspector = new UiElement(),
            Footer = new UiButton { Height = 66 },
            TextScale = scale
        };
        workspace.Arrange(new(0, 0, width, height));

        Assert.Equal(compactNavigation, workspace.CompactNavigation);
        Assert.Equal(compactInspector, workspace.CompactInspector);
        Assert.Equal(compactNavigation, workspace.Navigation.Bounds.IsEmpty);
        Assert.Equal(compactInspector, workspace.Inspector.Bounds.IsEmpty);
        Assert.Equal((width - Math.Min(width, 1600)) / 2f, workspace.Header.Bounds.X);
        Assert.Equal(Math.Min(width, 1600), workspace.Footer.Bounds.Width);
        Assert.Equal(height, workspace.Footer.Bounds.Bottom);
        Assert.True(workspace.Header.Bounds.Bottom < workspace.Content.Bounds.Y);
        Assert.True(workspace.Footer.Bounds.Y > workspace.Content.Bounds.Bottom);
        if (!compactNavigation)
        {
            Assert.True(workspace.Navigation.Bounds.Right < workspace.Content.Bounds.X);
        }
        if (!compactInspector)
        {
            Assert.True(workspace.Content.Bounds.Right < workspace.Inspector.Bounds.X);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DrawerClipsItsControlsAndBlocksBackgroundPointerAndFocus(bool navigationDrawer)
    {
        int activated = 0;
        int backgroundHover = 0;
        int backgroundActivated = 0;
        UiButton background = new() { Hover = () => backgroundHover++, Click = () => backgroundActivated++ };
        UiButton entry = new() { Click = () => activated++ };
        UiButton secondEntry = new() { Height = 1300 };
        UiStack drawer = new() { UseMeasuredSizes = true };
        drawer.Children.Add(entry);
        drawer.Children.Add(secondEntry);
        UiSettingsWorkspace workspace = new()
        {
            Header = new UiButton { Click = () => backgroundActivated++ },
            Content = background,
            Footer = new UiButton { Click = () => backgroundActivated++ },
            Navigation = navigationDrawer ? drawer : new UiElement(),
            Inspector = navigationDrawer ? new UiElement() : drawer,
            TextScale = 1.75f
        };
        UiView view = new(workspace);
        view.Resize(1050, 720);
        Assert.True(view.Focus(background));

        workspace.NavigationOpen = navigationDrawer;
        workspace.InspectorOpen = !navigationDrawer;
        view.InvalidateLayout();
        Assert.False(view.Focus(background));
        Assert.Same(entry, view.FocusedElement);
        view.Pointer(entry.Bounds.X + 20, entry.Bounds.Y + 20, true);
        view.Pointer(entry.Bounds.X + 20, entry.Bounds.Y + 20, false);
        Assert.Equal(1, activated);

        float outsideX = navigationDrawer ? workspace.Content.Bounds.Right - 1 : workspace.Content.Bounds.X + 1;
        view.Pointer(outsideX, workspace.Content.Bounds.Y + 40, true);
        view.Pointer(outsideX, workspace.Content.Bounds.Y + 40, false);
        view.Pointer(workspace.Footer.Bounds.Right - 1, workspace.Footer.Bounds.Y + 10, true);
        Assert.Equal(0, backgroundHover);
        Assert.Equal(0, backgroundActivated);
        Assert.Same(workspace, workspace.HitTest(entry.Bounds.X + 20, workspace.Footer.Bounds.Y + 10));
        Assert.True(view.Key(UiKey.Tab));
        Assert.Same(secondEntry, view.FocusedElement);

        workspace.NavigationOpen = false;
        workspace.InspectorOpen = false;
        view.InvalidateLayout();
        Assert.True(view.Focus(background));
        Assert.True(view.Key(UiKey.Confirm));
        Assert.Equal(1, backgroundActivated);
    }

    [Fact]
    public void ScrollbarReflowsContentAtTheRemainingWidthAndRevealsLastRow()
    {
        UiElement first = new ReflowingControl { Focusable = true };
        UiButton last = new() { Height = 50 };
        UiStack stack = new() { UseMeasuredSizes = true, Gap = 0 };
        stack.Children.Add(first);
        stack.Children.Add(last);
        UiScrollPanel scroll = new() { MeasureContent = true, ScrollbarWidth = 20, Focusable = false };
        scroll.Children.Add(stack);
        UiView view = new(scroll);
        view.Resize(260, 100);

        Assert.Equal(170, scroll.ContentHeight);
        Assert.Equal(240, first.Bounds.Width);
        Assert.Equal(120, first.Bounds.Height);
        Assert.True(last.Bounds.Intersect(scroll.Bounds).IsEmpty);
        Assert.True(view.Focus(last));
        Assert.Equal(70, scroll.Offset);
        Assert.Equal(scroll.Bounds.Bottom, last.Bounds.Bottom);
        Assert.Same(last, scroll.HitTest(20, 90));
        Assert.Same(scroll, scroll.HitTest(245, 90));
        Assert.True(view.Key(UiKey.PageUp));
        Assert.Equal(0, scroll.Offset);
        view.Pointer(245, 99, true);
        Assert.Equal(70, scroll.Offset);
        Assert.Same(last, view.FocusedElement);

        view.Resize(260, 140);
        Assert.Equal(110, scroll.ContentHeight);
        Assert.Equal(0, scroll.Offset);
        Assert.Equal(260, first.Bounds.Width);
    }

    private sealed class ReflowingControl : UiElement
    {
        public override UiSize Measure(UiSize available)
        {
            return ResolveDesiredSize(260, available.Width < 250 ? 120 : 60, available);
        }
    }
}
