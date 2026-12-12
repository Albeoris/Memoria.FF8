using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Albeoris.Games.FF8.Imaging;

namespace Memoria.FF8.Assets;

public static partial class ModelExchange
{
    public static byte[] ExportGlb(EditableModel model)
    {
        using MemoryStream binary = new();
        return EncodeGlb(model, binary, null, CancellationToken.None)!;
    }

    public static byte[] ExportVisualGlb(EditableModel visual, FieldSpringBoneAsset? springs)
    {
        ModelVisualMapping mapping = visual.ImportTarget?.VisualMapping ?? throw new InvalidDataException("A bound visual model is required for export.");
        _ = mapping.Resolve(visual);
        if (springs is null)
        {
            return ExportGlb(visual);
        }
        if (visual.Kind != "field")
        {
            throw new InvalidDataException("A bound field visual model is required to export its spring bones.");
        }
        (EditableModel model, VrmSpringBones bound, int? center) = springs.ForVisualExport(visual);
        _ = mapping.Resolve(model);
        using MemoryStream binary = new();
        return EncodeGlb(model, binary, null, CancellationToken.None, bound, center)!;
    }

    internal static void WriteGlb(EditableModel model, Stream binary, Stream output, CancellationToken cancellationToken)
    {
        EncodeGlb(model, binary, output, cancellationToken);
    }

    private static byte[]? EncodeGlb(EditableModel model, Stream binary, Stream? output, CancellationToken cancellationToken, VrmSpringBones? springs = null, int? surfaceCenter = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Validate(model);
        Dictionary<string, string> kinds = AuthoringKinds(model);
        model = ChangeAuthoringBasis(model, kinds: kinds);
        using BinaryWriter writer = new(binary, Encoding.UTF8, true);
        JsonArray views = [];
        JsonArray accessors = [];
        JsonArray nodes = [];
        JsonArray meshes = [];
        JsonArray skins = [];
        JsonArray materials = [];
        JsonArray images = [];
        JsonArray textures = [];
        JsonArray animations = [];
        int View(ReadOnlySpan<byte> data)
        {
            while (binary.Position % 4 != 0)
            {
                writer.Write((byte)0);
            }
            if (output is not null && binary.Position + data.Length > MaximumGlbBytes)
            {
                throw new InvalidDataException("The GLB exceeds 256 MiB. Export fewer objects or clips.");
            }
            int result = views.Count;
            views.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = checked((int)binary.Position), ["byteLength"] = data.Length });
            writer.Write(data);
            return result;
        }
        int Accessor(float[] values, int size, bool bounds = false)
        {
            int view = View(MemoryMarshal.AsBytes(values.AsSpan()));
            JsonObject accessor = new() { ["bufferView"] = view, ["componentType"] = 5126, ["count"] = values.Length / size, ["type"] = size == 1 ? "SCALAR" : size == 16 ? "MAT4" : $"VEC{size}" };
            if (bounds)
            {
                float[] minimum = values.AsSpan(0, size).ToArray();
                float[] maximum = minimum.ToArray();
                for (int offset = size; offset < values.Length; offset += size)
                {
                    for (int component = 0; component < size; component++)
                    {
                        float value = values[offset + component];
                        if (value < minimum[component])
                        {
                            minimum[component] = value;
                        }
                        if (value > maximum[component])
                        {
                            maximum[component] = value;
                        }
                    }
                }
                accessor["min"] = JsonSerializer.SerializeToNode(minimum);
                accessor["max"] = JsonSerializer.SerializeToNode(maximum);
            }
            int result = accessors.Count;
            accessors.Add(accessor);
            return result;
        }
        int IntegerAccessor(int[] values, int size, bool joints)
        {
            byte[] data = new byte[values.Length * (joints ? 2 : 4)];
            for (int index = 0; index < values.Length; index++)
            {
                if (joints)
                {
                    BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(index * 2), checked((ushort)values[index]));
                }
                else
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(index * 4), checked((uint)values[index]));
                }
            }
            int result = accessors.Count;
            accessors.Add(new JsonObject { ["bufferView"] = View(data), ["componentType"] = joints ? 5123 : 5125, ["count"] = values.Length / size, ["type"] = size == 1 ? "SCALAR" : $"VEC{size}" });
            return result;
        }
        for (int index = 0; index < model.Bones.Count; index++)
        {
            EditableBone bone = model.Bones[index];
            JsonObject node = TransformNode(bone.Name, bone.Translation, bone.Rotation, bone.Scale);
            node["extras"] = new JsonObject { ["FF8_bone_index"] = bone.NativeIndex, ["memoria_rig"] = bone.RigId, ["memoria_joint"] = bone.StableId, ["memoria_is_joint"] = bone.IsJoint };
            if (bone.SemanticId is not null)
            {
                node["extras"]!["memoria_semantic"] = bone.SemanticId;
            }
            if (bone.ExchangeCarrier)
            {
                node["extras"]!["memoria_exchange_carrier"] = true;
            }
            int[] children = Enumerable.Range(0, model.Bones.Count).Where(child => model.Bones[child].Parent == index).ToArray();
            if (children.Length != 0)
            {
                node["children"] = JsonSerializer.SerializeToNode(children);
            }
            nodes.Add(node);
        }
        for (int index = 0; index < model.Textures.Count; index++)
        {
            images.Add(new JsonObject { ["name"] = $"texture_{index}", ["bufferView"] = View(EncodePng(model.Textures[index])), ["mimeType"] = "image/png" });
            textures.Add(new JsonObject { ["source"] = index, ["sampler"] = 0 });
        }
        Matrix4x4[] global = Globals(model.Bones);
        bool linked = model.Kind == "assembly" && model.ExchangeManifest is not null;
        int[] allJoints = Enumerable.Range(0, model.Bones.Count).Where(index => model.Bones[index].IsJoint).ToArray();
        List<int> roots = Enumerable.Range(0, model.Bones.Count).Where(index => model.Bones[index].Parent < 0).ToList();
        Dictionary<int, List<int>> morphNodes = [];
        foreach (EditableMesh mesh in model.Meshes)
        {
            JsonObject attributes = new()
            {
                ["POSITION"] = Accessor(mesh.Vertices.SelectMany(vertex => new[] { vertex.Position.X, vertex.Position.Y, vertex.Position.Z }).ToArray(), 3, true),
                ["NORMAL"] = Accessor(mesh.Vertices.SelectMany(vertex => new[] { vertex.Normal.X, vertex.Normal.Y, vertex.Normal.Z }).ToArray(), 3),
                ["TEXCOORD_0"] = Accessor(mesh.Vertices.SelectMany(vertex => new[] { vertex.Uv.X, vertex.Uv.Y }).ToArray(), 2),
                ["COLOR_0"] = Accessor(mesh.Vertices.SelectMany(vertex => new[] { vertex.Color.X, vertex.Color.Y, vertex.Color.Z, vertex.Color.W }).ToArray(), 4)
            };
            bool textureAlpha = mesh.Texture >= 0 && model.Textures[mesh.Texture].Pixels.Any(pixel => pixel.A < 255);
            float? cutoff = GetAlphaCutoff(mesh);
            bool blend = mesh.Transparent || mesh.AlphaCutoff is null && mesh.Vertices.Any(vertex => vertex.Color.W < 1) || textureAlpha && cutoff is null;
            bool mask = !blend && cutoff is not null && (textureAlpha || mesh.AlphaCutoff is not null);
            JsonObject material = new()
            {
                ["name"] = $"material_{materials.Count}",
                ["extras"] = new JsonObject { ["memoria_native_material"] = mesh.NativeMaterial, ["memoria_native_texture"] = mesh.NativeTexture },
                ["doubleSided"] = mesh.DoubleSided,
                ["alphaMode"] = blend ? "BLEND" : mask ? "MASK" : "OPAQUE",
                ["pbrMetallicRoughness"] = new JsonObject { ["metallicFactor"] = 0, ["roughnessFactor"] = 1 }
            };
            if (mask)
            {
                // Native opaque polygons discard zero texels; STP is not fractional coverage.
                material["alphaCutoff"] = cutoff!.Value;
            }
            if (mesh.Texture >= 0)
            {
                material["pbrMetallicRoughness"]!["baseColorTexture"] = new JsonObject { ["index"] = mesh.Texture };
            }
            int materialIndex = materials.Count;
            materials.Add(material);
            JsonObject node = new() { ["name"] = mesh.Name, ["mesh"] = meshes.Count, ["extras"] = new JsonObject { ["memoria_native_part"] = mesh.NativePart, ["memoria_native_material"] = mesh.NativeMaterial, ["memoria_native_texture"] = mesh.NativeTexture, ["memoria_target"] = mesh.ObjectTarget, ["memoria_rig"] = mesh.RigId } };
            if (model.ImportTarget?.VisualMapping is not null)
            {
                node["extras"]!["memoria_exchange_carrier"] = true;
            }
            if (mesh.Skinned)
            {
                int[] jointBones = linked && mesh.RigId is not null ? allJoints.Where(index => model.Bones[index].RigId == mesh.RigId).ToArray() : allJoints;
                Dictionary<int, int> jointSlots = jointBones.Select((bone, slot) => (bone, slot)).ToDictionary(value => value.bone, value => value.slot);
                attributes["JOINTS_0"] = IntegerAccessor(mesh.Vertices.SelectMany(vertex => Enumerable.Range(0, 4).Select(slot => vertex.Weights[slot] == 0 ? 0 : jointSlots[(int)vertex.Joints[slot]])).ToArray(), 4, true);
                attributes["WEIGHTS_0"] = Accessor(mesh.Vertices.SelectMany(vertex => new[] { vertex.Weights.X, vertex.Weights.Y, vertex.Weights.Z, vertex.Weights.W }).ToArray(), 4);
                float[] matrices = jointBones.SelectMany(bone =>
                {
                    Matrix4x4 inverse = mesh.InverseBindMatrices is not null && mesh.InverseBindMatrices.TryGetValue(bone, out Matrix4x4 supplied) ? supplied : Matrix4x4.Invert(global[bone], out Matrix4x4 calculated) ? calculated : throw new InvalidDataException("A bind transform is singular.");
                    return MatrixValues(inverse);
                }).ToArray();
                node["skin"] = skins.Count;
                JsonObject skin = new() { ["joints"] = JsonSerializer.SerializeToNode(jointBones), ["inverseBindMatrices"] = Accessor(matrices, 16) };
                if (linked && mesh.RigId is not null)
                {
                    skin["skeleton"] = Enumerable.Range(0, model.Bones.Count).First(index => model.Bones[index].RigId == mesh.RigId && model.Bones[index].Parent < 0);
                }
                skins.Add(skin);
            }
            else
            {
                node["matrix"] = JsonSerializer.SerializeToNode(MatrixValues(mesh.Node >= 0 ? Matrix4x4.Identity : mesh.Transform));
            }
            JsonObject primitive = new() { ["attributes"] = attributes, ["indices"] = IntegerAccessor(mesh.Indices.ToArray(), 1, false), ["material"] = materialIndex, ["mode"] = 4 };
            JsonObject drawable = new() { ["name"] = mesh.Name, ["primitives"] = new JsonArray(primitive) };
            if (mesh.MorphTargets.Count != 0)
            {
                JsonArray targets = [];
                foreach (EditableMorphTarget shape in mesh.MorphTargets)
                {
                    JsonObject target = new();
                    if (shape.Positions is { } positions)
                    {
                        target["POSITION"] = Accessor(positions.SelectMany(delta => new[] { delta.X, delta.Y, delta.Z }).ToArray(), 3, true);
                    }
                    if (shape.Normals is { } normals)
                    {
                        target["NORMAL"] = Accessor(normals.SelectMany(delta => new[] { delta.X, delta.Y, delta.Z }).ToArray(), 3);
                    }
                    if (target.Count == 0)
                    {
                        target["POSITION"] = Accessor(new float[mesh.Vertices.Count * 3], 3, true);
                    }
                    targets.Add(target);
                }
                primitive["targets"] = targets;
                drawable["weights"] = JsonSerializer.SerializeToNode(mesh.MorphWeights);
                drawable["extras"] = new JsonObject { ["targetNames"] = JsonSerializer.SerializeToNode(mesh.MorphTargets.Select(shape => shape.Name)) };
                if (!morphNodes.TryGetValue(mesh.MorphNode, out List<int>? owners))
                {
                    owners = [];
                    morphNodes.Add(mesh.MorphNode, owners);
                }
                owners.Add(nodes.Count);
            }
            meshes.Add(drawable);
            if (!mesh.Skinned && mesh.Node >= 0)
            {
                JsonObject parent = (JsonObject)nodes[mesh.Node]!;
                JsonArray children = parent["children"] as JsonArray ?? [];
                if (parent["children"] is null)
                {
                    parent["children"] = children;
                }
                children.Add(nodes.Count);
            }
            else
            {
                roots.Add(nodes.Count);
            }
            nodes.Add(node);
        }
        // Unused skins deliberately identify clip-only joint hierarchies to Blender.
        // The installed importer creates armatures from skins even without mesh users.
        foreach (var group in allJoints.GroupBy(index => linked ? model.Bones[index].RigId : null))
        {
            if (model.Meshes.Any(mesh => mesh.Skinned && (!linked || mesh.RigId == group.Key)))
            {
                continue;
            }
            JsonObject skin = new() { ["joints"] = JsonSerializer.SerializeToNode(group.ToArray()) };
            if (group.Key is string rig)
            {
                skin["name"] = rig;
                skin["skeleton"] = Enumerable.Range(0, model.Bones.Count).First(index => model.Bones[index].RigId == rig && model.Bones[index].Parent < 0);
            }
            skins.Add(skin);
        }
        foreach (EditableAnimation animation in model.Animations.Where(animation => animation.Channels.Count != 0 || animation.MorphChannels.Count != 0))
        {
            cancellationToken.ThrowIfCancellationRequested();
            JsonArray samplers = [];
            JsonArray channels = [];
            foreach (EditableAnimationChannel channel in animation.Channels)
            {
                int size = channel.Path == "rotation" ? 4 : 3;
                channels.Add(new JsonObject { ["sampler"] = samplers.Count, ["target"] = new JsonObject { ["node"] = channel.Bone, ["path"] = channel.Path } });
                Matrix4x4 basis = AuthoringBasis(model.Kind, model.Bones[channel.Bone].RigId, kinds);
                float[] values = new float[checked(channel.Values.Length * size)];
                for (int index = 0; index < channel.Values.Length; index++)
                {
                    Vector4 value = ChangeAnimationBasis(channel.Values[index], channel.Path, basis);
                    int offset = index * size;
                    values[offset] = value.X;
                    values[offset + 1] = value.Y;
                    values[offset + 2] = value.Z;
                    if (size == 4)
                    {
                        values[offset + 3] = value.W;
                    }
                }
                samplers.Add(new JsonObject { ["input"] = Accessor(channel.Times, 1, true), ["output"] = Accessor(values, size), ["interpolation"] = channel.Interpolation });
            }
            JsonObject action = new() { ["name"] = animation.Name, ["channels"] = channels, ["samplers"] = samplers };
            foreach (EditableMorphChannel morph in animation.MorphChannels)
            {
                int sampler = samplers.Count;
                samplers.Add(new JsonObject { ["input"] = Accessor(morph.Times, 1, true), ["output"] = Accessor(morph.Values, 1), ["interpolation"] = morph.Interpolation });
                foreach (int node in morphNodes[morph.Node])
                {
                    channels.Add(new JsonObject { ["sampler"] = sampler, ["target"] = new JsonObject { ["node"] = node, ["path"] = "weights" } });
                }
            }
            if (animation.StableId is not null)
            {
                action["extras"] = new JsonObject { ["memoria_clip"] = animation.StableId };
            }
            animations.Add(action);
        }
        // A string custom property survives Blender's import/export custom-property option.
        string metadata = model.NativeMetadata.ValueKind == JsonValueKind.Undefined ? "{}" : model.NativeMetadata.GetRawText();
        int metadataNode = nodes.Count;
        string? importTarget = model.ImportTarget is null ? null : JsonSerializer.Serialize(model.ImportTarget);
        nodes.Add(new JsonObject { ["name"] = model.Name, ["extras"] = new JsonObject { ["FF8_kind"] = model.Kind, ["FF8_native"] = metadata, ["FF8_schema"] = 1, ["memoria_basis"] = 2, ["memoria_fps"] = model.NativeFramesPerSecond, ["memoria_ff8"] = model.ExchangeManifest, ["memoria_import"] = importTarget, ["memoria_exchange_carrier"] = true } });
        roots.Add(metadataNode);
        while (binary.Position % 4 != 0)
        {
            writer.Write((byte)0);
        }
        JsonObject document = new()
        {
            ["asset"] = new JsonObject { ["version"] = "2.0", ["generator"] = "Memoria FF8 model exchange", ["extras"] = new JsonObject { ["memoria_ff8"] = model.ExchangeManifest, ["memoria_import"] = importTarget } },
            ["scene"] = 0,
            ["scenes"] = new JsonArray(new JsonObject { ["name"] = model.Name, ["nodes"] = JsonSerializer.SerializeToNode(roots) }),
            ["nodes"] = nodes,
            ["meshes"] = meshes,
            ["bufferViews"] = views,
            ["accessors"] = accessors,
            ["buffers"] = new JsonArray(new JsonObject { ["byteLength"] = checked((int)binary.Length) })
        };
        if (skins.Count != 0)
        {
            document["skins"] = skins;
        }
        if (materials.Count != 0)
        {
            document["materials"] = materials;
        }
        if (images.Count != 0)
        {
            document["images"] = images;
            document["textures"] = textures;
            document["samplers"] = new JsonArray(new JsonObject { ["magFilter"] = 9728, ["minFilter"] = 9728, ["wrapS"] = 10497, ["wrapT"] = 10497 });
        }
        if (animations.Count != 0)
        {
            document["animations"] = animations;
        }
        if (springs is not null)
        {
            using MemoryStream data = new();
            using (Utf8JsonWriter jsonWriter = new(data))
            {
                jsonWriter.WriteStartObject();
                springs.Write(jsonWriter);
                jsonWriter.WriteEndObject();
            }
            document["extensionsUsed"] = new JsonArray(VrmSpringBones.ExtensionName);
            document["extensions"] = JsonNode.Parse(data.ToArray());
            if (surfaceCenter is int center)
            {
                document["extras"] = new JsonObject { ["memoriaSpringSurfaceCenter"] = center };
            }
            using JsonDocument check = JsonSerializer.SerializeToDocument(new { extensions = document["extensions"] });
            _ = VrmSpringBones.Read(check.RootElement, model.Bones.Select(bone => bone.Parent).ToArray());
        }
        if (output is not null)
        {
            WriteGlbContainer(output, binary, document, cancellationToken);
            return null;
        }

        byte[] json = Encoding.UTF8.GetBytes(document.ToJsonString());
        int jsonLength = (json.Length + 3) & ~3;
        int length = checked((int)(12 + 8 + jsonLength + 8 + binary.Length));
        byte[] result = new byte[length];
        using MemoryStream memory = new(result);
        using BinaryWriter container = new(memory);
        WriteGlbHeader(container, length, jsonLength);
        container.Write(json);
        WriteGlbBinary(container, binary);
        return result;
    }

    private static void WriteGlbContainer(Stream output, Stream binary, JsonObject document, CancellationToken cancellationToken)
    {
        using BinaryWriter container = new(output, Encoding.UTF8, leaveOpen: true);
        WriteGlbHeader(container, 0, 0);
        long jsonStart = output.Position;
        using (Utf8JsonWriter writer = new(output))
        {
            writer.WriteStartObject();
            foreach ((string name, JsonNode? node) in document)
            {
                writer.WritePropertyName(name);
                if (node is JsonArray array)
                {
                    writer.WriteStartArray();
                    foreach (JsonNode? item in array)
                    {
                        WriteNode(item);
                        if (writer.BytesPending >= 64 * 1024)
                        {
                            FlushJson();
                        }
                    }
                    writer.WriteEndArray();
                }
                else
                {
                    WriteNode(node);
                }
                FlushJson();
            }
            writer.WriteEndObject();
            FlushJson();

            void WriteNode(JsonNode? node)
            {
                if (node is null)
                {
                    writer.WriteNullValue();
                }
                else
                {
                    node.WriteTo(writer);
                }
            }

            void FlushJson()
            {
                cancellationToken.ThrowIfCancellationRequested();
                writer.Flush();
                if (((output.Position + 3) & ~3L) + 8 + binary.Length > MaximumGlbBytes)
                {
                    throw new InvalidDataException("The GLB exceeds 256 MiB. Export fewer objects or clips.");
                }
            }
        }
        long jsonEnd = output.Position;
        WriteGlbBinary(container, binary);
        long length = output.Position;
        output.Position = 0;
        WriteGlbHeader(container, checked((int)length), checked(((int)(jsonEnd - jsonStart) + 3) & ~3));
        output.Position = length;
    }

    private static void WriteGlbHeader(BinaryWriter container, int length, int jsonLength)
    {
        container.Write(0x46546c67u);
        container.Write(2u);
        container.Write((uint)length);
        container.Write(jsonLength);
        container.Write(0x4e4f534au);
    }

    private static void WriteGlbBinary(BinaryWriter container, Stream binary)
    {
        Stream destination = container.BaseStream;
        while (destination.Position % 4 != 0)
        {
            container.Write((byte)32);
        }
        container.Write(checked((int)binary.Length));
        container.Write(0x004e4942u);
        binary.Position = 0;
        binary.CopyTo(destination);
    }

    private static JsonObject TransformNode(string name, Vector3 translation, Quaternion rotation, Vector3 scale)
    {
        return new JsonObject { ["name"] = name, ["translation"] = JsonSerializer.SerializeToNode(new[] { translation.X, translation.Y, translation.Z }), ["rotation"] = JsonSerializer.SerializeToNode(new[] { rotation.X, rotation.Y, rotation.Z, rotation.W }), ["scale"] = JsonSerializer.SerializeToNode(new[] { scale.X, scale.Y, scale.Z }) };
    }

    private static float[] MatrixValues(Matrix4x4 value) => [value.M11, value.M12, value.M13, value.M14, value.M21, value.M22, value.M23, value.M24, value.M31, value.M32, value.M33, value.M34, value.M41, value.M42, value.M43, value.M44];

    private static byte[] EncodePng(PixelImage image)
    {
        using MemoryStream output = new();
        output.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        void Chunk(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
        {
            Span<byte> header = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(header, data.Length);
            output.Write(header);
            output.Write(type);
            output.Write(data);
            uint crc = uint.MaxValue;
            foreach (byte value in type.ToArray().Concat(data.ToArray()))
            {
                crc ^= value;
                for (int bit = 0; bit < 8; bit++)
                {
                    crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0 : 0xedb88320u);
                }
            }
            BinaryPrimitives.WriteUInt32BigEndian(header, ~crc);
            output.Write(header);
        }
        byte[] dimensions = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(dimensions, image.Width);
        BinaryPrimitives.WriteInt32BigEndian(dimensions.AsSpan(4), image.Height);
        dimensions[8] = 8;
        dimensions[9] = 6;
        Chunk("IHDR"u8, dimensions);
        using MemoryStream compressed = new();
        using (ZLibStream compressor = new(compressed, CompressionLevel.Fastest, true))
        {
            ReadOnlySpan<byte> pixels = MemoryMarshal.AsBytes(image.Pixels.AsSpan());
            for (int row = 0; row < image.Height; row++)
            {
                compressor.WriteByte(0);
                compressor.Write(pixels.Slice(row * image.Width * 4, image.Width * 4));
            }
        }
        Chunk("IDAT"u8, compressed.ToArray());
        Chunk("IEND"u8, []);
        return output.ToArray();
    }
}
