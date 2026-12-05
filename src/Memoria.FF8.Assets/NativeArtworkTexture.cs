using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets;

/// <summary>Resolves edition artwork before composing native sprite parts.</summary>
internal static class NativeArtworkTexture
{
    public static PixelImage Resolve(IResourceSource source, ResourceKey owner, PixelImage original, int palette = 0, string subresource = "atlas", ResourceService? resources = null)
    {
        if (resources is not null)
        {
            return ResolveValue(resources, owner, original, palette, subresource).Image;
        }
        TextureBuildContext context = CreateContext(source.Descriptor, owner, original, palette, subresource, null);
        return (source as ITextureReplacementResolver)?.Resolve(context)?.Image ?? original;
    }

    internal static TextureValue ResolveValue(ResourceService resources, ResourceKey owner, PixelImage original, int palette = 0, string subresource = "atlas")
    {
        ResourceContent? encoded = resources.HasEncodedReplacement(owner) ? resources.Get(owner) : null;
        return resources.GetTexture(CreateContext(resources.Source, owner, original, palette, subresource, encoded)).Value;
    }

    private static TextureBuildContext CreateContext(ResourceSourceDescriptor source, ResourceKey owner, PixelImage original, int palette, string subresource, ResourceContent? encoded)
    {
        return new(new TextureKey(owner, subresource, palette), source, encoded?.Revision ?? 1, "native-artwork", original.Width, original.Height, () => original, encodedSource: encoded);
    }

    public static int Scale(PixelImage image, int logicalWidth, int logicalHeight)
    {
        int scale = image.Width / logicalWidth;
        if (scale < 1 || image.Width != logicalWidth * scale || image.Height != logicalHeight * scale)
        {
            throw new InvalidDataException("Artwork must preserve its native logical canvas at an integer scale.");
        }
        return scale;
    }
}
