using System.Runtime.CompilerServices;
using System.Numerics;
using System.Text.Json;

namespace Memoria.FF8.Assets;

public sealed record SingleVisualTarget(string? ModelId, bool HasUnmappedActions, bool HasMorphTargets)
{
    public bool HasVisualBinding { get; init; }
}

public static partial class ModelAssetExchange
{
    private sealed record VisualKeys(IReadOnlyList<string?> Nodes, IReadOnlyList<string?> Clips);
    private static readonly ConditionalWeakTable<EditableModel, VisualKeys> VisualIdentities = new();

    public static SingleVisualTarget? InspectSingleVisualTarget(byte[] bytes)
    {
        using JsonDocument document = ModelExchange.ReadGlbJson(bytes);
        JsonElement root = document.RootElement;
        if (!root.TryGetProperty("nodes", out _) || !root.TryGetProperty("meshes", out JsonElement meshes) || meshes.GetArrayLength() == 0)
        {
            return null;
        }
        bool morphs = meshes.EnumerateArray().Any(mesh => mesh.GetProperty("primitives").EnumerateArray().Any(primitive => primitive.TryGetProperty("targets", out _)));
        if (ModelExchange.ReadLinkedManifest(root) is not string metadata)
        {
            ModelImportTarget? destination = ModelExchange.ReadModelDestination(root);
            bool authored = destination?.Mode == "geometry" && root.TryGetProperty("animations", out JsonElement animations) && animations.GetArrayLength() > 0;
            return destination?.Mode == "clip" ? null : new(destination?.ModelId, authored, morphs) { HasVisualBinding = destination?.VisualMapping is not null };
        }
        Manifest manifest = ReadManifest(metadata);
        if (manifest.Objects.Length != 1)
        {
            return null;
        }
        bool free = root.TryGetProperty("animations", out JsonElement actions) && actions.EnumerateArray().Any(action => !action.TryGetProperty("name", out JsonElement name) || !manifest.Clips.Any(clip => name.GetString()?.Contains(clip.AnimationToken, StringComparison.Ordinal) == true));
        return new(manifest.Objects[0].Target, free, morphs);
    }

    public static EditableModel ImportVisual(byte[] bytes, string kind)
    {
        return ImportVisual(bytes, kind, out _);
    }

    public static EditableModel ImportVisual(byte[] bytes, string kind, out IReadOnlyList<string> warnings)
    {
        if (kind is not ("field" or "battle" or "stage" or "world"))
        {
            throw new InvalidDataException("Unknown visual model target kind.");
        }
        ModelExchangeImportResult result = ModelExchange.ImportGlbBuffer(bytes, kind);
        warnings = result.Warnings;
        EditableModel visual = result.Model;
        if (visual.Meshes.Count == 0 || visual.Kind != kind)
        {
            throw new InvalidDataException("Select a single visual model with triangle geometry for the target kind. Linked assemblies use their recorded destinations.");
        }
        if (visual.ExchangeManifest is string metadata)
        {
            Manifest manifest = ReadManifest(metadata);
            if (manifest.Objects.Length != 1 || manifest.Objects[0].Kind != kind)
            {
                throw new InvalidDataException("A linked visual import needs one object of the selected target kind.");
            }
            ObjectInfo owner = manifest.Objects[0];
            EditableBone[] bones = visual.Bones.ToArray();
            RestoreFieldNativeIds(bones, manifest.Objects);
            visual = visual with { Name = owner.Name, Bones = bones, ExchangeManifest = null, NativeMetadata = default, NativeFramesPerSecond = owner.NativeFramesPerSecond };
            var hints = new List<ModelVisualSlotMap>();
            foreach (ClipInfo clip in manifest.Clips)
            {
                string prefix = owner.Target + "/clips/";
                string[] address = clip.Target.StartsWith(prefix, StringComparison.Ordinal) ? clip.Target[prefix.Length..].Split('/') : [];
                if (address.Length != 2 || !ModelImportTarget.IsBank(address[0]) || !int.TryParse(address[1], out int slot) || slot < 0)
                {
                    continue;
                }
                int[] matches = visual.Animations.Index().Where(pair => pair.Item.Name.Contains(clip.AnimationToken, StringComparison.Ordinal)).Select(pair => pair.Index).Take(2).ToArray();
                if (matches.Length == 1 && VisualClipKey(visual, matches[0]) is string key)
                {
                    hints.Add(new(slot, key, address[0]));
                }
            }
            visual = visual with { VisualSlotHints = hints };
        }
        return visual;
    }

    public static IReadOnlyList<string?> VisualNodeKeys(EditableModel visual) => VisualIdentities.GetValue(visual, CreateVisualKeys).Nodes;
    public static IReadOnlyList<string?> VisualClipKeys(EditableModel visual) => VisualIdentities.GetValue(visual, CreateVisualKeys).Clips;
    public static string? VisualNodeKey(EditableModel visual, int node) => VisualNodeKeys(visual)[node];
    public static string? VisualClipKey(EditableModel visual, int clip) => VisualClipKeys(visual)[clip];

    public static ModelVisualMapping SuggestVisualMapping(EditableModel native, EditableModel visual)
    {
        if (visual.ImportTarget?.VisualMapping is { } saved)
        {
            return saved;
        }
        IReadOnlyList<string?> keys = VisualNodeKeys(visual);
        var candidates = Enumerable.Range(0, visual.Bones.Count).Where(index => keys[index] is not null && visual.Bones[index].IsJoint).ToArray();
        var authored = candidates.Where(node => visual.Bones[node].NativeIndex < 0).ToArray();
        var byNative = candidates.ToLookup(node => visual.Bones[node].NativeIndex);
        var byId = authored.Where(node => visual.Bones[node].StableId is not null).ToLookup(node => visual.Bones[node].StableId!, StringComparer.Ordinal);
        var byRole = authored.Where(node => visual.Bones[node].SemanticId is not null).ToLookup(node => visual.Bones[node].SemanticId!, StringComparer.Ordinal);
        var byName = authored.Where(node => visual.Bones[node].Name.Length != 0).ToLookup(node => visual.Bones[node].Name, StringComparer.Ordinal);
        var byConvention = authored.Where(node => visual.Bones[node].SemanticId is null && visual.Bones[node].Name.Length != 0).ToLookup(node => CanonicalHumanoidName(visual.Bones[node].Name), StringComparer.OrdinalIgnoreCase);
        List<(int NativeId, int Node, int Priority)> proposals = [];
        for (int index = 0; index < native.Bones.Count; index++)
        {
            EditableBone bone = native.Bones[index];
            if (!bone.IsJoint)
            {
                continue;
            }
            int id = bone.NativeIndex >= 0 ? bone.NativeIndex : index;
            IEnumerable<int>[] ranks = [byNative[id], byId[bone.StableId ?? ""], byRole[bone.SemanticId ?? bone.Name], byName[bone.Name], byConvention[bone.SemanticId ?? ""]];
            for (int rank = 0; rank < ranks.Length; rank++)
            {
                int[] found = ranks[rank].Take(2).ToArray();
                if (found.Length == 0)
                {
                    continue;
                }
                if (found.Length == 1)
                {
                    proposals.Add((id, found[0], rank));
                }
                break;
            }
        }
        List<ModelVisualJointMap> joints = [];
        foreach (var group in proposals.GroupBy(proposal => proposal.Node))
        {
            int rank = group.Min(item => item.Priority);
            var preferred = group.Where(item => item.Priority == rank).Take(2).ToArray();
            if (preferred.Length == 1)
            {
                joints.Add(new(preferred[0].NativeId, keys[group.Key]!));
            }
        }
        IReadOnlyList<string?> clipKeys = VisualClipKeys(visual);
        List<ModelVisualSlotMap> slots = [.. visual.VisualSlotHints];
        for (int index = 0; index < native.Animations.Count; index++)
        {
            if (slots.Any(item => item.NativeSlot == index && item.Bank == "embedded"))
            {
                continue;
            }
            EditableAnimation action = native.Animations[index];
            int[] found = Enumerable.Range(0, visual.Animations.Count).Where(clip => clipKeys[clip] is not null && (action.StableId is not null && action.StableId == visual.Animations[clip].StableId || action.Name.Length != 0 && visual.Animations[clip].Name == action.Name)).Take(2).ToArray();
            if (found.Length == 1)
            {
                slots.Add(new(index, clipKeys[found[0]]));
            }
        }
        float targetExtent = Extent(native, 0);
        float visualExtent = Extent(visual, -1);
        float scale = targetExtent / visualExtent;
        bool fixedTarget = native.Kind == "stage" || native.Kind == "world" && native.Bones.Count == 0;
        return new(joints, slots, joints.Count == 0 && (fixedTarget || !visual.Meshes.Any(mesh => mesh.Skinned))) { Scale = float.IsFinite(scale) && scale > 0 ? scale : 1 };
    }

    private static float Extent(EditableModel model, int clip)
    {
        Vector3 min = new(float.PositiveInfinity);
        Vector3 max = new(float.NegativeInfinity);
        foreach (Vector3[] mesh in ModelExchange.Pose(model, clip, 0))
        {
            foreach (Vector3 point in mesh)
            {
                min = Vector3.Min(min, point);
                max = Vector3.Max(max, point);
            }
        }
        Vector3 size = max - min;
        return Math.Max(0, Math.Max(size.X, Math.Max(size.Y, size.Z)));
    }

    private static string CanonicalHumanoidName(string name)
    {
        string value = new(name[(name.LastIndexOf(':') + 1)..].Where(char.IsAsciiLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        string side = "";
        if (value.StartsWith("left", StringComparison.Ordinal) || value.StartsWith("right", StringComparison.Ordinal))
        {
            side = value.StartsWith("left", StringComparison.Ordinal) ? "left" : "right";
            value = value[side.Length..];
        }
        else if (name.EndsWith(".L", StringComparison.OrdinalIgnoreCase) || name.EndsWith("_L", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".R", StringComparison.OrdinalIgnoreCase) || name.EndsWith("_R", StringComparison.OrdinalIgnoreCase))
        {
            side = value[^1] == 'l' ? "left" : "right";
            value = value[..^1];
        }
        return side + (value switch
        {
            "arm" => "upperarm",
            "forearm" => "lowerarm",
            "upleg" or "thigh" => "upperleg",
            "leg" or "shin" or "calf" => "lowerleg",
            _ => value
        });
    }

    private static VisualKeys CreateVisualKeys(EditableModel visual)
    {
        string?[] clips = visual.Animations.Select(clip => !string.IsNullOrWhiteSpace(clip.StableId) ? "id:" + clip.StableId : !string.IsNullOrWhiteSpace(clip.Name) ? "name:" + clip.Name : null).ToArray();
        return new(CreateNodeKeys(visual.Bones), UniqueKeys(clips));
    }

    internal static IReadOnlyList<string?> CreateNodeKeys(IReadOnlyList<EditableBone> bones)
    {
        string?[] paths = new string?[bones.Count];
        string Path(int index)
        {
            EditableBone bone = bones[index];
            return paths[index] ??= (bone.Parent < 0 ? "" : Path(bone.Parent)) + "/" + Uri.EscapeDataString(bone.Name);
        }
        string?[] nodes = bones.Select((bone, index) => bone.ExchangeCarrier ? null : !string.IsNullOrWhiteSpace(bone.StableId) ? "id:" + bone.StableId : !string.IsNullOrWhiteSpace(bone.SemanticId) ? "semantic:" + bone.SemanticId : !string.IsNullOrWhiteSpace(bone.Name) ? "path:" + Path(index) : null).ToArray();
        return UniqueKeys(nodes);
    }

    private static IReadOnlyList<string?> UniqueKeys(string?[] keys)
    {
        var duplicates = keys.Where(key => key is not null).GroupBy(key => key, StringComparer.Ordinal).Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
        return Array.AsReadOnly(keys.Select(key => duplicates.Contains(key) ? null : key).ToArray());
    }
}

public static partial class ModelExchange
{
    private static Dictionary<int, string> ReadHumanoidSemantics(JsonElement root, int nodeCount)
    {
        Dictionary<int, string> result = [];
        if (!root.TryGetProperty("extensions", out JsonElement extensions))
        {
            return result;
        }
        if (extensions.TryGetProperty("VRMC_vrm", out JsonElement avatar) && avatar.TryGetProperty("humanoid", out JsonElement humanoid) && humanoid.TryGetProperty("humanBones", out JsonElement bones))
        {
            foreach (JsonProperty property in bones.EnumerateObject())
            {
                Add(property.Name, property.Value.GetProperty("node").GetInt32());
            }
        }
        else if (extensions.TryGetProperty("VRM", out avatar) && avatar.TryGetProperty("humanoid", out humanoid) && humanoid.TryGetProperty("humanBones", out bones))
        {
            foreach (JsonElement bone in bones.EnumerateArray())
            {
                Add(bone.GetProperty("bone").GetString()!, bone.GetProperty("node").GetInt32());
            }
        }
        return result;

        void Add(string name, int node)
        {
            if ((uint)node >= nodeCount || string.IsNullOrWhiteSpace(name) || !result.TryAdd(node, name))
            {
                throw new InvalidDataException("An invalid or duplicate VRM humanoid node is referenced.");
            }
        }
    }
}
