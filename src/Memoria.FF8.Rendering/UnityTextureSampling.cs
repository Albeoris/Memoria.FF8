using Memoria.Unity.Formats;

namespace Memoria.FF8.Rendering;

internal static class UnityTextureSampling
{
    // Geometry and field atlases use the first decoded mip level.
    public static TriangleSampler Sampler(this UnityTexture2D texture, bool repeat = false)
    {
        return (texture.Settings.FilterMode, repeat ? 0 : texture.Settings.WrapMode) switch
        {
            (0, 0) => TriangleSampler.PointWrap,
            (0, 1) => TriangleSampler.PointClamp,
            (1 or 2, 0) => TriangleSampler.LinearWrap,
            (1 or 2, 1) => TriangleSampler.LinearClamp,
            _ => throw new NotSupportedException($"Unsupported Unity texture sampler for '{texture.Name}'.")
        };
    }
}
