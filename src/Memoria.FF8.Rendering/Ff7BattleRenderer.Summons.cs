using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public readonly record struct Ff7BattleSummonBlend(Ff7BattleSummonModelDraw Previous, float Fraction)
{
    public Matrix4x4 WorldTransform(Ff7BattleSummonModelDraw current)
    {
        if (!float.IsFinite(Fraction) || Fraction is < 0 or > 1 || Previous.Clip != current.Clip || !string.Equals(Previous.ArchivePrefix, current.ArchivePrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("A summon blend requires matching models and clips and a finite fraction between zero and one.");
        }
        if (Fraction is 0 or 1)
        {
            return (Fraction == 0 ? Previous : current).WorldTransform();
        }
        Vector3 position = Vector3.Lerp(Previous.Position.ToVector(), current.Position.ToVector(), Fraction);
        float scale = float.Lerp(Previous.Scale, current.Scale, Fraction) / 4096f;
        if (Previous.KnightBasis is not null && current.KnightBasis is not null)
        {
            Quaternion from = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(Previous.KnightRotation()));
            Quaternion to = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(current.KnightRotation()));
            return Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(Quaternion.Slerp(from, to, Fraction)) * Matrix4x4.CreateTranslation(position);
        }
        float yaw = Angle(Previous.Yaw, current.Yaw, Fraction);
        float pitch = Angle(Previous.Pitch, current.Pitch, Fraction);
        return Matrix4x4.CreateRotationX(pitch) * BattleRigidPose.WorldTransform(position, yaw, new(Scale: scale));
    }

    private static float Angle(int start, int end, float fraction)
    {
        return (start + MathF.IEEERemainder(end - start, 4096) * fraction) * (MathF.Tau / 4096);
    }
}

public sealed partial class Ff7BattleRenderer
{
    private readonly Dictionary<string, Ff7BattleSummonModel> summonModels = new(StringComparer.OrdinalIgnoreCase);
    private Matrix4x4[] summonTransforms = [];

    private void DrawSummonModel(ITriangleRenderer renderer, Ff7BattleSummonModelDraw draw, CameraView view, Ff7BattleSummonAnimation? animation, Ff7BattleSummonBlend? blend)
    {
        if (draw.Companion is { } companion)
        {
            Ff7BattleSummonBlend? companionBlend = blend is { Previous.Companion: { } previous } pair && previous.ModelBank == companion.ModelBank ? new(previous, pair.Fraction) : null;
            DrawSummonModel(renderer, companion, view, null, companionBlend);
        }
        if (draw.Transparency == 4096)
        {
            return;
        }
        Matrix4x4 world = blend?.WorldTransform(draw) ?? draw.WorldTransform();
        float transparency = blend is { } motion ? float.Lerp(motion.Previous.Transparency, draw.Transparency, motion.Fraction) : draw.Transparency;
        DrawSummonPose(renderer, view, animation, draw.ArchivePrefix, draw.Clip, draw.Frame, world, transparency, blend, draw.HideEyeGroups);
    }

    private void DrawSummonPose(ITriangleRenderer renderer, CameraView view, Ff7BattleSummonAnimation? animation, string bank, int clip, int frameIndex, Matrix4x4 world, float transparency, Ff7BattleSummonBlend? blend = null, bool hideEyeGroups = false)
    {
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
        BattleClipFrame frame = resource.Frame(clip, frameIndex);
        BattleClipFrame? previous = blend is { } motion ? resource.Frame(clip, motion.Previous.Frame) : null;
        if (summonTransforms.Length < resource.Model.Bones.Count)
        {
            summonTransforms = new Matrix4x4[resource.Model.Bones.Count];
        }
        Span<Matrix4x4> transforms = summonTransforms.AsSpan(0, resource.Model.Bones.Count);
        BattleRigidPose.WriteTransforms(resource.Model, frame, world, transforms, null, previous, blend?.Fraction ?? 1);
        Ff7ModelMaterialState material = BeginEffectMaterial();
        int textured = 0;
        for (int index = 0; index < transforms.Length; index++)
        {
            if (resource.Parts[index] is PcPolygonModel part)
            {
                (int Left, int Right)? eyes = null;
                if (hideEyeGroups && textured < 4)
                {
                    // Choco/Mog numbers only textured groups, across the entire skeleton.
                    for (int group = 0; group < part.Groups.Count; group++)
                    {
                        if (part.Groups[group].TexturesUsed == 0)
                        {
                            continue;
                        }
                        if (textured == 2)
                        {
                            eyes = (group, -1);
                        }
                        if (textured == 3)
                        {
                            eyes = (eyes?.Left ?? -1, group);
                        }
                        textured++;
                    }
                }
                DrawModel(renderer, part, resource.Textures, transforms[index], view, material, 1 - transparency / 4096f, suppressedGroups: eyes);
            }
        }
    }
}
