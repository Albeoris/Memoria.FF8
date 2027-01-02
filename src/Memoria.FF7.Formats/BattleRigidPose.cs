using System.Numerics;

namespace Memoria.FF7.Formats;

public readonly record struct BattleActorPoseTransform(float AngleX = 0, float AngleY = 0, float AngleZ = 0, float X = 0, float Y = 0, float Z = 0, float? Scale = null, BattleRotationWords? WorldRotation = null);

public static class BattleRigidPose
{
    public static Vector3 BonePosition(BattleModelData model, BattleClipFrame frame, Vector3 actorPosition, float facingRadians, int bone, BattleActorPoseTransform? extra = null)
    {
        return BonePoint(model, frame, actorPosition, facingRadians, bone, Vector3.Zero, extra);
    }

    public static Vector3 BonePoint(BattleModelData model, BattleClipFrame frame, Vector3 actorPosition, float facingRadians, int bone, Vector3 localPoint, BattleActorPoseTransform? extra = null)
    {
        Matrix4x4 world = WorldTransform(actorPosition, facingRadians, extra);
        return BonePoint(model, frame, world, bone, localPoint, extra);
    }

    public static Vector3 BonePoint(BattleModelData model, BattleClipFrame frame, Matrix4x4 world, int bone, Vector3 localPoint, BattleActorPoseTransform? extra = null)
    {
        return Vector3.Transform(localPoint, BoneTransform(model, frame, world, bone, extra));
    }

    public static Matrix4x4 BoneTransform(BattleModelData model, BattleClipFrame frame, Matrix4x4 world, int bone, BattleActorPoseTransform? extra = null)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)bone, (uint)model.Bones.Count);
        if (bone == 0)
        {
            return FrameTransform(frame, extra) * world;
        }
        Span<Matrix4x4> transforms = model.Bones.Count <= 64 ? stackalloc Matrix4x4[model.Bones.Count] : new Matrix4x4[model.Bones.Count];
        WriteTransforms(model, frame, world, transforms, extra);
        return transforms[bone - 1];
    }

    public static Matrix4x4 WorldTransform(Vector3 position, float facingRadians, BattleActorPoseTransform? extra)
    {
        Matrix4x4 rotation = extra?.WorldRotation is { } words ? Ff7BattleEffectMatrix.RotateYxz(words).Matrix : Matrix4x4.CreateRotationY(facingRadians);
        return Matrix4x4.CreateScale(extra?.Scale ?? 1) * rotation * Matrix4x4.CreateTranslation(position);
    }

    public static void WriteTransforms(BattleModelData model, BattleClipFrame frame, Matrix4x4 world, Span<Matrix4x4> transforms, BattleActorPoseTransform? extra = null)
    {
        WriteBoneTransforms(model, frame, FrameTransform(frame, extra) * world, transforms, extra);
    }

    public static Matrix4x4 WriteTransforms(BattleModelData model, BattleClipFrame frame, Matrix4x4 world, Span<Matrix4x4> transforms, BattleActorPoseTransform? extra, BattleClipFrame? previous, float fraction)
    {
        Matrix4x4 root = FrameTransform(frame, extra, previous, fraction) * world;
        WriteBoneTransforms(model, frame, root, transforms, extra, previous, fraction);
        return root;
    }

    public static void WriteJointTransforms(BattleModelData model, BattleClipFrame frame, Matrix4x4 world, Span<Matrix4x4> joints, BattleActorPoseTransform? extra)
    {
        if (joints.Length != model.Bones.Count + 1)
        {
            throw new ArgumentException("The joint buffer must include the root and all bones.", nameof(joints));
        }
        joints[0] = FrameTransform(frame, extra) * world;
        WriteBoneTransforms(model, frame, joints[0], joints[1..], extra);
    }

    private static void WriteBoneTransforms(BattleModelData model, BattleClipFrame frame, Matrix4x4 root, Span<Matrix4x4> transforms, BattleActorPoseTransform? extra, BattleClipFrame? previous = null, float fraction = 1)
    {
        IReadOnlyList<BattleBone> bones = model.Bones;
        bool rootOnly = frame.Rotations.Count == 1;
        if ((!rootOnly && frame.Rotations.Count != bones.Count + 1) || transforms.Length != bones.Count)
        {
            throw new InvalidDataException("FFVII battle clip has a different joint count from its skeleton.");
        }

        for (int index = 0; index < bones.Count; index++)
        {
            int parent = bones[index].Parent;
            Matrix4x4 attachment = parent < 0 ? root : Matrix4x4.CreateTranslation(extra?.X ?? 0, extra?.Y ?? 0, bones[parent].Length + (extra?.Z ?? 0)) * transforms[parent];
            BattleRotationWords local = rootOnly ? default : frame.Rotations[index + 1];
            Matrix4x4 rotation = rootOnly || previous is null ? Rotation(local, extra) : BlendRotation(previous.Rotations[index + 1], local, fraction, extra);
            transforms[index] = rotation * attachment;
        }
    }

    public static Vector3 WeaponPosition(BattleClipFrame frame, Vector3 actorPosition, float facingRadians, Vector3 point, BattleActorPoseTransform? extra = null)
    {
        Matrix4x4 world = WorldTransform(actorPosition, facingRadians, extra);
        return Vector3.Transform(point, FrameTransform(frame, extra) * world);
    }

    public static Matrix4x4 FrameTransform(BattleClipFrame frame, BattleActorPoseTransform? extra = null)
    {
        if (frame.Rotations.Count == 0)
        {
            throw new InvalidDataException("A battle pose requires a root rotation.");
        }
        return Rotation(frame.Rotations[0], extra) * Matrix4x4.CreateTranslation(frame.X + (extra?.X ?? 0), frame.Y + (extra?.Y ?? 0), frame.Z + (extra?.Z ?? 0));
    }

    public static Matrix4x4 FrameTransform(BattleClipFrame frame, BattleActorPoseTransform? extra, BattleClipFrame? previous, float fraction)
    {
        if (previous is null)
        {
            return FrameTransform(frame, extra);
        }
        if (frame.Rotations.Count == 0 || frame.Rotations.Count != previous.Rotations.Count || !float.IsFinite(fraction) || fraction is < 0 or > 1)
        {
            throw new InvalidDataException("A battle pose blend requires matching joints and a finite fraction between zero and one.");
        }
        if (fraction is 0 or 1)
        {
            return FrameTransform(fraction == 0 ? previous : frame, extra);
        }
        Vector3 position = Vector3.Lerp(new(previous.X, previous.Y, previous.Z), new(frame.X, frame.Y, frame.Z), fraction);
        Matrix4x4 rotation = BlendRotation(previous.Rotations[0], frame.Rotations[0], fraction, extra);
        return rotation * Matrix4x4.CreateTranslation(position.X + (extra?.X ?? 0), position.Y + (extra?.Y ?? 0), position.Z + (extra?.Z ?? 0));
    }

    private static Matrix4x4 BlendRotation(BattleRotationWords previous, BattleRotationWords current, float fraction, BattleActorPoseTransform? extra)
    {
        if (previous == current || fraction == 1)
        {
            return Rotation(current, extra);
        }
        if (fraction == 0)
        {
            return Rotation(previous, extra);
        }
        return BlendRotation(Rotation(previous, extra), Rotation(current, extra), fraction);
    }

    public static Matrix4x4 BlendRotation(Matrix4x4 previous, Matrix4x4 current, float fraction)
    {
        Quaternion from = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(previous));
        Quaternion to = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(current));
        return Matrix4x4.CreateFromQuaternion(Quaternion.Slerp(from, to, fraction));
    }

    public static Matrix4x4 Rotation(BattleRotationWords words, BattleActorPoseTransform? extra = null)
    {
        const float radiansPerWord = MathF.Tau / 4096;
        const float degreesPerWord = 360f / 4096;
        float x = words.X + (extra?.AngleX ?? 0) / degreesPerWord;
        float y = words.Y + (extra?.AngleY ?? 0) / degreesPerWord;
        float z = words.Z + (extra?.AngleZ ?? 0) / degreesPerWord;
        return Matrix4x4.CreateRotationZ(z * radiansPerWord) * Matrix4x4.CreateRotationX(x * radiansPerWord) * Matrix4x4.CreateRotationY(y * radiansPerWord);
    }
}
