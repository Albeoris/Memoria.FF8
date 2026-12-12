using System.Numerics;

namespace Memoria.FF8.Assets;

/// <summary>Samples an independently authored visual hierarchy in native model space.</summary>
public sealed class FieldVisualRig
{
    private readonly IReadOnlyDictionary<int, int?> clips;
    private readonly IReadOnlyDictionary<string, FieldVisualSocketBinding> sockets;
    private readonly bool hasFallback;
    private readonly int[] sourceByNode;
    private readonly int[] nativeOwners;
    private readonly int[] order;
    private readonly Matrix4x4[] sourceRestRotations;
    private readonly Matrix4x4[] targetRestRotations;
    private readonly Matrix4x4 calibratedAxes;
    private readonly Matrix4x4 inverseAxes;
    private readonly Matrix4x4 placement;

    public EditableModel Model { get; }
    internal FieldVisualBinding Binding { get; }
    public bool HasMorphTargets { get; }

    public static FieldModel Bind(FieldModel native, EditableModel visual, FieldVisualBinding binding, IReadOnlyList<Matrix4x4>? nativeRest = null)
    {
        if (nativeRest is not null && nativeRest.Count != native.Bones.Count)
        {
            throw new InvalidDataException("A visual model reference pose must contain every joint in the native rig.");
        }
        FieldVisualRig rig = Compile(visual, binding, nativeRest ?? native.ReadBindTransforms(), native.Animations.Count);
        return ModelExchange.ToField(rig.Model, native, rig.nativeOwners) with { VisualRig = rig, SpringBones = [], SpringSurface = null };
    }

    public static FieldVisualRig Compile(EditableModel visual, FieldVisualBinding binding, IReadOnlyList<Matrix4x4> nativeRest, int? nativeSlots = null)
    {
        binding.Validate(visual, nativeRest.Count, nativeSlots);
        return new(AttachRigidMeshes(visual), binding, nativeRest);
    }

    private FieldVisualRig(EditableModel model, FieldVisualBinding binding, IReadOnlyList<Matrix4x4> nativeRest)
    {
        Model = model;
        Binding = binding;
        HasMorphTargets = model.Meshes.Any(mesh => mesh.MorphTargets.Count != 0);
        clips = binding.Slots.ToDictionary(slot => slot.NativeSlot, slot => slot.VisualClip);
        sockets = binding.Sockets.ToDictionary(socket => socket.Socket, StringComparer.Ordinal);
        hasFallback = binding.Static || binding.Joints.Count != 0;
        calibratedAxes = Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(new(binding.AxisX, binding.AxisY, binding.AxisZ, binding.AxisW)));
        inverseAxes = Matrix4x4.Transpose(calibratedAxes);
        placement = calibratedAxes * Matrix4x4.CreateScale(binding.Scale) * Matrix4x4.CreateTranslation(binding.OffsetX, binding.OffsetY, binding.OffsetZ);
        order = FieldSpringBoneSimulation.OrderBones(model.Bones.Select(bone => bone.Parent).ToArray());
        sourceByNode = Enumerable.Repeat(-1, model.Bones.Count).ToArray();
        foreach (FieldVisualJointBinding joint in binding.Joints)
        {
            sourceByNode[joint.VisualNode] = joint.NativeBone;
        }
        nativeOwners = new int[order.Length];
        sourceRestRotations = new Matrix4x4[nativeRest.Count];
        foreach (FieldVisualJointBinding joint in binding.Joints)
        {
            sourceRestRotations[joint.NativeBone] = Rotation(nativeRest[joint.NativeBone]);
        }
        targetRestRotations = new Matrix4x4[order.Length];
        foreach (int node in order)
        {
            EditableBone bone = model.Bones[node];
            Matrix4x4 parent = bone.Parent >= 0 ? targetRestRotations[bone.Parent] : Matrix4x4.Identity;
            targetRestRotations[node] = NativeRotation(bone.Rotation) * parent;
            nativeOwners[node] = sourceByNode[node] >= 0 ? sourceByNode[node] : bone.Parent >= 0 ? nativeOwners[bone.Parent] : -1;
        }
    }

    /// <summary>Native motion and the explicit offset for authored root motion are in actor units, after visual scale and calibration.</summary>
    public Matrix4x4[] Sample(IReadOnlyList<Matrix4x4> nativeGlobals, int nativeSlot, int nativeFrameCount, FieldVisualPhase phase, Vector3 nativeMotion, Vector3 authoredMotionOffset)
    {
        if (nativeGlobals.Count != sourceRestRotations.Length || (uint)phase.Frame >= nativeFrameCount || (uint)phase.NextFrame >= nativeFrameCount || !float.IsFinite(phase.Fraction) || phase.Fraction is < 0 or > 1)
        {
            throw new InvalidDataException("A visual pose requires the bound native hierarchy and a valid phase in the selected gameplay slot.");
        }
        if (phase.Fraction == 1)
        {
            phase = new(phase.NextFrame, phase.NextFrame, 0);
        }
        bool mappedSlot = clips.TryGetValue(nativeSlot, out int? visualClip);
        if (!mappedSlot && !hasFallback)
        {
            throw new InvalidDataException($"Native slot {nativeSlot} has no visual action or fallback.");
        }
        bool useNativeRotations = !mappedSlot || visualClip.HasValue;
        EditableBone[] locals = Model.Bones.ToArray();
        bool[] keyedRotation = new bool[locals.Length];
        if (visualClip is int clip)
        {
            SampleClip(Model.Animations[clip], phase, nativeFrameCount, locals, keyedRotation);
        }
        Matrix4x4[] globals = new Matrix4x4[locals.Length];
        Matrix4x4[] rotations = new Matrix4x4[locals.Length];
        foreach (int node in order)
        {
            EditableBone bone = locals[node];
            Matrix4x4 parentRotation = bone.Parent >= 0 ? rotations[bone.Parent] : Matrix4x4.Identity;
            Matrix4x4 localRotation = NativeRotation(bone.Rotation);
            int source = sourceByNode[node];
            if (source >= 0 && useNativeRotations && !keyedRotation[node])
            {
                localRotation = TransferRotation(targetRestRotations[node], sourceRestRotations[source], Rotation(nativeGlobals[source]), parentRotation, calibratedAxes, inverseAxes);
            }
            rotations[node] = localRotation * parentRotation;
            Matrix4x4 local = ModelExchange.ToNativeTransform(Matrix4x4.CreateScale(bone.Scale)) * localRotation;
            local.Translation = ModelExchange.ToNative(bone.Translation);
            globals[node] = bone.Parent >= 0 ? local * globals[bone.Parent] : local;
        }
        Matrix4x4 modelToActor = placement * Matrix4x4.CreateTranslation(visualClip.HasValue ? authoredMotionOffset : nativeMotion);
        for (int node = 0; node < globals.Length; node++)
        {
            globals[node] *= modelToActor;
        }
        return globals;
    }

    public bool TryGetSocket(IReadOnlyList<Matrix4x4> posed, string socket, out Matrix4x4 transform)
    {
        if (!sockets.TryGetValue(socket, out FieldVisualSocketBinding? binding))
        {
            transform = default;
            return false;
        }
        if (posed.Count != Model.Bones.Count)
        {
            throw new InvalidDataException("A visual socket requires the complete posed visual hierarchy.");
        }
        transform = Matrix4x4.CreateTranslation(binding.OffsetX, binding.OffsetY, binding.OffsetZ) * posed[binding.VisualNode];
        return true;
    }

    public EditableModel ModelAtPhase(int nativeSlot, int nativeFrameCount, FieldVisualPhase phase)
    {
        if (!HasMorphTargets)
        {
            return Model;
        }
        if (clips.GetValueOrDefault(nativeSlot) is not int clip)
        {
            return ModelExchange.WithMorphPose(Model, null, 0);
        }
        if (phase.Fraction == 1)
        {
            phase = new(phase.NextFrame, phase.NextFrame, 0);
        }
        (float time, float? seamTime) = ClipTimes(Model.Animations[clip], phase, nativeFrameCount);
        return ModelExchange.WithMorphPose(Model, clip, time, seamTime, phase.Fraction);
    }

    private static (float Time, float? SeamTime) ClipTimes(EditableAnimation clip, FieldVisualPhase phase, int frameCount)
    {
        float secondsPerFrame = frameCount > 1 ? clip.Duration / (frameCount - 1) : 0;
        if (phase.NextFrame < phase.Frame && phase.Fraction > 0)
        {
            return (phase.Frame * secondsPerFrame, phase.NextFrame * secondsPerFrame);
        }
        return (float.Lerp(phase.Frame, phase.NextFrame, phase.Fraction) * secondsPerFrame, null);
    }

    private static void SampleClip(EditableAnimation clip, FieldVisualPhase phase, int frameCount, EditableBone[] locals, bool[] keyedRotation)
    {
        (float time, float? seamTime) = ClipTimes(clip, phase, frameCount);
        foreach (EditableAnimationChannel channel in clip.Channels)
        {
            Vector4 value = ModelExchange.Sample(channel, time);
            if (seamTime is float endpoint && channel.Interpolation != "STEP")
            {
                Vector4 next = ModelExchange.Sample(channel, endpoint);
                if (channel.Path == "rotation")
                {
                    Quaternion q = Quaternion.Slerp(ToQuaternion(value), ToQuaternion(next), phase.Fraction);
                    value = new(q.X, q.Y, q.Z, q.W);
                }
                else
                {
                    value = Vector4.Lerp(value, next, phase.Fraction);
                }
            }
            EditableBone bone = locals[channel.Bone];
            switch (channel.Path)
            {
                case "rotation":
                    locals[channel.Bone] = bone with { Rotation = ToQuaternion(value) };
                    keyedRotation[channel.Bone] = true;
                    break;
                case "translation":
                    locals[channel.Bone] = bone with { Translation = new(value.X, value.Y, value.Z) };
                    break;
                case "scale":
                    locals[channel.Bone] = bone with { Scale = new(value.X, value.Y, value.Z) };
                    break;
                default:
                    throw new InvalidDataException($"Unsupported visual animation channel '{channel.Path}'.");
            }
        }
    }

    public static Matrix4x4 TransferRotation(Matrix4x4 targetRestRotation, Matrix4x4 sourceRestRotation, Matrix4x4 sourceCurrentRotation, Matrix4x4 targetParentCurrentRotation, Matrix4x4 calibratedAxes, Matrix4x4 inverseCalibratedAxes)
    {
        Matrix4x4 desiredGlobal = targetRestRotation * calibratedAxes * Matrix4x4.Transpose(sourceRestRotation) * sourceCurrentRotation * inverseCalibratedAxes;
        return desiredGlobal * Matrix4x4.Transpose(targetParentCurrentRotation);
    }

    private static Matrix4x4 NativeRotation(Quaternion rotation) => ModelExchange.ToNativeTransform(Matrix4x4.CreateFromQuaternion(rotation));

    private static Matrix4x4 Rotation(Matrix4x4 transform)
    {
        if (!Matrix4x4.Decompose(transform, out _, out Quaternion rotation, out _))
        {
            throw new InvalidDataException("A mapped native joint has no decomposable rotational basis.");
        }
        return Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(rotation));
    }

    private static Quaternion ToQuaternion(Vector4 value) => Quaternion.Normalize(new(value.X, value.Y, value.Z, value.W));

    private static EditableModel AttachRigidMeshes(EditableModel visual)
    {
        if (visual.Meshes.All(mesh => mesh.Skinned || mesh.Node >= 0))
        {
            return visual;
        }
        List<EditableBone> nodes = [.. visual.Bones];
        EditableMesh[] meshes = visual.Meshes.ToArray();
        for (int index = 0; index < meshes.Length; index++)
        {
            EditableMesh mesh = meshes[index];
            if (mesh.Skinned || mesh.Node >= 0)
            {
                continue;
            }
            if (!Matrix4x4.Decompose(mesh.Transform, out Vector3 scale, out Quaternion rotation, out Vector3 translation))
            {
                throw new InvalidDataException($"Rigid mesh '{mesh.Name}' has no usable node transform.");
            }
            meshes[index] = mesh with { Node = nodes.Count };
            nodes.Add(new(mesh.Name, -1, translation, rotation, scale, false));
        }
        return visual with { Bones = nodes, Meshes = meshes };
    }
}
