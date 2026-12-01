using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets.Remastered;

public sealed partial class RemasteredGameDataSource
{
    private readonly Dictionary<int, PixelImage> iconAtlases = [];

    private PixelImage? ReadSplitIconAtlas(int palette)
    {
        if (iconAtlases.TryGetValue(palette, out PixelImage? atlas))
        {
            return atlas;
        }
        string[] paths = Enumerable.Range(0, 4).Select(page => RemasteredArtworkPaths.SplitIconStem(language, palette, page) + ".png").ToArray();
        if (!paths.Any(Contains))
        {
            return null;
        }
        if (!paths.All(Contains))
        {
            throw new InvalidDataException("A split menu icon atlas requires all four pages for the selected language and palette.");
        }
        int scale = 0;
        for (int page = 0; page < paths.Length; page++)
        {
            using Stream stream = Open(paths[page]);
            byte[] encoded = Read(stream);
            atlas = TextureImageDecoder.DecodePng(encoded, paths[page], (width, height) =>
            {
                int pageScale = width / 128;
                if (pageScale < 1 || width != pageScale * 128 || height != width)
                {
                    throw new InvalidDataException("A split menu icon page must preserve its 128 by 128 logical canvas at an integer scale.");
                }
                if (atlas is null)
                {
                    scale = pageScale;
                    atlas = new PixelImage(256 * scale, 256 * scale);
                }
                else if (pageScale != scale)
                {
                    throw new InvalidDataException("Split menu icon pages must use the same integer scale.");
                }
                // Pages retain their CLUT number and cover the native atlas in row-major 128x128 quadrants.
                return (atlas, page % 2 * width, page / 2 * height);
            });
        }
        iconAtlases.Add(palette, atlas!);
        return atlas;
    }
}
