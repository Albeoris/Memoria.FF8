using Albeoris.Games.FF8.Imaging;

namespace Memoria.FF8.Rendering;

public sealed partial class FieldRenderer
{
    private Dictionary<PixelImage, BackgroundAtlasRegion> backgroundAtlas = new(ReferenceEqualityComparer.Instance);
    private BackgroundAtlasRegion GpuBackgroundRegion(PixelImage image)
    {
        if (backgroundAtlas.TryGetValue(image, out BackgroundAtlasRegion region))
        {
            return region;
        }
        backgroundAtlas = BackgroundTextureAtlas.Build(BackgroundAtlasImages());
        return backgroundAtlas[image];
    }
}
