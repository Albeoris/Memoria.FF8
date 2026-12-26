using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF9.Resources;
using Memoria.Unity.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9WorldRenderer
{
    private readonly Dictionary<PixelImage, DetailLayer> details = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(UnityTexture2D Texture, int Mip), byte[]> detailMips = [];

    // A depth-equal pass blends the tiled detail product over the base, fading it with projected depth.
    private readonly record struct DetailLayer(PixelImage Texture, float Strength, float Range)
    {
        public TriangleVertex Shade(TriangleVertex vertex)
        {
            float weight = Strength * Math.Clamp(vertex.ReciprocalW * Range, 0, 1);
            return vertex with { Color = vertex.Color with { W = weight } };
        }
    }

    private DetailLayer? Detail(WorldMaterial surface, PixelImage image)
    {
        if (surface.Detail is not UnityTexture2D detail || surface.Shader != "WorldMap/Terrain")
        {
            return null;
        }
        if (details.TryGetValue(image, out DetailLayer cached))
        {
            return cached;
        }
        UnityTextureBinding binding = surface.Properties.Textures["_DetailTex"];
        float footprint = MathF.Max(Math.Abs(binding.Scale.X) * detail.Width / image.Width, Math.Abs(binding.Scale.Y) * detail.Height / image.Height);
        int mip = Math.Clamp((int)MathF.Round(MathF.Log2(Math.Max(footprint, 1))), 0, detail.MipCount - 1);
        if (!detailMips.TryGetValue((detail, mip), out byte[]? texels))
        {
            detailMips.Add((detail, mip), texels = detail.DecodeRgba32(mip));
        }

        int width = Math.Max(1, detail.Width >> mip);
        int height = Math.Max(1, detail.Height >> mip);
        Rgba32[] product = new Rgba32[image.Width * image.Height];
        for (int y = 0; y < image.Height; y++)
        {
            float v = (1 - (y + 0.5f) / image.Height) * binding.Scale.Y + binding.Offset.Y;
            int row = height - 1 - (int)((v - MathF.Floor(v)) * height);
            for (int x = 0; x < image.Width; x++)
            {
                float u = (x + 0.5f) / image.Width * binding.Scale.X + binding.Offset.X;
                int column = (int)((u - MathF.Floor(u)) * width);
                int offset = (row * width + column) * 4;
                Rgba32 basis = image[x, y];
                product[y * image.Width + x] = new Rgba32(Multiply(basis.R, texels[offset]), Multiply(basis.G, texels[offset + 1]), Multiply(basis.B, texels[offset + 2]), basis.A);
            }
        }
        float strength = 1 - surface.Properties.Floats["_AlphaDetail"];
        float range = 1 / (1 - surface.Properties.Floats["_DetailMinDistance"]);
        DetailLayer result = new(new PixelImage(image.Width, image.Height, product), strength, range);
        details.Add(image, result);
        return result;

        static byte Multiply(byte a, byte b) => (byte)((a * b + 127) / 255);
    }
}
