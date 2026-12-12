using System.Numerics;
using Memoria.FF8.Assets;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

internal sealed record ModelVisualOption(string Key, string Name);

internal sealed class ModelVisualEditor
{
    internal string Target { get; }
    internal EditableModel Native { get; }
    internal EditableModel Visual { get; }
    internal ModelVisualMapping Mapping { get; private set; }
    internal string? Error { get; private set; }
    internal int Revision { get; private set; }
    internal int PreviewRevision { get; private set; }
    internal bool Expanded { get; private set; }
    internal bool PackageAsset { get; private set; }
    internal bool CompareOriginal { get; private set; }
    internal void TogglePackageAsset()
    {
        PackageAsset = !PackageAsset;
        Revision++;
    }

    internal void ToggleComparison()
    {
        CompareOriginal = !CompareOriginal;
        PreviewRevision++;
        Revision++;
    }
    internal bool EditingActions { get; private set; } = true;
    internal bool EditingSocket { get; private set; }
    internal bool PickingBones => Expanded && !EditingActions && !CompareOriginal;
    internal EditableModel PickModel => Selected.HasValue || EditingSocket ? Visual : Native;
    private readonly Dictionary<EditableModel, (Vector3[] Points, ModelPreviewBounds Bounds)> pickGeometry = new(ReferenceEqualityComparer.Instance);
    internal int? Selected { get; private set; }
    internal IReadOnlyList<ModelVisualOption> Nodes { get; }
    internal IReadOnlyList<ModelVisualOption> Clips { get; }
    internal IReadOnlyList<int> NativeJoints { get; }
    internal Func<IReadOnlyList<string>>? DiscoverBanks { get; set; }
    internal Func<string, EditableModel>? ReadBank { get; set; }
    internal IReadOnlyList<string>? Banks { get; private set; }
    internal string Bank { get; private set; } = "embedded";
    internal EditableModel ActionSource { get; private set; }
    internal IReadOnlyDictionary<int, string> ActionNames { get; set; } = new Dictionary<int, string>();
    internal string ActionLabel(int slot) => Bank == "embedded" && ActionNames.TryGetValue(slot, out string? name) ? $"{name} · {ActionSource.Animations[slot].Name}" : ActionSource.Animations[slot].Name;

    internal void OpenBanks()
    {
        try
        {
            Banks = DiscoverBanks?.Invoke();
        }
        catch (Exception exception) when (exception is IOException or NotSupportedException or InvalidDataException)
        {
            Error = exception.Message;
        }
        Revision++;
    }

    internal void ChooseBank(string bank)
    {
        if (bank != Bank)
        {
            try
            {
                ActionSource = bank == "embedded" ? Native : ReadBank!(bank);
                Bank = bank;
                Selected = null;
                EditingActions = true;
                EditingSocket = false;
                Validate();
                PreviewRevision++;
            }
            catch (Exception exception) when (exception is IOException or NotSupportedException or InvalidDataException)
            {
                Error = exception.Message;
            }
        }
        else
        {
            Validate();
        }
        Banks = null;
        Revision++;
    }

    internal ModelVisualEditor(string target, EditableModel native, EditableModel visual, ModelVisualMapping mapping)
    {
        Target = target;
        Native = native;
        ActionSource = native;
        Visual = visual;
        Mapping = mapping;
        NativeJoints = ModelExchange.NativeJointOrder(native);
        Nodes = ModelAssetExchange.VisualNodeKeys(visual).Index().Where(pair => pair.Item is not null).Select(pair => new ModelVisualOption(pair.Item!, visual.Bones[pair.Index].Name)).ToArray();
        Clips = ModelAssetExchange.VisualClipKeys(visual).Index().Where(pair => pair.Item is not null).Select(pair => new ModelVisualOption(pair.Item!, visual.Animations[pair.Index].Name)).ToArray();
        Validate();
        Expanded = Error is not null;
    }

    private void Validate()
    {
        try
        {
            _ = Mapping.Resolve(Visual, NativeJoints.Count, ActionSource.Animations.Count, Bank);
            if (Bank != "embedded")
            {
                _ = Mapping.Resolve(Visual, NativeJoints.Count, Native.Animations.Count);
            }
            Error = null;
        }
        catch (Exception exception) when (exception is InvalidDataException or NotSupportedException or ArgumentException or InvalidOperationException)
        {
            Error = exception.Message;
        }
    }

    private void Update(ModelVisualMapping mapping)
    {
        Mapping = mapping;
        PreviewRevision++;
        Validate();
        Revision++;
    }

    internal void ToggleExpanded()
    {
        Expanded = !Expanded;
        Selected = null;
        Revision++;
    }

    internal void SelectTab(bool actions)
    {
        EditingActions = actions;
        EditingSocket = false;
        Selected = null;
        Revision++;
    }

    internal void Select(int? index)
    {
        Selected = index;
        Revision++;
    }

    internal void SelectSocket()
    {
        EditingSocket = true;
        EditingActions = false;
        Selected = null;
        Revision++;
    }

    internal void SetWeaponSocket(string? node)
    {
        List<ModelVisualSocketMap> sockets = Mapping.Sockets.Where(socket => socket.Socket != "weapon").ToList();
        if (node is not null)
        {
            sockets.Add(Mapping.Sockets.FirstOrDefault(socket => socket.Socket == "weapon" && socket.VisualKey == node) ?? new("weapon", node));
        }
        Update(Mapping with { Sockets = sockets });
        EditingSocket = false;
    }

    internal void ShiftSocket(int axis, float distance)
    {
        ModelVisualSocketMap[] sockets = Mapping.Sockets.Select(socket => socket.Socket != "weapon" ? socket : axis switch
        {
            0 => socket with { OffsetX = socket.OffsetX + distance },
            1 => socket with { OffsetY = socket.OffsetY + distance },
            _ => socket with { OffsetZ = socket.OffsetZ + distance }
        }).ToArray();
        Update(Mapping with { Sockets = sockets });
    }

    internal (Vector3[] Points, ModelPreviewBounds Bounds) PickGeometry()
    {
        EditableModel model = PickModel;
        if (!pickGeometry.TryGetValue(model, out var geometry))
        {
            Matrix4x4[] globals = ModelExchange.SampleTransforms(model, -1, 0);
            geometry = (globals.Select(matrix => ModelExchange.ToAuthoringSpace(matrix.Translation, model.Kind)).ToArray(), ModelPreviewRenderer.Measure(ModelExchange.ToAuthoringSpace(model, ModelExchange.Pose(model, -1, 0)).SelectMany(mesh => mesh)));
            pickGeometry.Add(model, geometry);
        }
        return geometry;
    }

    internal IReadOnlyList<Vector2> ProjectJoints(UiRect bounds, ModelPreviewCamera camera)
    {
        var (points, framing) = PickGeometry();
        Vector3 center = (framing.Minimum + framing.Maximum) * 0.5f;
        float size = Math.Min(bounds.Width, bounds.Height);
        float scale = size * 0.43f * camera.Zoom / (Vector3.Distance(framing.Minimum, framing.Maximum) * 0.5f);
        Vector2 origin = new Vector2(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2) + camera.Pan * size;
        return points.Select(point =>
        {
            Vector3 p = Vector3.Transform(point - center, camera.Orientation);
            return origin + new Vector2(p.X, -p.Y) * scale;
        }).ToArray();
    }

    internal bool PickJoint(Vector2 point, UiRect bounds, ModelPreviewCamera camera)
    {
        IReadOnlyList<Vector2> positions = ProjectJoints(bounds, camera);
        bool target = Selected.HasValue || EditingSocket;
        IReadOnlyList<string?>? keys = target ? ModelAssetExchange.VisualNodeKeys(Visual) : null;
        int closest = -1;
        float nearest = 100;
        for (int i = 0; i < positions.Count; i++)
        {
            if (target ? keys![i] is null : !Native.Bones[i].IsJoint)
            {
                continue;
            }
            float distance = Vector2.DistanceSquared(point, positions[i]);
            if (distance < nearest)
            {
                closest = i;
                nearest = distance;
            }
        }
        if (closest < 0)
        {
            return false;
        }
        if (EditingSocket)
        {
            SetWeaponSocket(keys![closest]);
        }
        else if (Selected is int bone)
        {
            SetJoint(bone, keys![closest]);
        }
        else
        {
            Select(NativeJoints.Index().First(pair => pair.Item == closest).Index);
        }
        return true;
    }

    internal void SetJoint(int nativeBone, string? node)
    {
        List<ModelVisualJointMap> joints = Mapping.Joints.Where(map => map.NativeBone != nativeBone).ToList();
        if (node is not null)
        {
            joints.Add(new(nativeBone, node));
        }
        Update(Mapping with { Joints = joints.OrderBy(map => map.NativeBone).ToArray(), Static = Mapping.Static && node is null });
        Selected = null;
    }

    internal void SetSlot(int nativeSlot, bool useNative, string? clip)
    {
        List<ModelVisualSlotMap> slots = Mapping.Slots.Where(map => map.Bank != Bank || map.NativeSlot != nativeSlot).ToList();
        if (!useNative)
        {
            slots.Add(new(nativeSlot, clip, Bank));
        }
        Update(Mapping with { Slots = slots.OrderBy(map => map.Bank, StringComparer.Ordinal).ThenBy(map => map.NativeSlot).ToArray() });
        Selected = null;
    }

    internal void ToggleRest() => Update(Mapping with { Static = !Mapping.Static });

    internal bool ShowAlignment { get; private set; }

    internal void ToggleAlignment()
    {
        ShowAlignment = !ShowAlignment;
        Revision++;
    }

    internal void Move(int axis, float distance)
    {
        Update(axis switch
        {
            0 => Mapping with { OffsetX = Mapping.OffsetX + distance },
            1 => Mapping with { OffsetY = Mapping.OffsetY + distance },
            _ => Mapping with { OffsetZ = Mapping.OffsetZ + distance }
        });
    }

    internal void Turn(int axis)
    {
        Quaternion current = new(Mapping.AxisX, Mapping.AxisY, Mapping.AxisZ, Mapping.AxisW);
        Vector3 direction = axis == 0 ? Vector3.UnitX : axis == 1 ? Vector3.UnitY : Vector3.UnitZ;
        Quaternion next = Quaternion.Normalize(Quaternion.Concatenate(current, Quaternion.CreateFromAxisAngle(direction, MathF.PI / 2)));
        Update(Mapping with { AxisX = next.X, AxisY = next.Y, AxisZ = next.Z, AxisW = next.W });
    }

    internal void Resize(float factor) => Update(Mapping with { Scale = Math.Clamp(Mapping.Scale * factor, 0.00001f, 100000f) });
}
