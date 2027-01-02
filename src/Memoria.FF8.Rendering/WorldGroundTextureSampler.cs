using System.Numerics;
using System.Runtime.CompilerServices;
using Albeoris.Games.FF8.Imaging;
using static Memoria.FF8.Rendering.TextureMipmaps;

namespace Memoria.FF8.Rendering;

/// <summary>Filters ground page colors for the software world comparison.</summary>
internal sealed class WorldGroundTextureSampler
{
    private static readonly ConditionalWeakTable<PixelImage, WorldGroundTextureSampler> samplers = new();
    private readonly List<PixelImage> levels;
    private readonly Vector2 textureSize;

    private WorldGroundTextureSampler(PixelImage texture)
    {
        levels = [texture];
        textureSize = new(texture.Width, texture.Height);
        while (texture.Width > 1 || texture.Height > 1)
        {
            texture = Downsample(texture);
            levels.Add(texture);
        }
    }

    internal static WorldGroundTextureSampler For(PixelImage texture) => samplers.GetValue(texture, static image => new(image));

    internal Rgba32 Sample(Vector2 uv, float distance, Vector3 textureStepX, Vector3 textureStepY, Rgba32 pointColor)
    {
        // Differentiate UV/Z divided by 1/Z to measure the footprint in source texels.
        Vector2 dx = (new Vector2(textureStepX.X, textureStepX.Y) - uv * textureStepX.Z) * distance * textureSize;
        Vector2 dy = (new Vector2(textureStepY.X, textureStepY.Y) - uv * textureStepY.Z) * distance * textureSize;
        float footprintSquared = MathF.Max(dx.LengthSquared(), dy.LengthSquared());
        float lod = footprintSquared > 1 ? MathF.Min(0.5f * MathF.Log2(footprintSquared), levels.Count - 1) : 0;
        int level = (int)lod;
        Vector4 filtered = Bilinear(levels[level], uv);
        if (lod > level)
        {
            filtered = Vector4.Lerp(filtered, Bilinear(levels[level + 1], uv), lod - level);
        }
        // Preserve the original cutout test while keeping transparent RGB out of nearby samples.
        return filtered.W > 0 ? new(ToByte(filtered.X / filtered.W), ToByte(filtered.Y / filtered.W), ToByte(filtered.Z / filtered.W), pointColor.A) : pointColor;
    }

    private static Vector4 Bilinear(PixelImage texture, Vector2 uv)
    {
        float x = Math.Clamp(uv.X * texture.Width - 0.5f, 0, texture.Width - 1);
        float y = Math.Clamp(uv.Y * texture.Height - 0.5f, 0, texture.Height - 1);
        int x0 = (int)x;
        int x1 = Math.Min(x0 + 1, texture.Width - 1);
        int y0 = (int)y * texture.Width;
        int y1 = Math.Min((int)y + 1, texture.Height - 1) * texture.Width;
        Rgba32[] pixels = texture.Pixels;
        Vector4 top = Vector4.Lerp(Premultiplied(pixels[y0 + x0]), Premultiplied(pixels[y0 + x1]), x - x0);
        Vector4 bottom = Vector4.Lerp(Premultiplied(pixels[y1 + x0]), Premultiplied(pixels[y1 + x1]), x - x0);
        return Vector4.Lerp(top, bottom, y - (int)y);
    }
}
