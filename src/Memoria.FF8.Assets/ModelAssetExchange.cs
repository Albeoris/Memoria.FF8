using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Memoria.FF8.Assets;

public sealed record ModelAssetObject(string Target, string SourceVariant, string Fingerprint, string RigId, EditableModel Model, bool GeometrySelected = true, string? AlternativeGroup = null, string? ReplacedPart = null);
public sealed record ModelAssetClip(string Target, string ModelTarget, string RigId, string GroupId, string SourceVariant, string Fingerprint, EditableAnimation Animation, int NativeFrameCount, float SecondsPerFrame);
public sealed record ModelAssetSelection(IReadOnlyList<ModelAssetObject> Objects, IReadOnlyList<ModelAssetClip> Clips)
{
    public string Edition { get; init; } = "unspecified";
}
public sealed record ModelAssetImportInventory(IReadOnlyList<ModelAssetObject> Objects, IReadOnlyList<ModelAssetClip> Clips, IReadOnlyList<string> Warnings)
{
    public string Edition { get; init; } = "unspecified";
}

/// <summary>Selective, multi-rig GLB interchange. Addresses identify replacement slots independently of providers.</summary>
public static partial class ModelAssetExchange
{
    private sealed record Manifest(int Version, int ConversionVersion, string Edition, ObjectInfo[] Objects, ClipInfo[] Clips);
    private sealed record ObjectInfo(string Target, string SourceVariant, string Fingerprint, string RigId, string Kind, string Name, string? AlternativeGroup, string? ReplacedPart, int NativeJointCount, string SkeletonSignature, JsonElement NativeMetadata, float NativeFramesPerSecond = ModelExchange.FramesPerSecond);
    private sealed record ClipInfo(string Target, string ModelTarget, string RigId, string GroupId, string SourceVariant, string Fingerprint, int NativeFrameCount, float SecondsPerFrame, string AnimationToken);

    public static byte[] ExportGlb(ModelAssetSelection selection) => ModelExchange.ExportGlb(Compose(selection));

    public static EditableModel Compose(ModelAssetSelection selection)
    {
        Unique(selection.Objects.Select(item => item.Target), "model target");
        Unique(selection.Clips.Select(item => item.Target), "clip target");
        List<EditableBone> bones = [];
        List<EditableMesh> meshes = [];
        List<Albeoris.Games.FF8.Imaging.PixelImage> textures = [];
        Dictionary<string, int[]> rigs = new(StringComparer.Ordinal);
        foreach (ModelAssetObject item in selection.Objects)
        {
            ModelExchange.Validate(item.Model);
            if (!rigs.TryGetValue(item.RigId, out int[]? map))
            {
                string rigName = Token(item.RigId) + "_rig";
                int existingRoot = item.Model.Bones.ToList().FindIndex(bone => !bone.IsJoint && bone.Parent < 0 && bone.RigId == item.RigId && bone.Name == rigName);
                int rigRoot = bones.Count + Math.Max(0, existingRoot);
                if (existingRoot < 0)
                {
                    bones.Add(new EditableBone(rigName, -1, Vector3.Zero, Quaternion.Identity, Vector3.One, false) { RigId = item.RigId });
                }
                int offset = bones.Count;
                map = Enumerable.Range(0, item.Model.Bones.Count).Select(index => offset + index).ToArray();
                rigs.Add(item.RigId, map);
                for (int index = 0; index < map.Length; index++)
                {
                    EditableBone bone = item.Model.Bones[index];
                    int parent = bone.Parent >= 0 ? map[bone.Parent] : index == existingRoot ? -1 : rigRoot;
                    if (bone.NativeIndex >= 0)
                    {
                        bone = bone with { StableId = $"{item.RigId}/joint/{bone.NativeIndex}", Name = $"{Token(item.RigId)}_bone_{bone.NativeIndex}" };
                    }
                    bones.Add(bone with { Parent = parent, RigId = item.RigId });
                }
            }
            else if (map.Length != item.Model.Bones.Count || SkeletonSignature(item.Model.Bones) != SkeletonSignature(selection.Objects.First(other => other.RigId == item.RigId).Model.Bones))
            {
                throw new InvalidDataException("Shared-rig objects must have identical joint identities and hierarchy.");
            }
            if (!item.GeometrySelected)
            {
                continue;
            }
            int textureOffset = textures.Count;
            textures.AddRange(item.Model.Textures);
            meshes.AddRange(item.Model.Meshes.Where(mesh => !selection.Objects.Any(other => other.GeometrySelected && other.Target != item.Target && other.RigId == item.RigId && other.ReplacedPart == $"mesh/{mesh.NativePart}")).Select(mesh => Remap(mesh, map) with { Name = $"{Token(item.Target)}_{mesh.Name}", Texture = mesh.Texture < 0 ? -1 : textureOffset + mesh.Texture, ObjectTarget = item.Target, RigId = item.RigId }));
        }
        foreach (ModelAssetClip clip in selection.Clips)
        {
            if (!selection.Objects.Any(item => item.Target == clip.ModelTarget && item.RigId == clip.RigId) || !float.IsFinite(clip.SecondsPerFrame) || clip.SecondsPerFrame <= 0 || clip.NativeFrameCount < 1)
            {
                throw new InvalidDataException("A selected clip requires its explicit owner, rig and native timing contract.");
            }
        }
        foreach (IGrouping<string, ModelAssetClip> group in selection.Clips.GroupBy(clip => clip.GroupId, StringComparer.Ordinal))
        {
            Unique(group.Select(clip => clip.RigId), "rig component within a synchronized clip group");
        }
        EditableAnimation[] animations = selection.Clips.GroupBy(clip => clip.GroupId, StringComparer.Ordinal).Select(group => new EditableAnimation(Token(group.Key), group.SelectMany(clip => clip.Animation.Channels.Select(channel => channel with { Bone = rigs[clip.RigId][channel.Bone] })).ToArray())).ToArray();
        Manifest manifest = new(1, 1, selection.Edition, selection.Objects.Select(item => new ObjectInfo(item.Target, item.SourceVariant, item.Fingerprint, item.RigId, item.Model.Kind, item.Model.Name, item.AlternativeGroup, item.ReplacedPart, item.Model.Bones.Count(bone => bone.IsJoint && (item.Model.Kind != "field" || bone.NativeIndex >= 0)), SkeletonSignature(item.Model.Bones, item.Model.Kind == "field"), ModelExchange.RetainedNativeMetadata(item.Model.NativeMetadata, item.GeometrySelected), item.Model.NativeFramesPerSecond)).ToArray(), selection.Clips.Select(clip => new ClipInfo(clip.Target, clip.ModelTarget, clip.RigId, clip.GroupId, clip.SourceVariant, clip.Fingerprint, clip.NativeFrameCount, clip.SecondsPerFrame, Token(clip.GroupId))).ToArray());
        EditableModel combined = new("Memoria linked assets", "assembly", bones, meshes, textures, animations, JsonSerializer.SerializeToElement(new { })) { ExchangeManifest = JsonSerializer.Serialize(manifest) };
        return combined;
    }

    public static void ExportGlbAtomic(string path, ModelAssetSelection selection)
    {
        ExportGlbAtomic(path, selection, CancellationToken.None);
    }

    public static void ExportGlbAtomic(string path, ModelAssetSelection selection, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string destination = Path.GetFullPath(path);
        string temporary = Path.Combine(Path.GetDirectoryName(destination)!, $".{Path.GetFileName(destination)}.{Guid.NewGuid():N}.tmp");
        try
        {
            string bufferPath = Path.Combine(Path.GetTempPath(), $"memoria-glb-{Guid.NewGuid():N}.bin");
            using (FileStream binary = new(bufferPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.DeleteOnClose | FileOptions.SequentialScan))
            using (FileStream output = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                ModelExchange.WriteGlb(Compose(selection), binary, output, cancellationToken);
            }
            cancellationToken.ThrowIfCancellationRequested();
            InspectGlb(File.ReadAllBytes(temporary));
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, destination, true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    public static ModelAssetImportInventory InspectGlb(byte[] bytes)
    {
        return InspectGlb(ModelExchange.ImportGlbBuffer(bytes));
    }

    public static ModelAssetImportInventory InspectGlb(ReadOnlySpan<byte> bytes)
    {
        return InspectGlb(ModelExchange.ImportGlb(bytes));
    }

    private static ModelAssetImportInventory InspectGlb(ModelExchangeImportResult imported)
    {
        EditableModel combined = imported.Model;
        if (combined.ImportTarget is { } target)
        {
            target.Validate();
            if (target.VisualMapping is { } visualMapping)
            {
                if (combined.Meshes.Count == 0)
                {
                    throw new InvalidDataException("A bound visual model requires geometry.");
                }
                _ = visualMapping.Resolve(combined);
                return new([new(target.ModelId, "imported", "", target.ModelId, combined)], [], imported.Warnings);
            }
            bool geometry = target.Mode != "clip" && combined.Meshes.Count != 0;
            if (target.Mode == "clip" && (combined.Meshes.Count != 0 || combined.Animations.Count != 1) || target.Mode == "geometry" && combined.Animations.Count != 0)
            {
                throw new InvalidDataException("The GLB content does not match its import mode.");
            }
            ModelAssetObject owner = new(target.ModelId, "imported", "", target.ModelId, combined with { Animations = [] }, geometry);
            ModelAssetClip[] singleClips = combined.Animations.Select((animation, index) => new ModelAssetClip(ModelAssetDiscoveryBindings.ClipTarget(target.ModelId, target.Bank, target.ClipSlot ?? index), target.ModelId, target.ModelId, "imported/" + index, "imported", "", animation, checked((int)MathF.Round(animation.Duration * combined.NativeFramesPerSecond) + 1), 1f / combined.NativeFramesPerSecond)).ToArray();
            return new([owner], singleClips, imported.Warnings);
        }
        if (combined.ExchangeManifest is null)
        {
            return new ModelAssetImportInventory([], [], imported.Warnings.Concat(["Missing memoria_ff8 manifest; explicit model and clip mapping is required."]).ToArray());
        }
        Manifest manifest = ReadManifest(combined.ExchangeManifest);
        if (combined.Meshes.Any(mesh => mesh.MorphTargets.Count != 0) || combined.Animations.Any(clip => clip.MorphChannels.Count != 0))
        {
            throw new InvalidDataException("Morph targets in linked assemblies require individual visual model imports. Export the visual scene as a standalone GLB or VRM.");
        }
        combined = WithFieldJointOwners(combined, manifest.Objects);
        List<ModelAssetObject> objects = [];
        List<ModelAssetClip> clips = [];
        List<string> warnings = imported.Warnings.ToList();
        foreach (EditableAnimation animation in combined.Animations.Where(animation => !manifest.Clips.Any(clip => animation.Name.Contains(clip.AnimationToken, StringComparison.Ordinal))))
        {
            warnings.Add($"Animation '{animation.Name}' has no replacement-slot identity and needs explicit slot mapping; it was not imported. Put the authored action in the exported slot's qualified NLA track; new gameplay slots are unsupported.");
        }
        foreach (ObjectInfo info in manifest.Objects)
        {
            bool field = info.Kind == "field";
            string prefix = Token(info.RigId) + "_bone_";
            int[] indices = Enumerable.Range(0, combined.Bones.Count).Where(index => combined.Bones[index].RigId == info.RigId || !field && combined.Bones[index].RigId is null && combined.Bones[index].Name.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
            Dictionary<int, int> local = indices.Select((global, index) => (global, index)).ToDictionary(item => item.global, item => item.index);
            EditableMesh[] geometry = combined.Meshes.Where(mesh => mesh.ObjectTarget == info.Target || mesh.ObjectTarget is null && mesh.Name.StartsWith(Token(info.Target) + "_", StringComparison.Ordinal)).ToArray();
            if (indices.Length == 0 && geometry.Length == 0)
            {
                warnings.Add($"{info.Target}: no surviving object or rig; omitted.");
                continue;
            }
            EditableBone[] rig = indices.Select(index => combined.Bones[index] with { Parent = local.GetValueOrDefault(combined.Bones[index].Parent, -1) }).ToArray();
            int[] map = Enumerable.Range(0, combined.Bones.Count).Select(index => local.GetValueOrDefault(index, -1)).ToArray();
            int nativeCount = rig.Count(bone => bone.IsJoint && (!field || bone.NativeIndex >= 0));
            bool extendedField = field && rig.Any(bone => bone.IsJoint && bone.NativeIndex < 0);
            if (nativeCount != info.NativeJointCount)
            {
                warnings.Add($"{info.Target}: native joint count changed from {info.NativeJointCount} to {nativeCount}; explicit approval required.");
            }
            // Extended field geometry validates the native parent and local rest transforms against the selected game rig on import.
            else if (!extendedField && SkeletonSignature(rig, field) != info.SkeletonSignature)
            {
                warnings.Add($"{info.Target}: native joint hierarchy or rest transforms changed; retained clips and attachments require validation.");
            }
            EditableModel model = new(info.Name, info.Kind, rig, geometry.Select(mesh => Remap(mesh, map, omitUnusedForeignBinds: field)).ToArray(), combined.Textures, [], info.NativeMetadata) { NativeFramesPerSecond = info.NativeFramesPerSecond };
            objects.Add(new ModelAssetObject(info.Target, info.SourceVariant, info.Fingerprint, info.RigId, model, geometry.Length != 0, info.AlternativeGroup, info.ReplacedPart));
            foreach (ClipInfo clip in manifest.Clips.Where(clip => clip.ModelTarget == info.Target))
            {
                EditableAnimation[] matches = combined.Animations.Where(animation => animation.Name.Contains(clip.AnimationToken, StringComparison.Ordinal)).ToArray();
                if (matches.Length > 1)
                {
                    throw new InvalidDataException($"Ambiguous animation identity for {clip.Target}.");
                }
                if (matches.Length == 0)
                {
                    continue;
                }
                EditableAnimationChannel[] channels = matches[0].Channels.Where(channel => local.ContainsKey(channel.Bone)).Select(channel => channel with { Bone = local[channel.Bone] }).ToArray();
                if (channels.Length == 0)
                {
                    continue;
                }
                float nativeDuration = (clip.NativeFrameCount - 1) * clip.SecondsPerFrame;
                float groupDuration = manifest.Clips.Where(component => component.GroupId == clip.GroupId).Max(component => (component.NativeFrameCount - 1) * component.SecondsPerFrame);
                if ((groupDuration > nativeDuration + 0.0001f || clip.NativeFrameCount == 1) && channels.Max(channel => channel.Times[^1]) <= MathF.Max(groupDuration, clip.NativeFrameCount == 1 ? clip.SecondsPerFrame : groupDuration) + 0.0001f && channels.Any(channel => channel.Times[^1] > nativeDuration + 0.0001f) && channels.All(channel => channel.Interpolation != "CUBICSPLINE" && channel.Times.Zip(channel.Values).Where(pair => pair.First > nativeDuration).All(pair => Vector4.Distance(pair.Second, ModelExchange.Sample(channel, nativeDuration)) < 0.0001f)))
                {
                    channels = channels.Select(channel =>
                    {
                        if (channel.Times[^1] <= nativeDuration + 0.0001f)
                        {
                            return channel;
                        }
                        float[] times = channel.Times.Where(time => time < nativeDuration).Append(nativeDuration).ToArray();
                        return channel with { Times = times, Values = times.Select(time => ModelExchange.Sample(channel, time)).ToArray() };
                    }).ToArray();
                    warnings.Add($"{clip.Target}: removed a constant composite hold tail after the recorded native duration.");
                }
                EditableAnimation animation = new(clip.Target, channels);
                if (MathF.Abs(animation.Duration - (clip.NativeFrameCount - 1) * clip.SecondsPerFrame) > 0.0001f)
                {
                    warnings.Add($"{clip.Target}: duration changed; game scripts may depend on native frame positions. Timing is not rescaled.");
                }
                clips.Add(new ModelAssetClip(clip.Target, clip.ModelTarget, clip.RigId, clip.GroupId, clip.SourceVariant, clip.Fingerprint, animation, clip.NativeFrameCount, clip.SecondsPerFrame));
            }
        }
        if (combined.Meshes.Any(mesh => mesh.ObjectTarget is null))
        {
            warnings.Add("Some meshes have no stable model target; explicit mapping is required.");
        }
        return new ModelAssetImportInventory(objects, clips, warnings.Distinct().ToArray()) { Edition = manifest.Edition };
    }

    internal static EditableMesh Remap(EditableMesh mesh, int[] map, bool omitUnusedForeignBinds = false)
    {
        int Joint(int index)
        {
            return (uint)index < map.Length && map[index] >= 0 ? map[index] : throw new InvalidDataException("A mesh references a joint outside its recorded rig.");
        }
        return mesh with
        {
            Node = mesh.Node < 0 ? -1 : Joint(mesh.Node),
            MorphNode = mesh.MorphNode < 0 ? -1 : Joint(mesh.MorphNode),
            Vertices = mesh.Skinned ? mesh.Vertices.Select(vertex => vertex with { Joints = new Vector4(vertex.Weights.X == 0 ? 0 : Joint((int)vertex.Joints.X), vertex.Weights.Y == 0 ? 0 : Joint((int)vertex.Joints.Y), vertex.Weights.Z == 0 ? 0 : Joint((int)vertex.Joints.Z), vertex.Weights.W == 0 ? 0 : Joint((int)vertex.Joints.W)) }).ToArray() : mesh.Vertices,
            // Some VRM exporters put an additional, unweighted humanoid tree in the palette.
            InverseBindMatrices = mesh.InverseBindMatrices?.Where(pair => !omitUnusedForeignBinds || map[pair.Key] >= 0).ToDictionary(pair => Joint(pair.Key), pair => pair.Value)
        };
    }

    private static void Unique(IEnumerable<string> values, string description)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (string value in values)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 4096 || !seen.Add(value))
            {
                throw new InvalidDataException($"Missing or duplicate {description}; choose one source variant per replacement slot.");
            }
        }
    }

    private static Manifest ReadManifest(string json)
    {
        Manifest manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<Manifest>(json) ?? throw new InvalidDataException("Missing exchange manifest.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("Invalid exchange manifest.", exception);
        }
        if (manifest.Version != 1 || manifest.ConversionVersion != 1 || manifest.Objects is null || manifest.Clips is null || manifest.Objects.Length > 4096 || manifest.Clips.Length > 16384)
        {
            throw new InvalidDataException("Unsupported exchange manifest version or size.");
        }
        if (manifest.Objects.Any(item => item is null || string.IsNullOrWhiteSpace(item.RigId) || item.NativeJointCount is < 0 or > 4096 || !float.IsFinite(item.NativeFramesPerSecond) || item.NativeFramesPerSecond <= 0) || manifest.Clips.Any(item => item is null || item.NativeFrameCount < 1 || !float.IsFinite(item.SecondsPerFrame) || item.SecondsPerFrame <= 0 || string.IsNullOrWhiteSpace(item.AnimationToken) || string.IsNullOrWhiteSpace(item.GroupId) || !manifest.Objects.Any(owner => owner.Target == item.ModelTarget && owner.RigId == item.RigId)))
        {
            throw new InvalidDataException("The manifest has an invalid rig owner or native timing contract.");
        }
        Unique(manifest.Objects.Select(item => item.Target), "model target");
        Unique(manifest.Clips.Select(item => item.Target), "clip target");
        return manifest;
    }

    internal static void RestoreFieldNativeIds(EditableBone[] bones, string manifest)
    {
        RestoreFieldNativeIds(bones, ReadManifest(manifest).Objects);
    }

    private static void RestoreFieldNativeIds(EditableBone[] bones, ObjectInfo[] objects)
    {
        var fieldRigs = objects.Where(info => info.Kind == "field").DistinctBy(info => info.RigId).ToDictionary(info => Token(info.RigId), StringComparer.Ordinal);
        // Blender can retain the qualified native bone name while dropping custom properties.
        for (int index = 0; index < bones.Length; index++)
        {
            EditableBone bone = bones[index];
            int suffix = bone.Name.LastIndexOf("_bone_", StringComparison.Ordinal);
            if (!bone.IsJoint || suffix < 0 || !fieldRigs.TryGetValue(bone.Name[..suffix], out ObjectInfo? info) || bone.RigId is not null && bone.RigId != info.RigId)
            {
                continue;
            }
            if (int.TryParse(bone.Name.AsSpan(suffix + 6), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int native) && native < info.NativeJointCount && (bone.StableId is null || bone.StableId == $"{info.RigId}/joint/{native}"))
            {
                bones[index] = bone with { RigId = info.RigId, NativeIndex = bone.NativeIndex < 0 ? native : bone.NativeIndex };
            }
        }
    }

    private static EditableModel WithFieldJointOwners(EditableModel model, ObjectInfo[] objects)
    {
        HashSet<string> owners = objects.Where(info => info.Kind == "field").Select(info => info.RigId).ToHashSet(StringComparer.Ordinal);
        if (owners.Count == 0)
        {
            return model;
        }
        EditableBone[] bones = model.Bones.ToArray();
        RestoreFieldNativeIds(bones, objects);
        for (int index = 0; index < bones.Length; index++)
        {
            EditableBone joint = bones[index];
            if (!joint.IsJoint || joint.NativeIndex >= 0)
            {
                continue;
            }
            int anchor = joint.Parent;
            while (anchor >= 0 && (!bones[anchor].IsJoint || bones[anchor].NativeIndex < 0))
            {
                anchor = bones[anchor].Parent;
            }
            if (anchor < 0 || bones[anchor].RigId is not string owner || !owners.Contains(owner))
            {
                if (joint.RigId is not null && owners.Contains(joint.RigId))
                {
                    throw new InvalidDataException($"Field joint '{joint.Name}' must descend from a retained joint of its rig.");
                }
                continue;
            }
            // A skin need only list deforming joints. Keep the transforms of any intervening authored parents.
            for (int node = index; node != anchor; node = bones[node].Parent)
            {
                EditableBone branch = bones[node];
                if (branch.RigId is not null && branch.RigId != owner)
                {
                    throw new InvalidDataException($"Field joint '{branch.Name}' belongs to a different rig than its parent.");
                }
                bones[node] = branch with { RigId = owner, IsJoint = true };
            }
        }
        return model with { Bones = bones };
    }

    private static string SkeletonSignature(IReadOnlyList<EditableBone> bones, bool nativeOnly = false)
    {
        string shape = JsonSerializer.Serialize(bones.Where(bone => bone.IsJoint && (!nativeOnly || bone.NativeIndex >= 0)).Select(bone => new { bone.NativeIndex, Parent = bone.Parent < 0 ? -1 : bones[bone.Parent].NativeIndex, T = new[] { bone.Translation.X, bone.Translation.Y, bone.Translation.Z }, R = new[] { bone.Rotation.X, bone.Rotation.Y, bone.Rotation.Z, bone.Rotation.W }, S = new[] { bone.Scale.X, bone.Scale.Y, bone.Scale.Z } }));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(shape)));
    }

    private static string Token(string address) => "memoria_" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(address)))[..20].ToLowerInvariant();
}
