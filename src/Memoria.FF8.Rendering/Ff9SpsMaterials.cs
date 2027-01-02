using System.Globalization;
using Memoria.FF9.Resources;

namespace Memoria.FF8.Rendering;

/// <summary>Field billboards and battle status sprites use the same set of shader passes.</summary>
internal sealed class Ff9SpsMaterials
{
    private readonly UnityRenderState[] modes = new UnityRenderState[5];

    public Ff9SpsMaterials(Ff9Resources resources, bool reciprocalDepth)
    {
        for (int i = 0; i < modes.Length; i++)
        {
            string mode = i == 0 ? "None" : (i - 1).ToString(CultureInfo.InvariantCulture);
            UnityRenderState state = UnityRenderState.From(resources.ReadShaderPass("PSX/FieldSPS_Abr_" + mode), reciprocalDepth);
            TriangleMaterial material = state.Material with
            {
                PremultiplyAlpha = true,
                MinimumAlpha = i is 2 or 4 ? 0 : 0.1f,
                MinimumCoveredColor = i == 2 ? 0.035f : 0,
                ActorOpacity = i == 4 ? 0.25f : 1,
                ActorOpacityReplacesAlpha = i == 4,
                Sampler = TriangleSampler.LinearClamp
            };
            modes[i] = state with { Material = material };
        }
    }

    public UnityRenderState this[int blend] => modes[blend is >= 0 and <= 3 ? blend + 1 : 0];

    public IEnumerable<int> Queues => modes.Select(mode => mode.Queue);
}
