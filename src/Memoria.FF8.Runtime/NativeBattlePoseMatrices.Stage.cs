using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleRigBone(short Parent, short Length);

public static partial class NativeBattlePoseMatrices
{
    // A pose can outlive a draw or be shared with another fork. All arrays are immutable after publication.
    private sealed class LocalPose(ImmutableArray<NativeBattleActionMatrix> matrices)
    {
        internal readonly ImmutableArray<NativeBattleActionMatrix> Matrices = matrices;
        internal volatile ProjectedPose? Body;
        internal volatile ProjectedPose? Linked;
    }

    public static ImmutableArray<NativeBattleActionMatrix> RigBoneMatrices(short scale, ImmutableArray<NativeBattleRigBone> bones, NativeBattleDecodedPose pose)
    {
        return PublishRigMatrices(BoneMatrices(scale, bones, pose));
    }

    public static ImmutableArray<NativeBattleActionMatrix> StageBoneMatrices(NativeBattlePoseSource source, NativeBattleDecodedPose pose)
    {
        return PrepareLocalPose(source, pose).Matrices;
    }

    private static LocalPose PrepareLocalPose(NativeBattlePoseSource source, NativeBattleDecodedPose pose)
    {
        Rig rig = ReadRig(source);
        return rig.Poses.GetOrAdd(pose, static (sample, owner) => new(PublishRigMatrices(BoneMatrices(owner.Scale, owner.Bones, sample, validateParents: false))), rig);
    }

    /// <summary>500FD0/5095B0 overwrites each retained stage matrix, including when508F90 is frozen.</summary>
    public static ImmutableArray<NativeBattleActionMatrix> ComposeStageCamera(ImmutableArray<NativeBattleActionMatrix> bones, NativeBattleActionMatrix camera, short groupAngle)
    {
        scoped ReadOnlySpan<short> view = camera.Rotation.AsSpan();
        Span<short> rotatedView = stackalloc short[9];
        if (groupAngle != 0)
        {
            MultiplyRotation(view, Rotation(new(0, groupAngle, 0)).Rotation, rotatedView);
            view = rotatedView;
        }

        ImmutableArray<NativeBattleActionMatrix>.Builder result = ImmutableArray.CreateBuilder<NativeBattleActionMatrix>(bones.Length);
        foreach (NativeBattleActionMatrix bone in bones)
        {
            short[] rotation = new short[9];
            MultiplyRotation(view, bone.Rotation.AsSpan(), rotation);
            (int x, int y, int z) = ApplyRoundedRotation(view, bone.X, bone.Y, bone.Z);
            result.Add(new(ImmutableCollectionsMarshal.AsImmutableArray(rotation), unchecked(x + camera.X), unchecked(y + camera.Y), unchecked(z + camera.Z), 4096));
        }
        return result.MoveToImmutable();
    }

    private static ImmutableArray<NativeBattleActionMatrix> PublishRigMatrices(Matrix[] matrices)
    {
        ImmutableArray<NativeBattleActionMatrix>.Builder result = ImmutableArray.CreateBuilder<NativeBattleActionMatrix>(matrices.Length);
        foreach (Matrix matrix in matrices)
        {
            // Each rig rotation is owned by this invocation and is no longer written after the rig is built.
            result.Add(new(ImmutableCollectionsMarshal.AsImmutableArray(matrix.Rotation), matrix.X, matrix.Y, matrix.Z, 4096));
        }
        return result.MoveToImmutable();
    }
}
