using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class MenuArtworkPublicationTests
{
    [Fact]
    public void Portrait_and_icon_bounds_leave_the_palette_bank_unloaded_until_a_composed_icon_is_drawn()
    {
        string directory = TestResources.GameDirectory;
        using IResourceSource source = GameDataSourceFactory.Open(directory);
        ResourceService resources = new(source);
        resources.Prepare(new WidePalette(2)).Commit();
        MenuArtworkProvider artwork = new(directory, resources);
        UiImageSource portrait = new(UiImageKind.CharacterPortrait, 0);
        UiImageSource icon = new(UiImageKind.Icon, 6);

        Assert.NotEmpty(artwork.Read(portrait).Pixels);
        var (_, _, width, height) = artwork.GetIconBounds(icon.Id);
        Assert.Empty(IconPaletteContexts(resources));

        PixelImage first = artwork.Read(icon);
        Assert.Equal(16, IconPaletteContexts(resources).Count());
        Assert.Equal((width * 2, height * 2), (first.Width, first.Height));
        Assert.Same(first, artwork.Read(icon));

        resources.Prepare(new WidePalette(3)).Commit();
        PixelImage updated = artwork.Read(icon);
        Assert.Equal((width * 3, height * 3), (updated.Width, updated.Height));
        Assert.Equal((width * 2, height * 2), (first.Width, first.Height));
        Assert.Same(updated, artwork.Read(icon));
    }

    private static IEnumerable<TextureBuildContext> IconPaletteContexts(ResourceService resources)
    {
        return resources.CaptureTextureContextsForPreparation().Where(context => context.Key.Owner.Path == "menu/icon.tex" && context.Key.Subresource == "atlas");
    }

    private sealed class WidePalette(int scale) : ITextureReplacementResolver
    {
        public TextureReplacement? Resolve(TextureBuildContext context)
        {
            return context.Key.Owner.Path == "menu/icon.tex" && context.Key.Subresource == "atlas" && context.Key.Palette == 15
                ? new TextureReplacement(new PixelImage(256 * scale, 256 * scale), "wide-palette", 256, 256)
                : null;
        }
    }
}
