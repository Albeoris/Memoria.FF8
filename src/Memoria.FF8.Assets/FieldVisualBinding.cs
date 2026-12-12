namespace Memoria.FF8.Assets;

public sealed record FieldVisualJointBinding(int NativeBone, int VisualNode);

public sealed record FieldVisualSocketBinding(string Socket, int VisualNode)
{
    public float OffsetX { get; init; }
    public float OffsetY { get; init; }
    public float OffsetZ { get; init; }
}

/// <summary>A null visual clip selects the visual rest pose for this native slot.</summary>
public sealed record FieldVisualSlotBinding(int NativeSlot, int? VisualClip);

/// <summary>Resolved indices belong to the selected native actor and the packaged visual model.</summary>
public sealed record FieldVisualBinding(IReadOnlyList<FieldVisualJointBinding> Joints, IReadOnlyList<FieldVisualSlotBinding> Slots, bool Static = false)
{
    public IReadOnlyList<FieldVisualSocketBinding> Sockets { get; init; } = [];
    public float Scale { get; init; } = 1;
    public float OffsetX { get; init; }
    public float OffsetY { get; init; }
    public float OffsetZ { get; init; }
    public float AxisX { get; init; }
    public float AxisY { get; init; }
    public float AxisZ { get; init; }
    public float AxisW { get; init; } = 1;

    public void Validate(EditableModel visual, int? nativeBones = null, int? nativeSlots = null)
    {
        ArgumentNullException.ThrowIfNull(visual);
        float axisLength = AxisX * AxisX + AxisY * AxisY + AxisZ * AxisZ + AxisW * AxisW;
        if (!float.IsFinite(Scale) || Scale <= 0 || !float.IsFinite(OffsetX) || !float.IsFinite(OffsetY) || !float.IsFinite(OffsetZ) || !float.IsFinite(axisLength) || MathF.Abs(axisLength - 1) > 0.001f)
        {
            throw new InvalidDataException("A visual model requires a finite positive scale, finite offset and a unit axis calibration quaternion.");
        }
        if (Joints is null || Slots is null || Sockets is null || Static && Joints.Count != 0)
        {
            throw new InvalidDataException("Provide joint and slot mappings. A static fallback cannot also select native joint motion.");
        }
        HashSet<int> sources = [];
        HashSet<int> targets = [];
        foreach (FieldVisualJointBinding joint in Joints)
        {
            if (joint is null || joint.NativeBone < 0 || joint.NativeBone >= nativeBones || (uint)joint.VisualNode >= visual.Bones.Count || !sources.Add(joint.NativeBone) || !targets.Add(joint.VisualNode))
            {
                throw new InvalidDataException("A visual joint mapping has a missing or duplicate source or destination.");
            }
        }
        HashSet<int> slots = [];
        HashSet<string> socketNames = new(StringComparer.Ordinal);
        foreach (FieldVisualSocketBinding socket in Sockets)
        {
            if (socket is null || string.IsNullOrWhiteSpace(socket.Socket) || !socketNames.Add(socket.Socket) || (uint)socket.VisualNode >= visual.Bones.Count || !float.IsFinite(socket.OffsetX) || !float.IsFinite(socket.OffsetY) || !float.IsFinite(socket.OffsetZ))
            {
                throw new InvalidDataException("A visual socket requires a unique name, a target node and a finite node-local offset.");
            }
        }
        foreach (FieldVisualSlotBinding slot in Slots)
        {
            if (slot is null || slot.NativeSlot < 0 || slot.NativeSlot >= nativeSlots || slot.VisualClip is int clip && (uint)clip >= visual.Animations.Count || !slots.Add(slot.NativeSlot))
            {
                throw new InvalidDataException("A visual action has a missing gameplay slot, missing authored clip or duplicate slot binding.");
            }
        }
        if (!Static && Joints.Count == 0 && nativeSlots is int count && slots.Count != count)
        {
            int missing = Enumerable.Range(0, count).First(slot => !slots.Contains(slot));
            throw new InvalidDataException($"Native slot {missing} needs an authored clip, an explicit rest pose or a native joint mapping.");
        }
    }
}

public readonly record struct FieldVisualPhase(int Frame, int NextFrame, float Fraction)
{
    public static FieldVisualPhase Select(int frameCount, float frame, FieldAnimationBlend? blend = null)
    {
        int first = blend?.FirstFrame ?? 0;
        int end = blend?.TerminalFrame ?? frameCount;
        if (first < 0 || end <= first || end > frameCount)
        {
            throw new ArgumentOutOfRangeException(nameof(blend), "Animation sampling requires a nonempty frame range inside the selected slot.");
        }
        float phase = frame;
        if (blend is { } sample)
        {
            if (!float.IsFinite(sample.PreviousFrame) || !float.IsFinite(sample.CurrentFrame) || !float.IsFinite(sample.Fraction) || sample.Fraction is < 0 or > 1)
            {
                throw new ArgumentOutOfRangeException(nameof(blend));
            }
            phase = sample.Fraction == 0 ? sample.PreviousFrame : sample.Fraction == 1 ? sample.CurrentFrame : float.Lerp(sample.PreviousFrame, sample.CurrentFrame, sample.Fraction);
        }
        if (!float.IsFinite(phase))
        {
            throw new ArgumentOutOfRangeException(nameof(frame));
        }
        bool loop = blend?.Loop == true;
        if (loop)
        {
            int length = end - first;
            phase = first + ((phase - first) % length + length) % length;
        }
        else
        {
            phase = Math.Clamp(phase, first, end - 1);
        }
        int index = (int)MathF.Floor(phase);
        int next = index + 1 < end ? index + 1 : loop ? first : index;
        return new(index, next, phase - index);
    }
}
