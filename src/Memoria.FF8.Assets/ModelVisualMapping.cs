namespace Memoria.FF8.Assets;

public sealed record ModelVisualJointMap(int NativeBone, string VisualKey);
public sealed record ModelVisualSlotMap(int NativeSlot, string? ClipKey, string Bank = "embedded");
public sealed record ModelVisualSocketMap(string Socket, string VisualKey)
{
    public float OffsetX { get; init; }
    public float OffsetY { get; init; }
    public float OffsetZ { get; init; }
}

/// <summary>Portable model binding. A null clip key explicitly selects the visual rest pose for that slot.</summary>
public sealed record ModelVisualMapping(IReadOnlyList<ModelVisualJointMap> Joints, IReadOnlyList<ModelVisualSlotMap> Slots, bool Static = false)
{
    public IReadOnlyList<ModelVisualSocketMap> Sockets { get; init; } = [];
    public float Scale { get; init; } = 1;
    public float OffsetX { get; init; }
    public float OffsetY { get; init; }
    public float OffsetZ { get; init; }
    public float AxisX { get; init; }
    public float AxisY { get; init; }
    public float AxisZ { get; init; }
    public float AxisW { get; init; } = 1;

    public FieldVisualBinding Resolve(EditableModel visual, int? nativeBones = null, int? nativeSlots = null, string bank = "embedded")
    {
        if (Joints is null || Slots is null || Sockets is null || Joints.Count > 4096 || Slots.Count > 65536 || Sockets.Count > 4096 || !ModelImportTarget.IsBank(bank))
        {
            throw new InvalidDataException("A visual model binding has invalid joint, slot or bank metadata.");
        }
        IReadOnlyList<string?> nodes = ModelAssetExchange.VisualNodeKeys(visual);
        IReadOnlyList<string?> clips = ModelAssetExchange.VisualClipKeys(visual);
        var nodeIndices = nodes.Index().Where(pair => pair.Item is not null).ToDictionary(pair => pair.Item!, pair => pair.Index, StringComparer.Ordinal);
        var clipIndices = clips.Index().Where(pair => pair.Item is not null).ToDictionary(pair => pair.Item!, pair => pair.Index, StringComparer.Ordinal);
        List<FieldVisualJointBinding> joints = [];
        foreach (ModelVisualJointMap joint in Joints)
        {
            if (joint is null || string.IsNullOrEmpty(joint.VisualKey) || !nodeIndices.TryGetValue(joint.VisualKey, out int index))
            {
                throw new InvalidDataException($"Missing or ambiguous visual node '{joint?.VisualKey}'.");
            }
            joints.Add(new(joint.NativeBone, index));
        }
        List<FieldVisualSlotBinding> slots = [];
        HashSet<(string, int)> targets = [];
        foreach (ModelVisualSlotMap slot in Slots)
        {
            if (slot is null || !ModelImportTarget.IsBank(slot.Bank) || slot.NativeSlot is < 0 or > 65535 || !targets.Add((slot.Bank.ToLowerInvariant(), slot.NativeSlot)))
            {
                throw new InvalidDataException("A visual clip mapping contains an invalid or duplicate native bank and slot.");
            }
            int? index = null;
            if (slot.ClipKey is not null)
            {
                index = clipIndices.TryGetValue(slot.ClipKey, out int found) ? found : throw new InvalidDataException($"Missing or ambiguous visual clip '{slot.ClipKey}'.");
            }
            if (slot.Bank.Equals(bank, StringComparison.OrdinalIgnoreCase))
            {
                slots.Add(new(slot.NativeSlot, index));
            }
        }
        List<FieldVisualSocketBinding> sockets = [];
        foreach (ModelVisualSocketMap socket in Sockets)
        {
            if (socket is null || string.IsNullOrEmpty(socket.VisualKey) || !nodeIndices.TryGetValue(socket.VisualKey, out int index))
            {
                throw new InvalidDataException($"Missing or ambiguous visual socket node '{socket?.VisualKey}'.");
            }
            sockets.Add(new(socket.Socket, index) { OffsetX = socket.OffsetX, OffsetY = socket.OffsetY, OffsetZ = socket.OffsetZ });
        }
        FieldVisualBinding binding = new(joints, slots, Static) { Sockets = sockets, Scale = Scale, OffsetX = OffsetX, OffsetY = OffsetY, OffsetZ = OffsetZ, AxisX = AxisX, AxisY = AxisY, AxisZ = AxisZ, AxisW = AxisW };
        binding.Validate(visual, nativeBones, nativeSlots);
        return binding;
    }
}
