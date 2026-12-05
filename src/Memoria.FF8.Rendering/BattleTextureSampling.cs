using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public static class BattleTextureSampling
{
    public static TriangleSampler Select(NativeBattleSamplerDecision decision, NativeBattleSamplerAllocation boundAllocation)
    {
        bool linear = decision.Linear == true;
        NativeBattleSamplerAddress? address = decision.Address ?? new NativeBattleSamplerDecision(boundAllocation, null, null).Address;
        return address switch
        {
            NativeBattleSamplerAddress.LegacyClamp => Select(linear, legacyClamp: true),
            NativeBattleSamplerAddress.ClampToEdge => linear ? TriangleSampler.LinearClamp : TriangleSampler.PointClamp,
            _ => Select(linear)
        };
    }

    public static TriangleSampler Select(bool linear, bool legacyClamp = false)
    {
        if (legacyClamp)
        {
            return linear ? TriangleSampler.LinearLegacyClamp : TriangleSampler.PointClamp;
        }
        return linear ? TriangleSampler.LinearWrap : TriangleSampler.PointWrap;
    }

    public static Vector4 Sample(PixelImage image, Vector2 uv, TriangleSampler sampler)
    {
        return Sample(image, uv, sampler, null);
    }

    internal static Vector4 Sample(PixelImage image, Vector2 uv, TriangleSampler sampler, Bc7TextureLevel? blocks)
    {
        if (sampler is TriangleSampler.PointWrap or TriangleSampler.PointClamp)
        {
            int x = (int)MathF.Floor(uv.X * image.Width);
            int y = (int)MathF.Floor(uv.Y * image.Height);
            return Read(image, x, y, sampler, blocks);
        }
        if (sampler is not (TriangleSampler.LinearWrap or TriangleSampler.LinearClamp or TriangleSampler.LinearLegacyClamp))
        {
            throw new ArgumentOutOfRangeException(nameof(sampler));
        }
        if (sampler == TriangleSampler.LinearLegacyClamp)
        {
            uv = Vector2.Clamp(uv, Vector2.Zero, Vector2.One);
        }
        Vector2 cell = uv * new Vector2(image.Width, image.Height) - new Vector2(0.5f);
        int left = (int)MathF.Floor(cell.X);
        int top = (int)MathF.Floor(cell.Y);
        float u = cell.X - left;
        float v = cell.Y - top;
        Vector4 upper = Vector4.Lerp(Read(image, left, top, sampler, blocks), Read(image, left + 1, top, sampler, blocks), u);
        Vector4 lower = Vector4.Lerp(Read(image, left, top + 1, sampler, blocks), Read(image, left + 1, top + 1, sampler, blocks), u);
        return Vector4.Lerp(upper, lower, v);
    }

    private static Vector4 Read(PixelImage image, int x, int y, TriangleSampler sampler, Bc7TextureLevel? blocks)
    {
        switch (sampler)
        {
            case TriangleSampler.PointWrap:
            case TriangleSampler.LinearWrap:
                x %= image.Width;
                y %= image.Height;
                x += x < 0 ? image.Width : 0;
                y += y < 0 ? image.Height : 0;
                break;
            case TriangleSampler.LinearLegacyClamp:
                if ((uint)x >= (uint)image.Width || (uint)y >= (uint)image.Height)
                {
                    return Vector4.Zero;
                }
                break;
            default:
                x = Math.Clamp(x, 0, image.Width - 1);
                y = Math.Clamp(y, 0, image.Height - 1);
                break;
        }
        Rgba32 texel = blocks is null ? image[x, y] : blocks.ReadTexel(x, y);
        return new Vector4(texel.R, texel.G, texel.B, texel.A) / 255f;
    }
}
