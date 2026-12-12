using System.Numerics;
using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json;
using Memoria.FF8.Assets;

namespace Memoria.FF8.Assets.Tests;

public sealed class ModelAssetExchangeTests
{
    [Fact]
    public void LinkedInventoryRetainsEachObjectsNativeMaterialSlot()
    {
        ModelAssetSelection source = Selection();
        source = source with
        {
            Objects = source.Objects.Select((item, index) => item with { Model = item.Model with { Meshes = item.Model.Meshes.Select(mesh => mesh with { NativeTexture = index + 4, NativeMaterial = index + 11 }).ToArray() } }).ToArray()
        };
        ModelAssetImportInventory result = ModelAssetExchange.InspectGlb(ModelAssetExchange.ExportGlb(source));
        Assert.Equal(4, Assert.Single(result.Objects[0].Model.Meshes).NativeTexture);
        Assert.Equal(5, Assert.Single(result.Objects[1].Model.Meshes).NativeTexture);
        Assert.Equal(11, Assert.Single(result.Objects[0].Model.Meshes).NativeMaterial);
        Assert.Equal(12, Assert.Single(result.Objects[1].Model.Meshes).NativeMaterial);
    }

    [Fact]
    public void IndependentRigsAndUnequalComponentsRoundTripWithoutRescaling()
    {
        ModelAssetSelection selection = Selection();
        byte[] bytes = ModelAssetExchange.ExportGlb(selection);
        ModelAssetImportInventory result = ModelAssetExchange.InspectGlb(bytes);
        Assert.Equal(2, result.Objects.Count);
        Assert.Equal(2, result.Clips.Count);
        Assert.Equal(0.1f, result.Clips[0].Animation.Duration, 5);
        Assert.Equal(0.2f, result.Clips[1].Animation.Duration, 5);
        Assert.All(result.Objects, item => Assert.Single(item.Model.Bones, bone => bone.IsJoint));
        Assert.Empty(result.Warnings);
        string? output = Environment.GetEnvironmentVariable("MEMORIA_MODEL_EXCHANGE_TEST_GLB");
        if (!string.IsNullOrEmpty(output))
        {
            File.WriteAllBytes(output, bytes);
        }
    }

    [Fact]
    public void GeometryAndClipsSelectIndependently()
    {
        ModelAssetSelection selection = Selection();
        ModelAssetImportInventory clips = ModelAssetExchange.InspectGlb(ModelAssetExchange.ExportGlb(selection with { Objects = selection.Objects.Select(item => item with { GeometrySelected = false }).ToArray() }));
        Assert.All(clips.Objects, item => Assert.Empty(item.Model.Meshes));
        string? clipOutput = Environment.GetEnvironmentVariable("MEMORIA_MODEL_EXCHANGE_CLIP_GLB");
        if (!string.IsNullOrEmpty(clipOutput))
        {
            File.WriteAllBytes(clipOutput, ModelAssetExchange.ExportGlb(selection with { Objects = selection.Objects.Select(item => item with { GeometrySelected = false }).ToArray() }));
        }
        Assert.Equal(2, clips.Clips.Count);
        ModelAssetImportInventory meshes = ModelAssetExchange.InspectGlb(ModelAssetExchange.ExportGlb(selection with { Clips = [] }));
        Assert.All(meshes.Objects, item => Assert.Single(item.Model.Meshes));
        Assert.Empty(meshes.Clips);
    }

    [Fact]
    public void OptionalBlenderRoundTripRetainsInventoryAndMotion()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_MODEL_EXCHANGE_BLENDER_GLB");
        if (string.IsNullOrEmpty(path))
        {
            return;
        }
        ModelAssetSelection source = Selection();
        ModelAssetImportInventory imported = ModelAssetExchange.InspectGlb(File.ReadAllBytes(path));
        Assert.Equal(2, imported.Objects.Count);
        Assert.Equal(2, imported.Clips.Count);
        foreach (ModelAssetClip clip in imported.Clips)
        {
            ModelAssetClip original = source.Clips.Single(item => item.Target == clip.Target);
            EditableModel before = source.Objects.Single(item => item.Target == clip.ModelTarget).Model with { Animations = [original.Animation] };
            EditableModel after = imported.Objects.Single(item => item.Target == clip.ModelTarget).Model with { Animations = [clip.Animation] };
            foreach (float seconds in new[] { 0, original.Animation.Duration / 2, original.Animation.Duration })
            {
                Vector3[] expected = ModelExchange.Pose(before, 0, seconds).SelectMany((vertices, mesh) => before.Meshes[mesh].Indices.Select(index => vertices[index])).ToArray();
                Vector3[] actual = ModelExchange.Pose(after, 0, seconds).SelectMany((vertices, mesh) => after.Meshes[mesh].Indices.Select(index => vertices[index])).ToArray();
                Assert.Equal(expected.Length, actual.Length);
                for (int index = 0; index < expected.Length; index++)
                {
                    Assert.True(Vector3.Distance(expected[index], actual[index]) < 0.0001f, $"{clip.Target} {seconds}: expected {expected[index]}, actual {actual[index]}");
                }
            }
        }
    }

    [Fact]
    public void OptionalBlenderClipOnlyRemainsEditableWithoutMeshes()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_MODEL_EXCHANGE_CLIP_BLENDER_GLB");
        if (string.IsNullOrEmpty(path))
        {
            return;
        }
        ModelAssetImportInventory imported = ModelAssetExchange.InspectGlb(File.ReadAllBytes(path));
        Assert.Equal(2, imported.Objects.Count);
        Assert.Equal(2, imported.Clips.Count);
        Assert.All(imported.Objects, item => Assert.Empty(item.Model.Meshes));
        Assert.All(imported.Objects, item => Assert.Single(item.Model.Bones, bone => bone.IsJoint));
        Assert.Equal(0.1f, imported.Clips[0].Animation.Duration, 5);
        Assert.Equal(0.2f, imported.Clips[1].Animation.Duration, 5);
    }

    [Fact]
    public void MixedResourceKindsUseTheirOwnAuthoringBasis()
    {
        ModelAssetSelection selection = Selection();
        selection = selection with { Objects = selection.Objects.Select((item, index) => item with { Model = item.Model with { Kind = index == 0 ? "battle" : "field" } }).ToArray() };
        EditableModel combined = ModelAssetExchange.Compose(selection);
        IReadOnlyList<Vector3[]> pose = ModelExchange.Pose(combined, 0, 0.1f);
        IReadOnlyList<Vector3[]> authored = ModelExchange.ToAuthoringSpace(combined, pose);
        Assert.Equal(ModelExchange.ToAuthoringSpace(pose[0][0], "battle"), authored[0][0]);
        Assert.Equal(ModelExchange.ToAuthoringSpace(pose[1][0], "field"), authored[1][0]);
        ModelAssetImportInventory imported = ModelAssetExchange.InspectGlb(ModelExchange.ExportGlb(combined));
        Assert.Empty(imported.Warnings);
        for (int index = 0; index < selection.Objects.Count; index++)
        {
            EditableModel before = selection.Objects[index].Model with { Animations = [selection.Clips[index].Animation] };
            EditableModel after = imported.Objects[index].Model with { Animations = [imported.Clips[index].Animation] };
            Vector3[] expected = ModelExchange.Pose(before, 0, 0.1f).SelectMany(vertices => vertices).ToArray();
            Vector3[] actual = ModelExchange.Pose(after, 0, 0.1f).SelectMany(vertices => vertices).ToArray();
            Assert.Equal(expected.Length, actual.Length);
            Assert.All(expected.Zip(actual), pair => Assert.True(Vector3.Distance(pair.First, pair.Second) < 0.0001f));
        }
    }

    [Fact]
    public void AuthoredActionsNeedAnExplicitReplacementSlot()
    {
        EditableModel combined = ModelAssetExchange.Compose(Selection());
        EditableAnimation original = Assert.Single(combined.Animations);
        EditableAnimation authored = original with { Name = "Sword fight" };
        ModelAssetImportInventory unmapped = ModelAssetExchange.InspectGlb(ModelExchange.ExportGlb(combined with { Animations = [authored] }));
        Assert.Empty(unmapped.Clips);
        Assert.Contains(unmapped.Warnings, warning => warning.Contains("no replacement-slot identity", StringComparison.Ordinal));

        EditableAnimation replacement = authored with { Name = original.Name + " Sword fight" };
        ModelAssetImportInventory mapped = ModelAssetExchange.InspectGlb(ModelExchange.ExportGlb(combined with { Animations = [replacement] }));
        Assert.Equal(2, mapped.Clips.Count);
        Assert.DoesNotContain(mapped.Warnings, warning => warning.Contains("no replacement-slot identity", StringComparison.Ordinal));
    }

    [Fact]
    public void DuplicateTargetsAndMissingDependencyAreRejected()
    {
        ModelAssetSelection selection = Selection();
        Assert.Throws<InvalidDataException>(() => ModelAssetExchange.ExportGlb(selection with { Objects = [selection.Objects[0], selection.Objects[0] with { SourceVariant = "other" }] }));
        Assert.Throws<InvalidDataException>(() => ModelAssetExchange.ExportGlb(selection with { Objects = [selection.Objects[0]] }));
        Assert.Throws<InvalidDataException>(() => ModelAssetExchange.ExportGlb(selection with { Clips = [selection.Clips[0], selection.Clips[0]] }));
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void LinkedFieldImportKeepsWeightedAuthoredBranchesAndIndependentSpringIdentity()
    {
        ModelAssetSelection selection = Selection();
        ModelAssetObject owner = selection.Objects[0];
        EditableBone pivot = new("Skirt pivot", 0, Vector3.UnitX, Quaternion.Identity, Vector3.One, false);
        EditableBone flap = new("Skirt flap", 1, Vector3.UnitY, Quaternion.Identity, Vector3.One) { StableId = "cloth.left" };
        EditableMesh mesh = owner.Model.Meshes[0];
        mesh = mesh with { Vertices = mesh.Vertices.Select(vertex => vertex with { Joints = new(2, 0, 0, 0), Weights = new(0.75f, 0.25f, 0, 0) }).ToArray() };
        owner = owner with { Model = owner.Model with { Kind = "field", Bones = [owner.Model.Bones[0], pivot, flap], Meshes = [mesh] } };
        byte[] source = ModelAssetExchange.ExportGlb(new([owner, selection.Objects[1]], []));
        byte[] authored = EditGlb(source, document =>
        {
            JsonArray nodes = document["nodes"]!.AsArray();
            int pivotIndex = nodes.IndexOf(nodes.Single(node => node?["name"]?.GetValue<string>() == pivot.Name));
            int flapIndex = nodes.IndexOf(nodes.Single(node => node?["name"]?.GetValue<string>() == flap.Name));
            int nativeIndex = nodes.IndexOf(nodes.Single(node => node?["extras"]?["memoria_rig"]?.GetValue<string>() == owner.RigId && node?["extras"]?["FF8_bone_index"]?.GetValue<int>() == 0));
            nodes[nativeIndex]!.AsObject().Remove("extras");
            nodes[pivotIndex]!.AsObject().Remove("extras");
            nodes[flapIndex]!["extras"] = new JsonObject { ["memoria_joint"] = flap.StableId };
            nodes[flapIndex]!["children"] = new JsonArray(nodes.Count);
            nodes.Add(JsonNode.Parse("""{"name":"hem tip","translation":[0,0.25,0]}"""));
            document["extensions"] = JsonSerializer.SerializeToNode(new { VRMC_springBone = new { specVersion = "1.0", springs = new[] { new { center = nativeIndex, joints = new[] { new { node = pivotIndex }, new { node = flapIndex }, new { node = nodes.Count - 1 } } } } } });
        });
        ModelAssetImportInventory imported = ModelAssetExchange.InspectGlb(authored);
        Assert.Empty(imported.Warnings);
        Assert.Single(imported.Objects[1].Model.Bones, bone => bone.IsJoint);
        ModelAssetImportInventory again = ModelAssetExchange.InspectGlb(ModelAssetExchange.ExportGlb(new(imported.Objects, [])));
        Assert.Empty(again.Warnings);
        foreach (ModelAssetImportInventory inventory in new[] { imported, again })
        {
            EditableModel rig = inventory.Objects[0].Model;
            EditableBone retained = Assert.Single(rig.Bones, bone => bone.NativeIndex == 0);
            EditableBone parent = Assert.Single(rig.Bones, bone => bone.Name == pivot.Name);
            EditableBone child = Assert.Single(rig.Bones, bone => bone.Name == flap.Name);
            Assert.True(parent.IsJoint);
            Assert.Null(parent.StableId);
            Assert.Equal(retained, rig.Bones[parent.Parent]);
            Assert.Equal(parent, rig.Bones[child.Parent]);
            Assert.Equal(pivot.Translation, parent.Translation);
            Assert.Equal(flap.Translation, child.Translation);
            Assert.Equal(-1, child.NativeIndex);
            Assert.Equal(flap.StableId, child.StableId);
            Assert.Equal(owner.RigId, parent.RigId);
            Assert.Equal(owner.RigId, child.RigId);
            Assert.All(rig.Meshes[0].Vertices, vertex =>
            {
                Assert.Equal(child, rig.Bones[(int)vertex.Joints.X]);
                Assert.Equal(retained, rig.Bones[(int)vertex.Joints.Y]);
                Assert.Equal(new Vector4(0.75f, 0.25f, 0, 0), vertex.Weights);
            });
        }

        FieldSpringBoneAsset spring = ModelExchange.ReadFieldSpringBoneAsset(authored)!;
        FieldSpringBoneAsset sidecar = ModelExchange.ReadFieldSpringBoneAsset(ModelExchange.ExportFieldSpringBoneAsset(spring))!;
        EditableBone center = sidecar.Nodes[sidecar.Springs.Springs[0].Center!.Value];
        Assert.Equal(0, center.NativeIndex);
        Assert.Equal(owner.RigId, center.RigId);
        EditableModel renamed = again.Objects[0].Model;
        renamed = renamed with { Bones = renamed.Bones.Select(bone => bone.StableId == flap.StableId ? bone with { Name = "Renamed flap" } : bone).ToArray() };
        FieldModel field = new("field", [], [], [], [], []) { EditableOverride = renamed };
        Assert.Equal(new[] { pivot.Name, "Renamed flap" }, sidecar.Bind(field).Select(joint => renamed.Bones[joint.Bone].Name));
        EditableModel conflicting = renamed with { Bones = renamed.Bones.Select(bone => bone.StableId == flap.StableId ? bone with { Name = flap.Name, StableId = "other" } : bone).ToArray() };
        Assert.Throws<InvalidDataException>(() => sidecar.Bind(field with { EditableOverride = conflicting }));

        byte[] foreign = EditGlb(authored, document =>
        {
            JsonArray nodes = document["nodes"]!.AsArray();
            int branch = nodes.IndexOf(nodes.Single(node => node?["name"]?.GetValue<string>() == pivot.Name));
            JsonNode native = nodes.Single(node => node?["children"] is JsonArray children && children.Any(child => child!.GetValue<int>() == branch))!;
            native.AsObject().Remove("children");
            JsonNode other = nodes.Single(node => node?["extras"]?["memoria_rig"]?.GetValue<string>() == selection.Objects[1].RigId && node["extras"]?["FF8_bone_index"]?.GetValue<int>() == 0)!;
            other["children"] = new JsonArray(branch);
        });
        Assert.Throws<InvalidDataException>(() => ModelAssetExchange.InspectGlb(foreign));
    }

    [Fact]
    public void NamedNonJointSpringHelpersRemainBindableAndAnUnmatchedColliderIdIsRejected()
    {
        EditableBone[] bones = [new("root", -1, Vector3.Zero, Quaternion.Identity, Vector3.One), new("pivot", 0, Vector3.UnitX, Quaternion.Identity, Vector3.One, false), new("tail", 1, Vector3.UnitY, Quaternion.Identity, Vector3.One)];
        EditableModel edited = new("field", "field", bones, [], [], [], default);
        FieldModel field = new("field", [], [], [], [], []) { EditableOverride = edited };
        VrmSpringJoint first = new(0, 0, 1, 0, -Vector3.UnitY, 0.5f);
        VrmSpringBones springs = new([new(1, Vector3.Zero, 0)], [new("body", [0])], [new("chain", [first, first with { Node = 2 }], [0])]);
        FieldSpringBoneAsset asset = new(bones, springs, null, false, false);
        Assert.Equal(1, Assert.Single(Assert.Single(asset.Bind(field)).Colliders).Bone);
        FieldSpringBoneAsset changed = asset with { Nodes = [bones[0], bones[1] with { StableId = "different.pivot" }, bones[2]] };
        Assert.Throws<InvalidDataException>(() => changed.Bind(field));
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void SingleFieldSkinIncludesTheNativeAndExtraJointsWithMixedSourceRigTags()
    {
        EditableModel model = Selection().Objects[0].Model;
        EditableBone extra = new("flap", 0, Vector3.One, Quaternion.Identity, Vector3.One) { RigId = "source/rig" };
        EditableMesh mesh = model.Meshes[0] with { Vertices = model.Meshes[0].Vertices.Select(vertex => vertex with { Joints = Vector4.UnitX }).ToArray() };
        model = model with { Kind = "field", Bones = [model.Bones[0], extra], Meshes = [mesh] };
        EditableModel roundTrip = ModelExchange.ImportGlb(ModelExchange.ExportGlb(model)).Model;
        Assert.Equal(2, roundTrip.Bones.Count(bone => bone.IsJoint));
        Assert.All(roundTrip.Meshes[0].Vertices, vertex => Assert.Equal(extra.Name, roundTrip.Bones[(int)vertex.Joints.X].Name));
    }

    [Fact]
    public void StaleManifestDoesNotRestoreDeletedGeometryOrClips()
    {
        byte[] source = ModelAssetExchange.ExportGlb(Selection());
        byte[] edited = EditGlb(source, document =>
        {
            document.Remove("animations");
            foreach (JsonNode? node in document["nodes"]!.AsArray())
            {
                if (node?["extras"]?["memoria_target"]?.GetValue<string>() == "battle/weapon")
                {
                    node.AsObject().Remove("mesh");
                }
            }
        });
        ModelAssetImportInventory result = ModelAssetExchange.InspectGlb(edited);
        Assert.Empty(result.Clips);
        Assert.Single(result.Objects, item => item.GeometrySelected);
        Assert.Empty(result.Objects.Single(item => item.Target == "battle/weapon").Model.Meshes);
    }

    internal static byte[] EditGlb(byte[] source, Action<JsonObject> edit)
    {
        int jsonLength = BinaryPrimitives.ReadInt32LittleEndian(source.AsSpan(12));
        JsonObject document = JsonNode.Parse(source.AsSpan(20, jsonLength))!.AsObject();
        edit(document);
        byte[] json = Encoding.UTF8.GetBytes(document.ToJsonString());
        int padded = (json.Length + 3) & ~3;
        byte[] edited = new byte[20 + padded + source.Length - 20 - jsonLength];
        source.AsSpan(0, 20).CopyTo(edited);
        BinaryPrimitives.WriteInt32LittleEndian(edited.AsSpan(8), edited.Length);
        BinaryPrimitives.WriteInt32LittleEndian(edited.AsSpan(12), padded);
        edited.AsSpan(20, padded).Fill(32);
        json.CopyTo(edited.AsSpan(20));
        source.AsSpan(20 + jsonLength).CopyTo(edited.AsSpan(20 + padded));
        return edited;
    }

    [Fact]
    public void OptionalInstalledBodyWeaponExport()
    {
        string? output = Environment.GetEnvironmentVariable("MEMORIA_MODEL_EXCHANGE_INSTALLED_GLB");
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        if (string.IsNullOrEmpty(output) || !Directory.Exists(game))
        {
            return;
        }
        using GameAssets assets = new(game);
        ModelCatalogEntry entry = assets.EnumerateModelCatalog(TestContext.Current.CancellationToken).First(item => item.ResourcePath.StartsWith("battle/d0c", StringComparison.OrdinalIgnoreCase));
        ModelAssetDiscoveryItem[] discovered = assets.DiscoverModelAssets(entry, TestContext.Current.CancellationToken).ToArray();
        ModelAssetDiscoveryItem[] owners = discovered.Where(item => item.Kind == ModelAssetDiscoveryKind.Object && item.Load is not null).GroupBy(item => item.AlternativeGroup).Select(group => group.First()).Take(2).ToArray();
        Assert.Equal(2, owners.Length);
        ModelAssetObject[] objects = owners.Select(item => new ModelAssetObject(item.Id, "original", "installed", item.RigOwnerId ?? item.Id, item.Load!())).ToArray();
        ModelAssetClip[] clips = discovered.Where(item => item.Kind == ModelAssetDiscoveryKind.Clip && item.Bank == "embedded" && owners.Any(owner => owner.Id == item.OwnerId) && item.Load is not null).Select(item => new ModelAssetClip(item.Id, item.OwnerId, objects.Single(owner => owner.Target == item.OwnerId).RigId, item.GroupId ?? item.Id, "original", "installed", item.Load!().Animations[item.ClipIndex], item.NativeFrameCount, item.SecondsPerFrame)).ToArray();
        Assert.NotEmpty(clips);
        File.WriteAllBytes(output, ModelAssetExchange.ExportGlb(new ModelAssetSelection(objects, clips) { Edition = "Classic" }));
    }

    [Fact]
    public void OptionalInstalledBlenderSamplesMatch()
    {
        string? source = Environment.GetEnvironmentVariable("MEMORIA_MODEL_EXCHANGE_INSTALLED_GLB");
        string? output = Environment.GetEnvironmentVariable("MEMORIA_MODEL_EXCHANGE_INSTALLED_BLENDER_GLB");
        if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(output))
        {
            return;
        }
        ModelAssetImportInventory original = ModelAssetExchange.InspectGlb(File.ReadAllBytes(source));
        ModelAssetImportInventory edited = ModelAssetExchange.InspectGlb(File.ReadAllBytes(output));
        Assert.Equal(original.Clips.Count, edited.Clips.Count);
        foreach (ModelAssetObject owner in original.Objects)
        {
            ModelAssetObject retained = edited.Objects.Single(item => item.Target == owner.Target);
            Assert.Equal(owner.Model.Meshes.Select(mesh => (mesh.NativePart, mesh.NativeTexture, mesh.NativeMaterial)), retained.Model.Meshes.Select(mesh => (mesh.NativePart, mesh.NativeTexture, mesh.NativeMaterial)));
        }
        foreach (ModelAssetClip clip in original.Clips)
        {
            ModelAssetClip result = edited.Clips.Single(item => item.Target == clip.Target);
            EditableModel before = original.Objects.Single(item => item.Target == clip.ModelTarget).Model with { Animations = [clip.Animation] };
            EditableModel after = edited.Objects.Single(item => item.Target == clip.ModelTarget).Model with { Animations = [result.Animation] };
            Assert.Equal(clip.Animation.Duration, result.Animation.Duration, 4);
            foreach (float seconds in new[] { 0, ((clip.NativeFrameCount - 1) / 2) * clip.SecondsPerFrame, clip.Animation.Duration })
            {
                Vector3[] expected = ModelExchange.Pose(before, 0, seconds).SelectMany((vertices, mesh) => before.Meshes[mesh].Indices.Select(index => vertices[index])).ToArray();
                Vector3[] actual = ModelExchange.Pose(after, 0, seconds).SelectMany((vertices, mesh) => after.Meshes[mesh].Indices.Select(index => vertices[index])).ToArray();
                Assert.Equal(expected.Length, actual.Length);
                // Native coordinates are large; Blender skin conversion has float32 roundoff.
                for (int index = 0; index < expected.Length; index++)
                {
                    float tolerance = MathF.Max(0.0001f, expected[index].Length() * 0.00001f);
                    Assert.True(Vector3.Distance(expected[index], actual[index]) < tolerance, $"{clip.Target} @ {seconds}, vertex {index}: expected {expected[index]}, actual {actual[index]}, tolerance {tolerance}");
                }
            }
        }
    }

    [Fact]
    public void ReducedWeaponSharesRigAndSuppressesOnlyDesignatedBodyPart()
    {
        ModelAssetSelection source = Selection();
        ModelAssetObject body = source.Objects[0];
        EditableMesh mesh = body.Model.Meshes[0];
        body = body with { Model = body.Model with { Meshes = [mesh with { NativePart = 0 }, mesh with { NativePart = 1 }] } };
        ModelAssetObject weapon = source.Objects[1] with { RigId = body.RigId, ReplacedPart = "mesh/1" };
        EditableModel composed = ModelAssetExchange.Compose(new ModelAssetSelection([body, weapon], []));
        Assert.Single(composed.Bones, bone => bone.IsJoint);
        Assert.Equal(2, composed.Meshes.Count);
        Assert.DoesNotContain(composed.Meshes, item => item.ObjectTarget == body.Target && item.NativePart == 1);
        Assert.Contains(composed.Meshes, item => item.ObjectTarget == body.Target && item.NativePart == 0);
        Assert.Contains(composed.Meshes, item => item.ObjectTarget == weapon.Target);
    }

    [Fact]
    public void WorldNativeTimingUsesItsOwnRateAndSurvivesBothExchangeForms()
    {
        FieldModel native = new("world", [new ModelBone(-1, 1)], [], [], [], [new ModelAnimation([new AnimationFrame(Vector3.Zero, [Vector3.Zero]), new AnimationFrame(Vector3.UnitX, [Vector3.Zero])])]);
        EditableModel world = ModelExchange.FromField(native, ModelExchange.WorldFramesPerSecond);
        Assert.Equal(30.5f, world.NativeFramesPerSecond);
        Assert.Equal(1 / 30.5f, world.Animations[0].Duration);
        EditableModel legacy = ModelExchange.ImportGlb(ModelExchange.ExportGlb(world)).Model;
        Assert.Equal(30.5f, legacy.NativeFramesPerSecond);
        ModelAssetObject owner = new("world/0", "original", "revision", "world/0", world, false);
        ModelAssetClip clip = new("world/0/clips/embedded/0", owner.Target, owner.RigId, "world/0", "original", "revision", world.Animations[0], 2, 1 / 30.5f);
        ModelAssetImportInventory result = ModelAssetExchange.InspectGlb(ModelAssetExchange.ExportGlb(new([owner], [clip])));
        Assert.Equal(30.5f, result.Objects[0].Model.NativeFramesPerSecond);
        Assert.Equal(1 / 30.5f, result.Clips[0].Animation.Duration);
    }

    [Fact]
    public void ClipOnlyManifestExcludesUnselectedNativePayloadAndRetainsRigContract()
    {
        ModelAssetSelection source = Selection();
        JsonElement full = JsonSerializer.SerializeToElement(new
        {
            Bones = new[] { new { Parent = -1, Length = 12 } },
            Scale = 0.1f,
            ControlBones = new { First = 0, Second = -1, Additional = -1, RawHeader = 1 },
            NativeWeaponUsesBodySkeleton = false,
            Meshes = new[] { "unselected-geometry-sentinel" },
            Vertices = new[] { "unselected-vertices-sentinel" },
            Textures = new[] { "unselected-texture-sentinel" },
            Animations = new[] { "unselected-clip-sentinel" },
            NativePoseSource = new { Animations = "unselected-compressed-bank-sentinel" },
            Sequences = "unselected-sequences-sentinel",
            NativeActionCameraBank = "unselected-camera-sentinel",
            NativeBodyTexturePack = "unselected-pack-sentinel",
            NativeEyes = new { Bank = "unselected-eye-bank-sentinel", Texture = new { Depth = 1, WidthWords = 2, Height = 3, Words = "unselected-eye-pixels-sentinel" } }
        });
        source = source with { Objects = source.Objects.Select(item => item with { GeometrySelected = false, Model = item.Model with { NativeMetadata = full } }).ToArray() };
        byte[] bytes = ModelAssetExchange.ExportGlb(source);
        ModelAssetImportInventory result = ModelAssetExchange.InspectGlb(bytes);
        Assert.DoesNotContain("unselected-", Encoding.UTF8.GetString(bytes));
        Assert.All(result.Objects, item =>
        {
            Assert.True(item.Model.NativeMetadata.TryGetProperty("Bones", out _));
            Assert.Equal(0.1f, item.Model.NativeMetadata.GetProperty("Scale").GetSingle());
            Assert.True(item.Model.NativeMetadata.TryGetProperty("ControlBones", out _));
            Assert.False(item.Model.NativeMetadata.TryGetProperty("NativeEyes", out _));
        });
        JsonElement geometry = ModelExchange.RetainedNativeMetadata(full);
        Assert.True(geometry.TryGetProperty("NativeEyes", out JsonElement eyes));
        Assert.Equal(2, eyes.GetProperty("Texture").GetProperty("WidthWords").GetInt32());
        Assert.False(eyes.TryGetProperty("Bank", out _));
        Assert.False(eyes.GetProperty("Texture").TryGetProperty("Words", out _));
        Assert.DoesNotContain("unselected-", geometry.GetRawText());
    }

    public static ModelAssetSelection Selection()
    {
        EditableModel Model(string name)
        {
            EditableVertex Vertex(Vector3 position) => new(position, Vector3.UnitZ, Vector2.Zero, Vector4.Zero, new Vector4(1, 0, 0, 0), Vector4.One);
            return new EditableModel(name, "battle", [new EditableBone("bone_0", -1, Vector3.Zero, Quaternion.Identity, Vector3.One) { NativeIndex = 0 }], [new EditableMesh("geometry", [Vertex(Vector3.Zero), Vertex(Vector3.UnitX), Vertex(Vector3.UnitY)], [0, 1, 2], -1, Matrix4x4.Identity) { Skinned = true }], [], [], JsonSerializer.SerializeToElement(new { }));
        }
        ModelAssetObject[] objects = [new("battle/body", "original", "revision", "rig/body", Model("body")), new("battle/weapon", "original", "revision", "rig/weapon", Model("weapon"), AlternativeGroup: "weapons")];
        ModelAssetClip Clip(int index, float duration) => new($"bank/{index}/clip/0", objects[index].Target, objects[index].RigId, "bank/clip/0", "original", "revision", new EditableAnimation("Clip 0", [new EditableAnimationChannel(0, "translation", [0, duration], [Vector4.Zero, new Vector4(index + 1, 0, 0, 0)])]), index + 2, 0.1f);
        return new ModelAssetSelection(objects, [Clip(0, 0.1f), Clip(1, 0.2f)]);
    }
}
