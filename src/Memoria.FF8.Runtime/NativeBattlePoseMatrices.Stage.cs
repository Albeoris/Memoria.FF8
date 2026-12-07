using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleRigBone(short Parent, short Length);

public static partial class NativeBattlePoseMatrices
{
    public static ImmutableArray<NativeBattleActionMatrix> RigBoneMatrices(short scale, ImmutableArray<NativeBattleRigBone> bones, NativeBattleDecodedPose pose)
    {
        return PublishRigMatrices(BoneMatrices(scale, bones, pose));
    }

    public static ImmutableArray<NativeBattleActionMatrix> StageBoneMatrices(NativeBattlePoseSource source, NativeBattleDecodedPose pose)
    {
        return PublishRigMatrices(BoneMatrices(source, pose));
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
