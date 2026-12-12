using System.Numerics;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets;

public sealed record CatalogVisualPose(EditableModel Model, int[] FrameCounts, float FrameRate, Func<int, float, bool, IReadOnlyList<Vector3[]>> Sample);

public sealed partial class GameAssets
{
    public CatalogVisualPose PrepareCatalogVisualPose(ModelCatalogEntry entry, EditableModel visual, string bank = "embedded", IModelOverrideSource? providers = null)
    {
        if (entry.Category == "World character")
        {
            byte[] worldBytes = resources.Read(new ResourceKey(entry.ResourcePath));
            FieldModel native = WorldAssetReader.ReadWorldCharacter(worldBytes, entry.ModelIndex);
            FieldModel world = providers?.Apply(entry.Id, native) ?? ModelVisualTargets.World(native, visual);
            if (world.Animations.Count == 0)
            {
                return RestPreview(visual);
            }
            return new(visual, world.Animations.Select(clip => clip.Frames.Count).ToArray(), ModelExchange.WorldFramesPerSecond, (slot, time, loop) =>
            {
                int count = world.Animations[slot].Frames.Count;
                float frame = loop ? time % count : Math.Clamp(time, 0, count - 1);
                int first = (int)frame;
                int next = loop ? (first + 1) % count : Math.Min(first + 1, count - 1);
                Vector3[] posed = WorldModelPose.PoseInterpolated(world, slot, first, next, frame - first, MathF.PI);
                Vector3[][] parts = new Vector3[visual.Meshes.Count][];
                int offset = 0;
                for (int i = 0; i < parts.Length; i++)
                {
                    int length = visual.Meshes[i].Vertices.Count;
                    parts[i] = posed.AsSpan(offset, length).ToArray();
                    for (int j = 0; j < length; j++)
                    {
                        Vector3 point = parts[i][j];
                        parts[i][j] = VisiblePosition(new(point.X, -point.Y, -point.Z), visual.Kind);
                    }
                    offset += length;
                }
                return parts;
            });
        }
        if (entry.Category == "Battle stage" || entry.Category == "World static")
        {
            return RestPreview(visual);
        }

        BattleModel nativeBattle = LoadCatalogBattleModel(entry, bank);
        BattleModel battle = providers?.ApplyBattleBank(entry.Id, bank, nativeBattle) ?? ModelVisualTargets.Battle(nativeBattle, visual, bank);
        if (battle.Animations.Count == 0)
        {
            return RestPreview(visual);
        }
        IReadOnlyList<int[]> groups = ModelExchange.BattleMeshPartGroups(visual);
        return new(visual, battle.Animations.Select(clip => clip.Frames.Count).ToArray(), ModelExchange.FramesPerSecond, (slot, frame, loop) =>
        {
            IReadOnlyList<Vector3[]> posed = battle.Pose(slot, frame, loop);
            Vector3[][] parts = new Vector3[visual.Meshes.Count][];
            for (int part = 0; part < groups.Count; part++)
            {
                int offset = 0;
                foreach (int i in groups[part])
                {
                    int length = visual.Meshes[i].Vertices.Count;
                    parts[i] = posed[part].AsSpan(offset, length).ToArray();
                    for (int j = 0; j < length; j++)
                    {
                        parts[i][j] = VisiblePosition(parts[i][j], visual.Kind);
                    }
                    offset += length;
                }
            }
            return parts;
        });
    }

    private static CatalogVisualPose RestPreview(EditableModel visual)
    {
        ModelVisualMapping placement = visual.ImportTarget!.VisualMapping! with { Joints = [], Slots = [], Static = true };
        FieldVisualRig rig = FieldVisualRig.Compile(visual, placement.Resolve(visual, 0, 0), [], 0);
        Matrix4x4[] transforms = rig.Sample([], 0, 1, new(0, 0, 0), Vector3.Zero, Vector3.Zero);
        EditableModel geometry = rig.ModelAtPhase(0, 1, new(0, 0, 0));
        IReadOnlyList<Vector3[]> pose = ModelExchange.ToAuthoringSpace(geometry, ModelExchange.PoseWithTransforms(geometry, transforms.Select(ModelExchange.ConvertTransform).ToArray()));
        return new(geometry, [], ModelExchange.FramesPerSecond, (_, _, _) => pose);
    }

    private static Vector3 VisiblePosition(Vector3 native, string kind) => ModelExchange.ToAuthoringSpace(new Vector3(native.X, native.Z, -native.Y), kind);
}
