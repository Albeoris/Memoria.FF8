using System.Numerics;
using System.Text.Json;

namespace Memoria.FF8.Assets;

public sealed record EditableMorphTarget(string Name, IReadOnlyList<Vector3>? Positions, IReadOnlyList<Vector3>? Normals);
public sealed record EditableMorphChannel(int Node, int WeightCount, float[] Times, float[] Values, string Interpolation = "LINEAR");

public static partial class ModelExchange
{
    /// <summary>Applies mesh-node weights in local space before skinning. The returned mesh is ready to pose.</summary>
    public static EditableModel WithMorphPose(EditableModel model, int? clip, float seconds, float? seamSeconds = null, float seamFraction = 0)
    {
        if (model.Meshes.All(mesh => mesh.MorphTargets.Count == 0))
        {
            return model;
        }
        IReadOnlyList<EditableMorphChannel> channels = clip is int index && (uint)index < model.Animations.Count ? model.Animations[index].MorphChannels : [];
        var samples = channels.ToDictionary(channel => channel.Node, channel =>
        {
            float[] values = SampleMorph(channel, seconds);
            if (seamSeconds is float next && (channel.Interpolation != "STEP" || seamFraction >= 1))
            {
                float[] end = SampleMorph(channel, next);
                for (int weight = 0; weight < values.Length; weight++)
                {
                    values[weight] = float.Lerp(values[weight], end[weight], seamFraction);
                }
            }
            return values;
        });
        return model with { Meshes = model.Meshes.Select(mesh =>
        {
            if (mesh.MorphTargets.Count == 0)
            {
                return mesh;
            }
            IReadOnlyList<float> weights = samples.TryGetValue(mesh.MorphNode, out float[]? sample) ? sample : mesh.MorphWeights;
            EditableMesh posed = mesh with { MorphTargets = [], MorphWeights = [], MorphNode = -1 };
            if (weights.All(weight => weight == 0))
            {
                return posed;
            }
            EditableVertex[] vertices = mesh.Vertices.ToArray();
            bool normalsChanged = false;
            for (int target = 0; target < weights.Count; target++)
            {
                float weight = weights[target];
                if (weight == 0)
                {
                    continue;
                }
                EditableMorphTarget shape = mesh.MorphTargets[target];
                normalsChanged |= shape.Normals is not null;
                for (int vertex = 0; vertex < vertices.Length; vertex++)
                {
                    EditableVertex basis = vertices[vertex];
                    vertices[vertex] = basis with { Position = basis.Position + (shape.Positions?[vertex] ?? Vector3.Zero) * weight, Normal = basis.Normal + (shape.Normals?[vertex] ?? Vector3.Zero) * weight };
                }
            }
            if (normalsChanged)
            {
                for (int vertex = 0; vertex < vertices.Length; vertex++)
                {
                    Vector3 normal = vertices[vertex].Normal;
                    vertices[vertex] = vertices[vertex] with { Normal = normal.LengthSquared() > 0 ? Vector3.Normalize(normal) : Vector3.Zero };
                }
            }
            return posed with { Vertices = vertices };
        }).ToArray() };
    }

    private static float[] SampleMorph(EditableMorphChannel channel, float seconds)
    {
        int next = Array.BinarySearch(channel.Times, seconds);
        next = Math.Clamp(next >= 0 ? next : ~next, 0, channel.Times.Length - 1);
        int previous = channel.Times[next] <= seconds ? next : Math.Max(0, next - 1);
        float duration = channel.Times[next] - channel.Times[previous];
        float t = duration == 0 ? 0 : (seconds - channel.Times[previous]) / duration;
        int count = channel.WeightCount;
        float[] result = new float[count];
        for (int index = 0; index < count; index++)
        {
            if (channel.Interpolation == "CUBICSPLINE")
            {
                float a = channel.Values[(3 * previous + 1) * count + index];
                float b = channel.Values[(3 * next + 1) * count + index];
                float outgoing = channel.Values[(3 * previous + 2) * count + index] * duration;
                float incoming = channel.Values[3 * next * count + index] * duration;
                result[index] = (2 * t - 3) * t * t * (a - b) + a + t * (1 - t) * (1 - t) * outgoing - t * t * (1 - t) * incoming;
            }
            else
            {
                float a = channel.Values[previous * count + index];
                result[index] = channel.Interpolation == "STEP" ? a : float.Lerp(a, channel.Values[next * count + index], t);
            }
        }
        return result;
    }

    private static void ValidateMorphs(EditableModel model)
    {
        Dictionary<int, int> sizes = [];
        foreach (EditableMesh mesh in model.Meshes)
        {
            int count = mesh.MorphTargets.Count;
            if (mesh.MorphWeights.Count != count || count > 256 || mesh.MorphWeights.Any(weight => !float.IsFinite(weight)))
            {
                throw new InvalidDataException("A mesh needs one finite default weight per morph target, up to 256.");
            }
            if (count == 0)
            {
                continue;
            }
            if ((uint)mesh.MorphNode >= model.Bones.Count || sizes.TryGetValue(mesh.MorphNode, out int size) && size != count)
            {
                throw new InvalidDataException("Morph primitives on a mesh node must agree on their target count.");
            }
            sizes[mesh.MorphNode] = count;
            foreach (EditableMorphTarget target in mesh.MorphTargets)
            {
                foreach (IReadOnlyList<Vector3>? deltas in new[] { target.Positions, target.Normals })
                {
                    if (deltas is not null && (deltas.Count != mesh.Vertices.Count || deltas.Any(value => !float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z))))
                    {
                        throw new InvalidDataException("Morph target deltas must be finite and match their base vertices.");
                    }
                }
            }
        }
        foreach (EditableAnimation clip in model.Animations)
        {
            HashSet<int> nodes = [];
            foreach (EditableMorphChannel channel in clip.MorphChannels)
            {
                if (!nodes.Add(channel.Node) || !sizes.TryGetValue(channel.Node, out int count) || count != channel.WeightCount || channel.Interpolation is not ("LINEAR" or "STEP" or "CUBICSPLINE") ||
                    channel.Times.Length == 0 || channel.Values.LongLength != (long)channel.Times.Length * count * (channel.Interpolation == "CUBICSPLINE" ? 3 : 1) || channel.Values.Any(value => !float.IsFinite(value)))
                {
                    throw new InvalidDataException("The morph weight track does not match its node, target count or interpolation.");
                }
                for (int key = 0; key < channel.Times.Length; key++)
                {
                    if (!float.IsFinite(channel.Times[key]) || channel.Times[key] < 0 || key > 0 && channel.Times[key] <= channel.Times[key - 1])
                    {
                        throw new InvalidDataException("Morph key times must be finite, nonnegative and strictly increasing.");
                    }
                }
            }
        }
    }

    private sealed partial class GlbReader
    {
        private long morphDeltaBytes;

        private EditableMesh ReadMorphTargets(EditableMesh geometry, JsonElement primitive, JsonElement mesh, JsonElement node, int nodeIndex)
        {
            if (!primitive.TryGetProperty("targets", out JsonElement targets))
            {
                return geometry;
            }
            int count = targets.GetArrayLength();
            if (count is < 1 or > 256)
            {
                throw new InvalidDataException("A glTF primitive supports 1 to 256 morph targets.");
            }
            float[] weights = node.TryGetProperty("weights", out JsonElement values) || mesh.TryGetProperty("weights", out values) ? values.EnumerateArray().Select(value => value.GetSingle()).ToArray() : new float[count];
            string[]? names = mesh.TryGetProperty("extras", out JsonElement extras) && extras.TryGetProperty("targetNames", out JsonElement labels) ? labels.EnumerateArray().Select(value => value.GetString() ?? "").ToArray() : null;
            if (names is not null && names.Length != count)
            {
                throw new InvalidDataException("The number of morph target names must match the targets.");
            }
            List<EditableMorphTarget> shapes = [];
            foreach (JsonElement target in targets.EnumerateArray())
            {
                if (target.TryGetProperty("TANGENT", out _))
                {
                    _warnings.Add("The renderer uses position and normal morphs. Tangent-space shading is unavailable.");
                }
                shapes.Add(new(names?[shapes.Count] ?? "", ReadDeltas(target, "POSITION"), ReadDeltas(target, "NORMAL")));
            }
            return geometry with { MorphNode = nodeIndex, MorphWeights = weights, MorphTargets = shapes };

            Vector3[]? ReadDeltas(JsonElement target, string attribute)
            {
                if (!target.TryGetProperty(attribute, out JsonElement reference))
                {
                    return null;
                }
                morphDeltaBytes += (long)geometry.Vertices.Count * 3 * sizeof(float);
                if (morphDeltaBytes > MaximumGlbBytes)
                {
                    throw new InvalidDataException("The selected morph target data exceeds 256 MiB.");
                }
                DecodedAccessor accessor = ReadAccessor(reference.GetInt32(), "VEC3", 5126);
                if (accessor.Values.Length != geometry.Vertices.Count * 3)
                {
                    throw new InvalidDataException("The morph target accessor must match its primitive's vertex count.");
                }
                return Enumerable.Range(0, geometry.Vertices.Count).Select(index => new Vector3(accessor.Values[3 * index], accessor.Values[3 * index + 1], accessor.Values[3 * index + 2])).ToArray();
            }
        }
    }
}
