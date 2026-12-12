using System.Numerics;
using System.Text.Json;

namespace Memoria.FF8.Assets;

public static partial class ModelExchange
{
    public static FieldSpringBoneAsset? ReadFieldSpringBoneAsset(ReadOnlySpan<byte> content, bool visualAuthoringBasis = false)
    {
        (byte[] json, _) = ReadGlbChunks(content, readBinary: false);
        try
        {
            using JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 128 });
            JsonElement root = document.RootElement;
            if (!root.TryGetProperty("extensions", out JsonElement extensions) || !extensions.TryGetProperty(VrmSpringBones.ExtensionName, out _))
            {
                return null;
            }
            JsonElement nodes = root.GetProperty("nodes");
            if (nodes.GetArrayLength() > 4096 || root.GetProperty("asset").GetProperty("version").GetString() != "2.0")
            {
                throw new InvalidDataException("Spring bones require glTF 2.0 with at most 4096 nodes.");
            }
            int[] parents = Enumerable.Repeat(-1, nodes.GetArrayLength()).ToArray();
            ModelImportTarget? destination = ReadImportTarget(root.GetProperty("asset"), null);
            string? manifest = ReadMetadataString(root.GetProperty("asset"), "memoria_ff8", null);
            bool authoringBasis = visualAuthoringBasis;
            for (int index = 0; index < parents.Length; index++)
            {
                JsonElement node = nodes[index];
                destination = ReadImportTarget(node, destination);
                manifest = ReadMetadataString(node, "memoria_ff8", manifest);
                authoringBasis |= node.TryGetProperty("extras", out JsonElement extras) && extras.ValueKind == JsonValueKind.Object && extras.TryGetProperty("memoria_basis", out JsonElement basis) && basis.GetInt32() == 2;
                if (node.TryGetProperty("children", out JsonElement children))
                {
                    foreach (JsonElement child in children.EnumerateArray())
                    {
                        int target = child.GetInt32();
                        if ((uint)target >= parents.Length || parents[target] >= 0 || target == index)
                        {
                            throw new InvalidDataException("Invalid or multiply parented spring bone node.");
                        }
                        parents[target] = index;
                    }
                }
            }
            EditableBone[] bones = new EditableBone[parents.Length];
            Dictionary<int, string> semantics = ReadHumanoidSemantics(root, parents.Length);
            for (int index = 0; index < bones.Length; index++)
            {
                JsonElement node = nodes[index];
                (Vector3 position, Quaternion rotation, Vector3 scale) = GlbReader.ReadNodeTransform(node);
                string name = node.TryGetProperty("name", out JsonElement nameValue) ? nameValue.GetString() ?? "" : "";
                bool hasExtras = node.TryGetProperty("extras", out JsonElement extras) && extras.ValueKind == JsonValueKind.Object;
                int native = hasExtras && extras.TryGetProperty("FF8_bone_index", out JsonElement id) ? id.GetInt32() : -1;
                bones[index] = new(name, parents[index], position, rotation, scale) { NativeIndex = native, RigId = hasExtras ? GlbReader.Property(node, "memoria_rig") : null, StableId = hasExtras ? GlbReader.Property(node, "memoria_joint") : null, SemanticId = (hasExtras ? GlbReader.Property(node, "memoria_semantic") : null) ?? semantics.GetValueOrDefault(index), ExchangeCarrier = GlbReader.IsExchangeCarrier(node) };
            }
            VrmSpringBones springs = VrmSpringBones.Read(root, parents)!;
            if (manifest is not null)
            {
                ModelAssetExchange.RestoreFieldNativeIds(bones, manifest);
            }
            EditableModel rig = new("Spring rig", "field", bones, [], [], [], default) { ExchangeManifest = manifest };
            Validate(rig);
            if (authoringBasis)
            {
                rig = ChangeAuthoringBasis(rig, importing: true);
            }
            bool hasModelContent = root.TryGetProperty("meshes", out JsonElement meshes) && meshes.GetArrayLength() != 0 || root.TryGetProperty("animations", out JsonElement animations) && animations.GetArrayLength() != 0;
            int? surfaceCenter = null;
            if (root.TryGetProperty("extras", out JsonElement extrasRoot) && extrasRoot.ValueKind == JsonValueKind.Object && extrasRoot.TryGetProperty("memoriaSpringSurfaceCenter", out JsonElement center))
            {
                if (!center.TryGetInt32(out int index) || (uint)index >= bones.Length)
                {
                    throw new InvalidDataException("A spring surface center must identify a glTF node.");
                }
                surfaceCenter = index;
            }
            return new(rig.Bones, springs, destination, authoringBasis, hasModelContent) { SurfaceCenter = surfaceCenter };
        }
        catch (Exception exception) when (IsGlbStructureException(exception))
        {
            throw new InvalidDataException("The GLB contains invalid spring bone structure.", exception);
        }
    }

    public static byte[] ExportFieldSpringBoneAsset(FieldSpringBoneAsset asset)
    {
        IReadOnlyList<EditableBone> nodes = asset.Nodes;
        if (asset.MemoriaAuthoringBasis)
        {
            nodes = ChangeAuthoringBasis(new("Spring rig", "field", nodes, [], [], [], default)).Bones;
        }
        var children = Enumerable.Range(0, nodes.Count).ToLookup(index => nodes[index].Parent);
        using MemoryStream json = new();
        using (Utf8JsonWriter writer = new(json))
        {
            writer.WriteStartObject();
            writer.WriteStartObject("asset");
            writer.WriteString("version", "2.0");
            writer.WriteEndObject();
            writer.WriteNumber("scene", 0);
            writer.WriteStartArray("scenes");
            writer.WriteStartObject();
            writer.WritePropertyName("nodes");
            JsonSerializer.Serialize(writer, children[-1].ToArray());
            writer.WriteEndObject();
            writer.WriteEndArray();
            writer.WriteStartArray("nodes");
            for (int index = 0; index < nodes.Count; index++)
            {
                EditableBone bone = nodes[index];
                var node = TransformNode(bone.Name, bone.Translation, bone.Rotation, bone.Scale);
                if (children.Contains(index))
                {
                    node["children"] = JsonSerializer.SerializeToNode(children[index].ToArray());
                }
                if (bone.NativeIndex >= 0 || bone.StableId is not null || bone.SemanticId is not null || bone.RigId is not null || bone.ExchangeCarrier || index == 0 && asset.MemoriaAuthoringBasis)
                {
                    var extras = new System.Text.Json.Nodes.JsonObject();
                    if (bone.NativeIndex >= 0)
                    {
                        extras["FF8_bone_index"] = bone.NativeIndex;
                    }
                    if (bone.StableId is not null)
                    {
                        extras["memoria_joint"] = bone.StableId;
                    }
                    if (bone.SemanticId is not null)
                    {
                        extras["memoria_semantic"] = bone.SemanticId;
                    }
                    if (bone.ExchangeCarrier)
                    {
                        extras["memoria_exchange_carrier"] = true;
                    }
                    if (bone.RigId is not null)
                    {
                        extras["memoria_rig"] = bone.RigId;
                    }
                    if (index == 0 && asset.MemoriaAuthoringBasis)
                    {
                        extras["memoria_basis"] = 2;
                    }
                    node["extras"] = extras;
                }
                node.WriteTo(writer);
            }
            writer.WriteEndArray();
            if (asset.SurfaceCenter is int center)
            {
                writer.WriteStartObject("extras");
                writer.WriteNumber("memoriaSpringSurfaceCenter", center);
                writer.WriteEndObject();
            }
            writer.WriteStartArray("extensionsUsed");
            writer.WriteStringValue(VrmSpringBones.ExtensionName);
            writer.WriteEndArray();
            writer.WriteStartObject("extensions");
            asset.Springs.Write(writer);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        int length = checked((int)json.Length);
        int aligned = (length + 3) & ~3;
        using MemoryStream output = new();
        using BinaryWriter container = new(output);
        container.Write(0x46546c67u);
        container.Write(2u);
        container.Write(20 + aligned);
        container.Write(aligned);
        container.Write(0x4e4f534au);
        json.WriteTo(output);
        for (int index = length; index < aligned; index++)
        {
            container.Write((byte)32);
        }
        return output.ToArray();
    }
}

public sealed record FieldSpringBoneAsset(IReadOnlyList<EditableBone> Nodes, VrmSpringBones Springs, ModelImportTarget? Destination, bool MemoriaAuthoringBasis, bool HasModelContent)
{
    public int? SurfaceCenter { get; init; }

    private int[] MatchVisualNodes(EditableModel visual)
    {
        IReadOnlyList<string?> sourceKeys = ModelAssetExchange.CreateNodeKeys(Nodes);
        var targetKeys = ModelAssetExchange.VisualNodeKeys(visual).Index().Where(pair => pair.Item is not null).ToDictionary(pair => pair.Item!, pair => pair.Index, StringComparer.Ordinal);
        var eligible = visual.Bones.Index().Where(pair => !pair.Item.ExchangeCarrier).ToArray();
        var names = eligible.ToLookup(pair => pair.Item.Name, pair => pair.Index, StringComparer.Ordinal);
        var ids = eligible.ToLookup(pair => pair.Item.NativeIndex, pair => pair.Index);
        return Nodes.Select((node, source) =>
        {
            if (sourceKeys[source] is string key && targetKeys.TryGetValue(key, out int index))
            {
                return index;
            }
            if (node.SemanticId is not null || node.StableId is not null || node.ExchangeCarrier)
            {
                return -1;
            }
            IEnumerable<int> matches = node.NativeIndex >= 0 ? ids[node.NativeIndex] : node.Name.Length != 0 ? names[node.Name] : [];
            return matches.Count() == 1 ? matches.First() : -1;
        }).ToArray();
    }

    internal (EditableModel Model, VrmSpringBones Springs, int? SurfaceCenter) ForVisualExport(EditableModel visual)
    {
        ModelExchange.Validate(new("Spring rig", "field", Nodes, [], [], [], default));
        int[] map = MatchVisualNodes(visual);
        List<EditableBone> nodes = [.. visual.Bones];
        int Resolve(int source, bool allowHelper = false)
        {
            if ((uint)source >= Nodes.Count)
            {
                throw new InvalidDataException("A spring reference points outside its source rig.");
            }
            if (map[source] >= 0)
            {
                return map[source];
            }
            EditableBone node = Nodes[source];
            if (!allowHelper || node.Parent < 0 || node.NativeIndex >= 0 || node.SemanticId is not null || node.StableId is not null)
            {
                throw new InvalidDataException($"Spring node '{node.Name}' cannot be identified on the selected visual model.");
            }
            int parent = Resolve(node.Parent, true);
            map[source] = nodes.Count;
            nodes.Add(node with { Parent = parent, IsJoint = false });
            return map[source];
        }
        Vector3 ToAuthoring(Vector3 value) => MemoriaAuthoringBasis ? value : value * new Vector3(1, -1, -1);
        VrmSpring[] chains = Springs.Springs.Select(spring => spring with
        {
            Center = spring.Center is int center ? Resolve(center) : null,
            Joints = spring.Joints.Select((joint, index) => joint with { Node = Resolve(joint.Node, index == spring.Joints.Count - 1), GravityDir = ToAuthoring(joint.GravityDir) }).ToArray()
        }).ToArray();
        VrmSpringCollider[] colliders = Springs.Colliders.Select(collider => collider with { Node = Resolve(collider.Node, true), Offset = ToAuthoring(collider.Offset), Tail = collider.Tail is Vector3 end ? ToAuthoring(end) : null }).ToArray();
        int? surfaceCenter = SurfaceCenter is int source ? Resolve(source) : null;
        return (visual with { Bones = nodes }, Springs with { Springs = chains, Colliders = colliders }, surfaceCenter);
    }

    public FieldModel Apply(FieldModel model)
    {
        IReadOnlyList<FieldSpringBoneJoint> joints = Bind(model, out int? surfaceCenter);
        FieldSpringSurface? surface = surfaceCenter is int center ? FieldSpringSurface.Create(model, joints, center) : null;
        return model with { SpringBones = joints, SpringSurface = surface };
    }

    public IReadOnlyList<FieldSpringBoneJoint> Bind(FieldModel model)
    {
        IReadOnlyList<FieldSpringBoneJoint> joints = Bind(model, out int? surfaceCenter);
        if (surfaceCenter is int center)
        {
            _ = FieldSpringSurface.Create(model, joints, model.Animations.Count == 0 ? null : center);
        }
        return joints;
    }

    private IReadOnlyList<FieldSpringBoneJoint> Bind(FieldModel model, out int? surfaceCenter)
    {
        IReadOnlyList<EditableBone>? edited = model.EditableOverride?.Bones;
        int[] parents = model.GetSpringBoneParents();
        IEnumerable<int> targets = Enumerable.Range(0, parents.Length);
        var names = targets.ToLookup(index => edited?[index].Name ?? $"bone_{index}", StringComparer.Ordinal);
        var native = targets.ToLookup(index => edited?[index].NativeIndex ?? index);
        var stable = targets.Where(index => edited?[index].StableId is not null).ToLookup(index => edited![index].StableId!, StringComparer.Ordinal);
        FieldVisualBinding? visual = model.VisualRig?.Binding;
        int[] map = model.VisualRig is { } visualRig ? MatchVisualNodes(visualRig.Model) : Nodes.Select(node =>
        {
            IEnumerable<int> matches = node.NativeIndex >= 0 ? native[node.NativeIndex] : node.StableId is not null ? stable[node.StableId] : names[node.Name];
            return matches.Count() == 1 ? matches.First() : -1;
        }).ToArray();
        List<FieldSpringBoneJoint> joints = [];
        HashSet<int> used = [];
        foreach (VrmSpring spring in Springs.Springs)
        {
            if (spring.Joints.Count < 2)
            {
                continue;
            }
            int? center = spring.Center is int centerNode ? RequireMapped(centerNode) : null;
            FieldSpringBoneCollider[] colliders = spring.ColliderGroups.SelectMany(group => Springs.ColliderGroups[group].Colliders).Distinct().Select(index => BindCollider(Springs.Colliders[index])).ToArray();
            for (int index = 0; index + 1 < spring.Joints.Count; index++)
            {
                VrmSpringJoint joint = spring.Joints[index];
                int bone = RequireMapped(joint.Node);
                int tailNode = spring.Joints[index + 1].Node;
                if (!used.Add(bone) || map[tailNode] >= 0 && !IsAncestor(bone, map[tailNode], parents))
                {
                    throw new InvalidDataException($"Spring joint {Nodes[joint.Node].Name} duplicates a field bone or changes its hierarchy.");
                }
                if (center is int centerBone && centerBone != bone && !IsAncestor(centerBone, bone, parents))
                {
                    throw new InvalidDataException($"Spring center for {Nodes[joint.Node].Name} is outside the field bone hierarchy.");
                }
                Vector3 tail = Relative(tailNode, joint.Node).Translation;
                float scale = visual?.Scale ?? 1;
                Vector3 gravity = joint.GravityDir;
                if (visual is not null && MemoriaAuthoringBasis)
                {
                    gravity *= new Vector3(1, -1, -1);
                }
                gravity = ModelExchange.ToNative(gravity) * (joint.GravityPower * scale);
                if (visual is not null)
                {
                    gravity = Vector3.Transform(gravity, Quaternion.Normalize(new(visual.AxisX, visual.AxisY, visual.AxisZ, visual.AxisW)));
                }
                joints.Add(new(bone, ModelExchange.ToNative(tail), joint.Stiffness * scale, joint.DragForce, gravity)
                {
                    Center = center,
                    HitRadius = joint.HitRadius * scale,
                    Colliders = colliders
                });
            }
        }
        _ = new FieldSpringBoneSimulation(parents, joints);
        surfaceCenter = SurfaceCenter is int surfaceNode ? RequireMapped(surfaceNode) : null;
        return Array.AsReadOnly(joints.ToArray());

        int RequireMapped(int node)
        {
            int target = map[node];
            if (target < 0)
            {
                throw new InvalidDataException($"Spring bone node '{Nodes[node].Name}' does not identify a unique field bone. Preserve its native index, memoria_joint ID or unique exported name.");
            }
            for (int ancestor = Nodes[node].Parent; ancestor >= 0; ancestor = Nodes[ancestor].Parent)
            {
                if (map[ancestor] >= 0)
                {
                    if (!IsAncestor(map[ancestor], target, parents))
                    {
                        throw new InvalidDataException($"Spring bone '{Nodes[node].Name}' changes the selected field rig hierarchy.");
                    }
                    break;
                }
            }
            return target;
        }

        FieldSpringBoneCollider BindCollider(VrmSpringCollider collider)
        {
            int anchor = collider.Node;
            while (anchor >= 0 && map[anchor] < 0 && Nodes[anchor].NativeIndex < 0 && Nodes[anchor].StableId is null && (visual is null || Nodes[anchor].SemanticId is null))
            {
                anchor = Nodes[anchor].Parent;
            }
            if (anchor < 0)
            {
                throw new InvalidDataException("A spring collider must attach to a field bone or its child node.");
            }
            int bone = RequireMapped(anchor);
            Matrix4x4 local = Relative(collider.Node, anchor);
            if (!Matrix4x4.Decompose(local, out Vector3 scale, out _, out _) || scale.X <= 0 || MathF.Abs(scale.X - scale.Y) > 0.0001f || MathF.Abs(scale.X - scale.Z) > 0.0001f)
            {
                throw new InvalidDataException("Spring colliders require uniformly scaled helper nodes.");
            }
            Vector3 Point(Vector3 value)
            {
                if (MemoriaAuthoringBasis)
                {
                    value *= new Vector3(1, -1, -1);
                }
                return ModelExchange.ToNative(Vector3.Transform(value, local));
            }
            return new(bone, Point(collider.Offset), collider.Radius * scale.X * (visual?.Scale ?? 1), collider.Tail is Vector3 tip ? Point(tip) : null);
        }
    }

    private Matrix4x4 Relative(int node, int ancestor)
    {
        Matrix4x4 result = Matrix4x4.Identity;
        while (node != ancestor)
        {
            if (node < 0)
            {
                throw new InvalidDataException("A spring segment must end at a descendant node.");
            }
            EditableBone bone = Nodes[node];
            result *= Matrix4x4.CreateScale(bone.Scale) * Matrix4x4.CreateFromQuaternion(bone.Rotation) * Matrix4x4.CreateTranslation(bone.Translation);
            node = bone.Parent;
        }
        return result;
    }

    private static bool IsAncestor(int ancestor, int node, IReadOnlyList<int> parents)
    {
        for (int parent = parents[node]; parent >= 0; parent = parents[parent])
        {
            if (parent == ancestor)
            {
                return true;
            }
        }
        return false;
    }
}
