using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public static partial class NativeBattlePoseMatrices
{
    private readonly record struct ProjectionInput(NativeBattleActionMatrix Camera, NativeBattleActionMatrix World, short? BillboardRotation, NativeBattleVector? Eye, NativeBattleLinkedModelTransform? Linked, NativeBattleVector? Contact)
    {
        internal static ProjectionInput Read(NativeBattleGraphicsModel model, NativeBattleActionMatrix camera, NativeBattleVector? eye, bool linked, bool useBillboard)
        {
            NativeBattleActionMatrix world = model.GeometryWorldMatrix ?? throw new NotSupportedException("Native502D40 requires its retained model matrix.");
            bool billboard = useBillboard && ((model.Flags2 ?? throw new NotSupportedException("Native502D40 requires its actual model flagsWORD2.")) & 1) != 0;
            if (billboard && eye is null)
            {
                throw new NotSupportedException("Native502D40 billboard geometry requires its current camera eye.");
            }
            short? rotation = billboard ? model.Rotation14 ?? throw new NotSupportedException("Native502D40 billboard geometry requires its signed model rotationWORD14.") : null;
            return new(camera, world, rotation, billboard ? eye : null, linked ? model.LinkedTransform : null, linked ? model.LinkedContactOffset : null);
        }

        internal NativeBattleActionMatrix ComposeBasis()
        {
            NativeBattleActionMatrix basis = NativeBattleGfMatrices.Compose56C2F0(Camera, World);
            if (BillboardRotation is not short rotation || Eye is not NativeBattleVector eye)
            {
                return basis;
            }
            int x = unchecked((short)World.X) - eye.X;
            int z = unchecked((short)World.Z) - eye.Z;
            int angle = NativePrecision53.RoundInteger(Math.Atan2(x, z) * (double)BitConverter.Int32BitsToSingle(0x4422F983));
            return NativeBattleGfMatrices.RotateY56D020(basis, unchecked(angle - rotation - 1024));
        }

        internal bool Matches(in ProjectionInput other)
        {
            return BillboardRotation == other.BillboardRotation && Eye == other.Eye && Linked == other.Linked && Contact == other.Contact &&
                SameMatrix(Camera, other.Camera) && SameMatrix(World, other.World);
        }
    }

    private sealed record ProjectedPose(ProjectionInput Input, ImmutableArray<NativeBattleActionMatrix> Matrices);

    internal static bool SameMatrix(NativeBattleActionMatrix? cache, NativeBattleActionMatrix? current)
    {
        return ReferenceEquals(cache, current) || cache is not null && current is not null &&
            cache.X == current.X && cache.Y == current.Y && cache.Z == current.Z && cache.Scale == current.Scale &&
            cache.Rotation.AsSpan().SequenceEqual(current.Rotation.AsSpan());
    }

    /// <summary>502D40/5095B0 camera-compose each original508C90 bone matrix before509B30 publishes GTE registers.</summary>
    public static ImmutableArray<NativeBattleActionMatrix> GeometryMatrices(NativeBattleGraphicsModel model, NativeBattlePoseSource source, NativeBattleActionMatrix camera, NativeBattleVector? actualCameraEye = null)
    {
        ImmutableArray<NativeBattleActionMatrix> current = NativeBattleBodyBoneMatrices.Require(model, source);
        ProjectionInput input = ProjectionInput.Read(model, camera, actualCameraEye, linked: false, useBillboard: true);
        // A second composition without a fresh 508C90 must start from the already composed matrices.
        if (model.SequenceState?.DecodedPose is not { } pose || !ReadRig(source).Poses.TryGetValue(pose, out LocalPose? local) || local.Matrices != current)
        {
            return ComposeStageCamera(current, input.ComposeBasis(), 0);
        }
        if (local.Body is { } previous && previous.Input.Matches(input))
        {
            return previous.Matrices;
        }
        ImmutableArray<NativeBattleActionMatrix> matrices = ComposeStageCamera(current, input.ComposeBasis(), 0);
        local.Body = new(input, matrices);
        return matrices;
    }

    public static NativeBattleGraphicsModel ComposeGeometryMatrices502D40(NativeBattleGraphicsModel model, NativeBattlePoseSource source, NativeBattleActionMatrix camera, NativeBattleVector? actualCameraEye = null)
    {
        ImmutableArray<NativeBattleActionMatrix> matrices = GeometryMatrices(model, source, camera, actualCameraEye);
        return model with { CurrentBodyBoneMatrices = model.CurrentBodyBoneMatrices! with { Matrices = matrices } };
    }

    internal static NativeBattleActionMatrix GeometryBasis502D40(NativeBattleGraphicsModel model, NativeBattleActionMatrix camera, NativeBattleVector? actualCameraEye)
    {
        return ProjectionInput.Read(model, camera, actualCameraEye, linked: false, useBillboard: true).ComposeBasis();
    }

    public static ImmutableArray<NativeBattleActionMatrix> ModelGroupMatrices50F190(NativeBattleGraphicsModel model, NativeBattlePoseSource source, NativeBattleActionMatrix camera)
    {
        return NativeBattleBodyBoneMatrices.Require(ComposeGeometryMatrices5095B0(model, source, camera), source);
    }

    public static NativeBattleGraphicsModel ComposeGeometryMatrices5095B0(NativeBattleGraphicsModel model, NativeBattlePoseSource source, NativeBattleActionMatrix camera)
    {
        camera.Validate();
        NativeBattleBodyBoneMatrices.Require(model, source);
        NativeBattleActionMatrix previous = model.GeometryWorldMatrix ?? throw new NotSupportedException("Native502D40 requires its prior502AB0 model matrix; reconstructing it after the current service is unsupported.");
        Matrix world = new(previous.Rotation.ToArray(), previous.X, previous.Y, previous.Z);
        Matrix view = new(camera.Rotation.ToArray(), camera.X, camera.Y, camera.Z);
        Matrix basis = Compose(view, world);
        return NativeBattleBodyBoneMatrices.Compose5095B0(model, new(basis.Rotation.ToImmutableArray(), basis.X, basis.Y, basis.Z, 4096));
    }

    public static NativeBattleActionMatrix PublishGeometryWorldMatrix502AB0(NativeBattleGraphicsModel model, NativeBattlePoseSource source, NativeBattleModelScaleVector? pointedScale = null)
    {
        uint pointer = model.ScaleVectorAddress48 ?? throw new NotSupportedException("Native502AB0 requires the retained model DWORD30 scale pointer; migrate the named older snapshot explicitly.");
        if (pointer == 0 && pointedScale is not null || pointer != 0 && pointedScale is null)
        {
            throw new NotSupportedException("Native502AB0 requires the actual three DWORD scale values exactly when its model pointer is nonnull.");
        }
        NativeBattleModelTransform transform = model.Transform ?? throw new NotSupportedException("Native502AB0 requires its model transform WORDs.");
        NativeBattleActionMatrix root = NativeBattleBodyBoneMatrices.Require(model, source)[0];
        return ModelMatrix(model, transform, root, pointedScale);
    }

    public static ImmutableArray<NativeBattleActionMatrix> LinkedGeometryMatrices502D40(NativeBattleGraphicsModel model, NativeBattlePoseSource source, NativeBattleActionMatrix camera)
    {
        return ComposeLinkedGeometry(model, source, camera, null, false);
    }

    public static ImmutableArray<NativeBattleActionMatrix> LinkedDrawGeometryMatrices502D40(NativeBattleGraphicsModel model, NativeBattlePoseSource source, NativeBattleActionMatrix camera, NativeBattleVector? actualCameraEye = null)
    {
        return ComposeLinkedGeometry(model, source, camera, actualCameraEye, true);
    }

    private static ImmutableArray<NativeBattleActionMatrix> ComposeLinkedGeometry(NativeBattleGraphicsModel model, NativeBattlePoseSource source, NativeBattleActionMatrix camera, NativeBattleVector? actualCameraEye, bool useBillboard)
    {
        NativeBattleSequenceState state = model.SequenceState ?? throw new NotSupportedException("Native linked geometry requires its independent pose owner.");
        NativeBattleDecodedPose pose = ReadLinkedDecodedPose(state, source);
        LocalPose local = PrepareLocalPose(source, pose);
        ProjectionInput input = ProjectionInput.Read(model, camera, actualCameraEye, linked: true, useBillboard);
        if (local.Linked is { } previous && previous.Input.Matches(input))
        {
            return previous.Matrices;
        }
        NativeBattleActionMatrix basis = LinkedVisualBasis(model, input.ComposeBasis());
        ImmutableArray<NativeBattleActionMatrix> matrices = ComposeStageCamera(local.Matrices, basis, 0);
        local.Linked = new(input, matrices);
        return matrices;
    }

    internal static NativeBattleActionMatrix LinkedVisualBasis(NativeBattleGraphicsModel model, NativeBattleActionMatrix basis)
    {
        Matrix result = LinkedBasis(model, basis);
        return new(result.Rotation.ToImmutableArray(), result.X, result.Y, result.Z, 4096);
    }

    private static Matrix LinkedBasis(NativeBattleGraphicsModel model, NativeBattleActionMatrix basis)
    {
        NativeBattleLinkedModelTransform local = model.ReadEffectiveLinkedTransform() ?? throw new NotSupportedException("Native linked geometry requires its actual local WORDs20..32.");
        Matrix parent = new(basis.Rotation.ToArray(), basis.X, basis.Y, basis.Z);
        Matrix localMatrix = Rotation(local.Rotation) with { X = local.Position.X, Y = local.Position.Y, Z = local.Position.Z };
        return Compose(parent, localMatrix);
    }
}
