using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private readonly Dictionary<string, Ff7BattleSummonModel> summonModels = new(StringComparer.OrdinalIgnoreCase);
    private Matrix4x4[] summonTransforms = [];

    private void DrawSummonModel(ITriangleRenderer renderer, Ff7BattleSummonModelDraw draw, CameraView view, Ff7BattleSummonAnimation? animation)
    {
        if (draw.Transparency == 4096)
        {
            return;
        }
        string bank = draw.ArchivePrefix;
        if (animation is not null && !string.Equals(animation.Bank, bank, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The selected summon animation belongs to another model.");
        }
        if (!summonModels.TryGetValue(bank, out Ff7BattleSummonModel? resource) || animation is not null && !ReferenceEquals(resource.Animation, animation))
        {
            LgpArchive archive = MagicArchive();
            resource = (animation ?? Ff7BattleSummonAnimation.Load(archive, bank)).LoadModel(archive);
            summonModels[bank] = resource;
        }
        BattleClipFrame frame = resource.Frame(draw.Clip, draw.Frame);
        Matrix4x4 world = draw.WorldTransform();
        if (summonTransforms.Length < resource.Model.Bones.Count)
        {
            summonTransforms = new Matrix4x4[resource.Model.Bones.Count];
        }
        Span<Matrix4x4> transforms = summonTransforms.AsSpan(0, resource.Model.Bones.Count);
        BattleRigidPose.WriteTransforms(resource.Model, frame, world, transforms);
        Ff7ModelMaterialState material = new() { Cull = true };
        for (int index = 0; index < transforms.Length; index++)
        {
            if (resource.Parts[index] is PcPolygonModel part)
            {
                DrawModel(renderer, part, resource.Textures, transforms[index], view, material, 1 - draw.Transparency / 4096f);
            }
        }
    }
}
