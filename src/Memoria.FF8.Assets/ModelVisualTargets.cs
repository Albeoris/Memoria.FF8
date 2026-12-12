using System.Numerics;

namespace Memoria.FF8.Assets;

public static class ModelVisualTargets
{
    public static FieldModel World(FieldModel original, EditableModel visual)
    {
        FieldVisualBinding binding = Mapping(visual).Resolve(visual, original.Bones.Count, original.Animations.Count);
        return FieldVisualRig.Bind(original, visual, binding, WorldModelPose.BindTransforms(original));
    }

    public static WorldStaticModel World(WorldStaticModel original, EditableModel visual) => ModelExchange.ToWorld(StaticGeometry(visual), original) with { UsesVisualMaterials = true };

    public static BattleStage Stage(BattleStage original, EditableModel visual)
    {
        EditableModel geometry = StaticGeometry(visual);
        return ModelExchange.ToStage(geometry, original) with { VisualOverride = geometry, NativeSource = original.NativeSource is { } source ? source with { VisualStage = BattleVisualSurfaces.Stage(geometry) } : null };
    }

    public static BattleModel Battle(BattleModel original, EditableModel visual, string bank)
    {
        FieldVisualBinding binding = Mapping(visual).Resolve(visual, original.Bones.Count, original.Animations.Count, bank);
        Matrix4x4[] rest = new Matrix4x4[original.Bones.Count];
        for (int bone = 0; bone < rest.Length; bone++)
        {
            int parent = original.Bones[bone].Parent;
            rest[bone] = parent < 0 ? Matrix4x4.Identity : Matrix4x4.CreateTranslation(0, 0, original.Bones[parent].Length * original.Scale) * rest[parent];
        }
        FieldVisualRig rig = FieldVisualRig.Compile(visual, binding, rest, original.Animations.Count);
        BattleModel presentation = ModelExchange.ToBattle(rig.Model, original);
        return original with { VisualRig = rig, VisualMeshes = presentation.Meshes, VisualTextures = presentation.Textures };
    }

    private static ModelVisualMapping Mapping(EditableModel visual) => visual.ImportTarget?.VisualMapping ?? throw new InvalidDataException("A bound presentation requires a visual mapping.");

    private static EditableModel StaticGeometry(EditableModel visual)
    {
        ModelVisualMapping mapping = Mapping(visual);
        if (!mapping.Static || mapping.Joints.Count != 0 || mapping.Slots.Count != 0)
        {
            throw new InvalidDataException("A static model target requires rest geometry without animation slots or native joints.");
        }
        FieldVisualRig rig = FieldVisualRig.Compile(visual, mapping.Resolve(visual, 0, 0), [], 0);
        Matrix4x4[] transforms = rig.Sample([], 0, 1, new(0, 0, 0), Vector3.Zero, Vector3.Zero);
        EditableModel geometry = ModelExchange.WithMorphPose(rig.Model, null, 0);
        IReadOnlyList<Vector3[]> positions = ModelExchange.PoseWithTransforms(geometry, transforms.Select(ModelExchange.ConvertTransform).ToArray());
        EditableMesh[] meshes = geometry.Meshes.Select((mesh, index) => mesh with
        {
            Vertices = mesh.Vertices.Select((vertex, corner) => vertex with { Position = positions[index][corner], Joints = Vector4.Zero, Weights = Vector4.Zero }).ToArray(),
            Node = -1,
            Skinned = false,
            InverseBindMatrices = null,
            Transform = Matrix4x4.Identity
        }).ToArray();
        return geometry with { Bones = [], Animations = [], Meshes = meshes };
    }
}
