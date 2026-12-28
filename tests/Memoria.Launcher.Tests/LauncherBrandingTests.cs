using Avalonia.Controls;
using Avalonia.Media.Imaging;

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
                Bitmap ff8Emblem = HeroEmblem(home.Children[(int)LauncherGame.Ff8]);
                Bitmap ff7Emblem = HeroEmblem(home.Children[(int)LauncherGame.Ff7]);
                Bitmap ff9Emblem = HeroEmblem(home.Children[(int)LauncherGame.Ff9]);
                WindowIcon lion = Assert.IsType<WindowIcon>(window.Icon);

                Assert.NotSame(ff7Emblem, ff8Emblem);
                Assert.NotSame(ff9Emblem, ff8Emblem);
                Assert.NotSame(ff9Emblem, ff7Emblem);
                Assert.Same(ff8Emblem, brand.Source);

                game.SelectedIndex = (int)LauncherGame.Ff7;
                Assert.Same(ff7Emblem, brand.Source);
                WindowIcon meteor = Assert.IsType<WindowIcon>(window.Icon);
                Assert.NotSame(lion, meteor);
                Assert.True(home.Children[1].IsVisible);
                Assert.False(home.Children[0].IsVisible);

                tabs.SelectedIndex = 1;
                game.SelectedIndex = (int)LauncherGame.Ff9;
                Assert.Contains("FINAL FANTASY IX", window.Title);
                Assert.Same(ff9Emblem, brand.Source);
                WindowIcon crystal = Assert.IsType<WindowIcon>(window.Icon);
                Assert.NotSame(lion, crystal);
                Assert.NotSame(meteor, crystal);
                Assert.False(home.Children[0].IsVisible);
                Assert.False(home.Children[1].IsVisible);
                Assert.True(home.Children[2].IsVisible);
                Assert.Equal(1, tabs.SelectedIndex);
                Assert.True(Assert.IsType<TabItem>(tabs.Items[1]).IsVisible);

                game.SelectedIndex = (int)LauncherGame.Ff8;
                Assert.False(home.Children[2].IsVisible);
                Assert.True(Assert.IsType<TabItem>(tabs.Items[1]).IsVisible);
                Assert.Same(ff8Emblem, brand.Source);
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

    private static Bitmap HeroEmblem(Control page)
    {
        StackPanel content = Assert.IsType<StackPanel>(page);
        Grid hero = Assert.IsType<Grid>(Assert.IsType<Border>(content.Children[0]).Child);
        return Assert.IsType<Bitmap>(Assert.Single(hero.Children.OfType<Image>()).Source);
    }
}
