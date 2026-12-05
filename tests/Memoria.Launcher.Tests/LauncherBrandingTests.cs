using Avalonia.Controls;

namespace Memoria.Launcher.Tests;

[Collection("Incident dialog UI")]
public sealed class LauncherBrandingTests(LauncherHeadlessFixture fixture)
{
    [Fact]
    public async Task GameSelectionChangesHeaderAndWindowIconToMatchTheGameCard()
    {
        await fixture.Session.Dispatch(() =>
        {
            LauncherWindow window = new();
            try
            {
                Grid shell = Assert.IsType<Grid>(window.Content);
                Grid header = Assert.IsType<Grid>(Assert.IsType<Border>(shell.Children[0]).Child);
                ComboBox game = Assert.Single(header.Children.OfType<ComboBox>());
                var brand = Assert.Single(Assert.IsType<StackPanel>(header.Children[0]).Children.OfType<Image>());
                TabControl tabs = Assert.Single(shell.Children.OfType<TabControl>());
                TabItem play = Assert.IsType<TabItem>(tabs.Items[0]);
                StackPanel home = Assert.IsType<StackPanel>(Assert.IsType<Border>(Assert.IsType<ScrollViewer>(play.Content).Content).Child);
                Image ff8Emblem = HeroEmblem(home.Children[0]);
                Image ff7Emblem = HeroEmblem(home.Children[1]);
                WindowIcon lion = Assert.IsType<WindowIcon>(window.Icon);

                Assert.NotSame(ff7Emblem.Source, ff8Emblem.Source);
                Assert.Same(ff8Emblem.Source, brand.Source);

                game.SelectedIndex = 1;
                Assert.Same(ff7Emblem.Source, brand.Source);
                Assert.NotSame(lion, Assert.IsType<WindowIcon>(window.Icon));
                Assert.True(home.Children[1].IsVisible);
                Assert.False(home.Children[0].IsVisible);

                game.SelectedIndex = 0;
                Assert.Same(ff8Emblem.Source, brand.Source);
                Assert.Same(lion, window.Icon);
                Assert.True(home.Children[0].IsVisible);
                Assert.False(home.Children[1].IsVisible);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    private static Image HeroEmblem(Control page)
    {
        StackPanel content = Assert.IsType<StackPanel>(page);
        Grid hero = Assert.IsType<Grid>(Assert.IsType<Border>(content.Children[0]).Child);
        return Assert.Single(hero.Children.OfType<Image>());
    }
}
