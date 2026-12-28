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
        public readonly Ff9SpsMaterials Sprite;
        public readonly UnityRenderState MaskedActor;
        public readonly UnityRenderState Shadow;
        public readonly FieldMirrorQueue Mirror;
        public readonly record struct Layer(int Queue, bool Actors, bool Sprites);
        public readonly Layer[] Layers;

        public FieldPasses(Ff9Resources resources)
        {
            Sprite = new Ff9SpsMaterials(resources, reciprocalDepth: false);
            SortedSet<int> queues = new(Sprite.Queues);
            for (int i = 0; i < 5; i++)
            {
                string mode = i == 0 ? "None" : (i - 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                Background[i] = Pass("FieldMap_Abr_" + mode, TriangleSampler.LinearClamp, Memoria.FF9.Formats.FieldRenderer.MinimumAlpha((FieldBlend)i));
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
            Mirror = resources.MirrorQueue;
            queues.Add(Mirror.Queue);
            HashSet<int> actorQueues = [.. resources.FieldActors.Queues, Mirror.Queue, MaskedActor.Queue, .. Actor.Select(pass => pass.Queue)];
            queues.UnionWith(actorQueues);
            Layers = queues.Select(queue => new Layer(queue, actorQueues.Contains(queue), Sprite.Queues.Contains(queue))).ToArray();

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
        guests.Clear();
        poses.PrepareAppearance = AppearanceProvider is null ? null : PrepareAppearance;
        shadows.Clear();
        int tile = 0;
        foreach (FieldPasses.Layer layer in passes.Layers)
        {
            int queue = layer.Queue;
            if (!movie && tile < tiles.Count && tiles[tile].Queue == queue)
            {
                DrawTiles(target, view, atlas!, queue, ref tile);
            }
            if (layer.Actors)
            {
                DrawActors(target, state, scene, view, queue, masked);
            }
            if (passes.Shadow.Queue == queue)
            {
                foreach (var shadow in shadows)
                {
                    DrawShadow(target, view, scene.DepthShift, state, shadow.Id, shadow.Pose, shadow.Light);
                }
            }
            if (layer.Sprites)
            {
                DrawSprites(target, state, view, queue);
            }
        }
    }
}
