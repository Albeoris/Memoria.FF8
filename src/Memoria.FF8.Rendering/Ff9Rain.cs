using System.Numerics;
using Memoria.FF9.Resources;

namespace Memoria.FF8.Rendering;

/// <summary>The installed SPS rain program scales vertex RGB by one quarter and multiplies by interpolated alpha.</summary>
internal sealed class Ff9Rain(Ff9Resources resources)
{
    private UnityRenderState? pass;

    public TriangleMaterial Material
    {
        get
        {
            if (pass == null)
            {
                UnityRenderState source = UnityRenderState.From(resources.ReadShaderPass("SPS/SPSRain"));
                if (source.Cull || source.Material.DepthComparison != TriangleDepthComparison.Always)
                {
                    throw new NotSupportedException("Rain requires a two-sided screen pass without a depth test.");
                }
                pass = source with { Material = source.Material with { MinimumAlpha = 0, PremultiplyAlpha = true } };
            }
            return pass.Value.Material;
        }
    }

    public static Vector4 Color(float red, float green, float blue)
    {
        return new Vector4(new Vector3(red, green, blue) / (4 * 255f), 1);
    }

    public static Vector4 Peak(int distance)
    {
        int value = Math.Max(0, 240 - (distance >> 6));
        return Color(value, value, value);
    }
}
