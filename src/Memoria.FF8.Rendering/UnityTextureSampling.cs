using Memoria.Unity.Formats;

namespace Memoria.FF8.Rendering;

internal static class UnityTextureSampling
{
    // Unity bilinear uses the nearest mip. With one level the linear samplers are equivalent.
    public static TriangleSampler Sampler(this UnityTexture2D texture, bool repeat = false)
    {
        return (texture.Settings.FilterMode, repeat ? 0 : texture.Settings.WrapMode) switch
        {
            (0, 0) => TriangleSampler.PointWrap,
            (0, 1) => TriangleSampler.PointClamp,
            (1, 0) when texture.MipCount > 1 => TriangleSampler.BilinearWrap,
            (1, 1) when texture.MipCount > 1 => TriangleSampler.BilinearClamp,
            (1 or 2, 0) => TriangleSampler.LinearWrap,
            (1 or 2, 1) => TriangleSampler.LinearClamp,
            _ => throw new NotSupportedException($"Unsupported Unity texture sampler for '{texture.Name}'.")
        };
    }
}
