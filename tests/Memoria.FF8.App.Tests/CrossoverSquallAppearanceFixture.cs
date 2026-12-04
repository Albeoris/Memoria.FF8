using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Assets.Localization;
using Memoria.FF8.Resources;

namespace Memoria.FF8.App.Tests;

internal static class CrossoverSquallAppearanceFixture
{
    private static readonly Rgba32 First = new(0, 255, 195, 255);
    private static readonly Rgba32 Alternate = new(255, 0, 195, 255);

    internal static Dictionary<string, byte[]> Files(string gameDirectory, bool alternate)
    {
        using GameAssets assets = new(gameDirectory);
        FieldModel source = assets.LoadFieldModelSource(assets.GetFieldModelSource("bghall_1", 0));
        ResourceTextureList textures = Assert.IsType<ResourceTextureList>(source.Textures);
        Dictionary<string, byte[]> files = new(StringComparer.Ordinal);
        Rgba32 ink = alternate ? Alternate : First;

        for (int ordinal = 0; ordinal < textures.Count; ordinal++)
        {
            PixelImage image = textures[ordinal];
            TextureTarget target = TextureTarget.FromKey(textures.TextureKeys[ordinal]);
            WriteImage(target, image);
            if (ordinal == 0 && FieldEyeMaterial.HasNativeVariants(source))
            {
                WriteImage(target with { Variant = "eyes-open" }, FieldEyeMaterial.Resolve(source, closed: false));
                WriteImage(target with { Variant = "eyes-closed" }, FieldEyeMaterial.Resolve(source, closed: true));
            }
        }

        return files;

        void WriteImage(TextureTarget target, PixelImage original)
        {
            Rgba32[] pixels = original.Pixels.Select(pixel => pixel.A == 0 ? pixel : ink).ToArray();
            files.Add(target.CanonicalPath(), LocalizationArtworkExporter.EncodePng(new(original.Width, original.Height, pixels)));
        }
    }

    internal static Fingerprint ReadFrame(string pngPath)
    {
        PixelImage image = TextureImageDecoder.Decode(File.ReadAllBytes(pngPath), pngPath).Image;
        return Measure(image.Width, image.Height, image.Pixels);
    }

    internal static Fingerprint Measure(int width, int height, Rgba32[] pixels)
    {
        int first = 0;
        int alternate = 0;
        foreach (Rgba32 pixel in pixels)
        {
            if (pixel.B >= 110 && pixel.R <= 8 && pixel.G >= pixel.B + 25)
            {
                first++;
            }
            if (pixel.B >= 110 && pixel.G <= 8 && pixel.R >= pixel.B + 25)
            {
                alternate++;
            }
        }
        string sha256 = Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(pixels.AsSpan())));
        return new(width, height, first, alternate, sha256);
    }

    internal sealed record Fingerprint(int Width, int Height, int FirstPixels, int AlternatePixels, string Sha256);
}
