using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9FieldRenderer
{
    private readonly FieldPasses passes = new(resources);

    private sealed class FieldPasses
    {
        public readonly UnityRenderState[] Background = new UnityRenderState[5];
        public readonly UnityRenderState[] Actor = new UnityRenderState[5];
        public readonly UnityRenderState[] Sprite = new UnityRenderState[5];
        public readonly UnityRenderState MaskedActor;
        public readonly UnityRenderState Shadow;
        public readonly int[] Queues;

        public FieldPasses(Ff9Resources resources)
        {
            SortedSet<int> queues = [];
            for (int i = 0; i < 5; i++)
            {
                string mode = i == 0 ? "None" : (i - 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                Background[i] = Pass("FieldMap_Abr_" + mode, TriangleSampler.PointClamp, i == 2 ? 0.01f : 0.1f);
                Sprite[i] = Pass("FieldSPS_Abr_" + mode, TriangleSampler.PointWrap, i == 2 ? 0 : 0.1f, i == 2 ? 0.035f : 0);
                Actor[i] = i switch
                {
                    0 => Pass("FieldMapActor", TriangleSampler.LinearWrap, 0.5f),
                    1 => Pass("Actor_Abr_0", TriangleSampler.LinearWrap, 0, halfAlpha: true),
                    2 => Pass("Actor_Abr_1", TriangleSampler.LinearWrap, 0.01f, 0.01f),
                    3 => Pass("Actor_Abr_2", TriangleSampler.LinearWrap, 0.01f),
                    _ => Pass("Actor_Abr_3", TriangleSampler.LinearWrap, 0, 0.01f)
                };
            }
            MaskedActor = Pass("FieldMapActorMBGMask", TriangleSampler.LinearWrap, 0.1f);
            Shadow = Pass("FieldMapActorShadow", TriangleSampler.LinearClamp, 0, 0.01f);
            Queues = queues.ToArray();

            UnityRenderState Pass(string name, TriangleSampler sampler, float alpha, float minimumColor = 0, bool halfAlpha = false)
            {
                UnityRenderState state = UnityRenderState.From(resources.ReadShaderPass("PSX/" + name), reciprocalDepth: false);
                queues.Add(state.Queue);
                TriangleMaterial material = state.Material with
                {
                    Blend = halfAlpha ? TriangleBlend.HalfAdd : state.Material.Blend,
                    PremultiplyAlpha = true,
                    MinimumCoveredColor = minimumColor,
                    MinimumAlpha = alpha,
                    Sampler = sampler
                };
                return state with { Material = material };
            }
        }
    }

    private void DrawLayers(ITriangleRenderer target, FieldState state, FieldBackground scene, View view, bool movie = false, bool masked = false)
    {
        poses.Clear();
        shadows.Clear();
        int tile = 0;
        foreach (int queue in passes.Queues)
        {
            if (!movie && tile < tiles.Count && tiles[tile].Queue == queue)
            {
                DrawTiles(target, view, atlas!, queue, ref tile);
            }
            DrawActors(target, state, scene, view, queue, masked);
            if (passes.Shadow.Queue == queue)
            {
                foreach (var shadow in shadows)
                {
                    DrawShadow(target, view, scene.DepthShift, shadow.Actor, shadow.Pose, shadow.Light);
                }
            }
            DrawSprites(target, state, scene.DepthShift, view, queue);
        }
    }
}
