using System.Numerics;
using System.Collections.Immutable;
using Memoria.FF7.Runtime;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

/// <summary>The host's posed actor geometry in the current source effect's coordinate space.</summary>
internal sealed record CrossoverNativeForeignTarget(int HostSlot, NativeBattleModelTransform Transform, NativeBattleActionMatrix World, NativeBattleEffectActorGeometry Anchors, Ff7BattleActorGeometry Geometry, Matrix4x4 HostToOrigin)
{
    public short Facing { get; init; }
    public NativeBattleGraphicsModel? NativeModel { get; init; }
    public NativeBattleGraphicsResource? NativeResource { get; init; }
    public bool CanReact { get; init; }
    public bool? AtStandingPose { get; init; }
    public uint? NativeStatusFlags { get; init; }

    public NativeBattleForeignActor ToActor(BattleModelOwner owner)
    {
        NativeBattleForeignModelGeometry mesh;
        if (Geometry.HasDeferredMesh)
        {
            mesh = NativeBattleForeignModelGeometry.FromPose(World, Anchors, ReadMesh);
        }
        else
        {
            var (faces, vertices) = ReadMesh();
            mesh = new(World, Anchors, faces) { Vertices = vertices };
        }
        NativeBattleVector anchor = Anchors.Anchor241;
        NativeBattleActionMatrix poseWorld = NativeBattleForeignPlacement.World(Transform, 0, Facing, 0);
        NativeBattleActionMatrix inversePose = NativeBattleForeignPlacement.Inverse(poseWorld);
        return new(owner, Transform, new(anchor.X, anchor.Y, anchor.Z, checked((short)(Anchors.LocalBounds.Maximum.Y - Anchors.LocalBounds.Minimum.Y))), ReadBone)
        {
            Facing = Facing,
            NativeModel = NativeModel,
            NativeResource = NativeResource,
            CanReact = CanReact,
            AtStandingPose = AtStandingPose,
            StatusFlags = NativeStatusFlags,
            BoneCount = Geometry.Bones.Length,
            Geometry = mesh,
            Pose = new(poseWorld, Geometry.Bones.SelectMany(bone => new[] { bone.Start, bone.End }).Select(point => NativeBattleGfMatrices.Transform460840(inversePose, Word(Vector3.Transform(point, HostToOrigin)))).ToImmutableArray(), (selector, fraction) => NativeBattleGfMatrices.Transform460840(inversePose, ReadBone(selector, fraction))) { BoneParents = Geometry.BoneParents, BoneMatrices = Geometry.BoneTransforms.Select(matrix => BoneMatrix(matrix * HostToOrigin)).ToImmutableArray() }
        };

        (ImmutableArray<NativeBattleForeignModelFace> Faces, ImmutableArray<NativeBattleVector> Vertices) ReadMesh()
        {
            Ff7BattleActorGeometry posed = Geometry.Materialize();
            ImmutableArray<NativeBattleForeignModelFace> faces;
            if (!posed.GuestFaces.IsDefaultOrEmpty)
            {
                if (posed.GuestSurfaces.IsDefault || posed.GuestSurfaces.Length != posed.GuestFaces.Length)
                {
                    throw new NotSupportedException("The host guest geometry has no original material provider.");
                }
                faces = posed.GuestFaces.Select((face, index) => new NativeBattleForeignModelFace(LocalVertex(face.A), LocalVertex(face.B), LocalVertex(face.C), posed.GuestSurfaces[index])).ToImmutableArray();
            }
            else
            {
                faces = posed.Faces.Select(face => new NativeBattleForeignModelFace(LocalVertex(face.A), LocalVertex(face.B), LocalVertex(face.C), face.Surface ?? throw new NotSupportedException("The host posed geometry has no original material provider.")) { VertexIndices = face.VertexIndices }).ToImmutableArray();
            }
            if (faces.IsEmpty)
            {
                throw new NotSupportedException("The host posed geometry has no material-bearing triangle provider.");
            }
            return (faces, posed.Vertices.Select(LocalVertex).ToImmutableArray());
        }

        NativeBattleActionMatrix BoneMatrix(Matrix4x4 matrix)
        {
            short Q(float value) => checked((short)NativePrecision53.RoundInteger(value * 4096));
            NativeBattleActionMatrix world = new([Q(matrix.M11), Q(matrix.M21), Q(matrix.M31), Q(matrix.M12), Q(matrix.M22), Q(matrix.M32), Q(matrix.M13), Q(matrix.M23), Q(matrix.M33)], NativePrecision53.RoundInteger(matrix.M41), NativePrecision53.RoundInteger(matrix.M42), NativePrecision53.RoundInteger(matrix.M43), 4096);
            return NativeBattleGfMatrices.Compose56C2F0(inversePose, world);
        }

        NativeBattleVector ReadBone(byte selector, short fraction)
        {
            if (selector is 240 or 241)
            {
                return ReadSemanticBone(selector, fraction, anchor, () => Anchors.Anchor240);
            }
            if (selector >= Geometry.Bones.Length || fraction is < 0 or > 4096)
            {
                throw new NotSupportedException("The host skeleton cannot supply the selected posed bone segment.");
            }
            (Vector3 start, Vector3 end) = Geometry.Bones[selector];
            NativeBattleVector first = Word(Vector3.Transform(start, HostToOrigin));
            NativeBattleVector second = Word(Vector3.Transform(end, HostToOrigin));
            return new(Interpolate(first.X, second.X), Interpolate(first.Y, second.Y), Interpolate(first.Z, second.Z));

            short Interpolate(short from, short to) => checked((short)(from + ((to - from) * fraction >> 12)));
        }
    }
    /// <summary>Foreign F0 is the posed root-to-impact segment; F1 is the host's canonical impact point.</summary>
    public static NativeBattleVector ReadSemanticBone(byte selector, short fraction, NativeBattleVector impact, Func<NativeBattleVector> readRoot)
    {
        if (selector == 241 && fraction is >= 0 and <= 4096 || selector == 240 && fraction == 4096)
        {
            return impact;
        }
        if (selector != 240 || fraction is < 0 or > 4096)
        {
            throw new NotSupportedException($"The host target cannot supply native bone selector {selector:X2} at fraction {fraction}.");
        }
        NativeBattleVector root = readRoot();
        return new(Interpolate(root.X, impact.X), Interpolate(root.Y, impact.Y), Interpolate(root.Z, impact.Z));

        short Interpolate(short start, short end) => checked((short)(start + ((end - start) * fraction >> 12)));
    }

    public static CrossoverNativeForeignTarget Read(Ff7BattleSession host, int slot, Ff7BattleActorGeometry geometry, Matrix4x4 originToHost, NativeBattleGraphicsRules? graphicsRules = null)
    {
        if (slot is < 0 or 3 or > 9 || geometry.SkeletonPoints.IsDefaultOrEmpty || !geometry.HasDeferredMesh && geometry.Faces.IsDefaultOrEmpty && geometry.GuestFaces.IsDefaultOrEmpty || !Matrix4x4.Invert(originToHost, out Matrix4x4 inverse))
        {
            throw new InvalidDataException("The native effect requires the actual posed host actor geometry.");
        }
        NativeBattleVector position = Word(Vector3.Transform(geometry.GuestRoot ?? host.RenderActorPlacement(slot).Position, inverse));
        NativeBattleVector first = Word(Vector3.Transform(geometry.SkeletonPoints[0], inverse));
        NativeBattleVector second = Word(Vector3.Transform(geometry.GuestEffectAnchor ?? host.GuestEffectTargetAnchor(slot), inverse));
        NativeBattleVector[] joints = geometry.SkeletonPoints.Select(point => Local(point, inverse, position)).ToArray();
        NativeBattleEffectLocalBounds bounds = new(new(joints.Min(point => point.X), joints.Min(point => point.Y), joints.Min(point => point.Z)), new(joints.Max(point => point.X), joints.Max(point => point.Y), joints.Max(point => point.Z)));
        NativeBattleActionMatrix world = new([4096, 0, 0, 0, 4096, 0, 0, 0, 4096], position.X, position.Y, position.Z, 4096);
        float yaw = host.RenderActorPlacement(slot).Yaw * MathF.Tau / 4096;
        Vector3 facing = Vector3.TransformNormal(new(MathF.Sin(yaw), 0, MathF.Cos(yaw)), inverse);
        uint? statusFlags = null;
        if (graphicsRules is not null)
        {
            statusFlags = graphicsRules.Project(host.GetOriginSavedStatuses(slot), host.GetOriginBattleStatuses(slot));
        }
        return new(slot, new(position, position, 0, position.Y, 4096), world, new(first, second, position.Y, bounds), geometry, inverse) { Facing = unchecked((short)NativePrecision53.RoundInteger(Math.Atan2(facing.X, facing.Z) * 4096 / (2 * Math.PI))), CanReact = host.CanPresentGuestReaction(slot), AtStandingPose = host.IsGuestTargetStanding(slot), NativeStatusFlags = statusFlags };
    }

    public NativeBattleVector LocalVertex(Vector3 point) => Local(point, HostToOrigin, Transform.Position28);

    internal static uint ProjectHostStatusFlags(uint statuses, NativeBattleGraphicsRules graphicsRules)
    {
        return graphicsRules.Project(Ff7GuestBattleStatuses.ToOrigin(statuses), Ff7GuestBattleStatuses.ToOriginBattle(statuses));
    }

    private static NativeBattleVector Local(Vector3 point, Matrix4x4 inverse, NativeBattleVector position)
    {
        return Word(Vector3.Transform(point, inverse) - new Vector3(position.X, position.Y, position.Z));
    }

    private static NativeBattleVector Word(Vector3 point) => new(Word(point.X), Word(point.Y), Word(point.Z));
    private static short Word(float value) => checked((short)NativePrecision53.RoundInteger(value));
}
