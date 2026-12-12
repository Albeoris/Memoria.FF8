using System.Numerics;
using System.Text.Json.Nodes;
using Memoria.FF8.Assets;

namespace Memoria.FF8.Assets.Tests;

public sealed class ModelVisualExchangeTests
{
    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void SingleLinkedGeometryKeepsUnmappedActionsAndOriginalSlotTokensOnIndependentImport()
    {
        ModelAssetSelection sample = ModelAssetExchangeTests.Selection();
        ModelAssetObject owner = sample.Objects[0] with { Target = "battle/test.dat" };
        ModelAssetClip source = sample.Clips[0] with { ModelTarget = owner.Target, Target = owner.Target + "/clips/embedded/3" };
        byte[] raw = ModelAssetExchangeTests.EditGlb(ModelAssetExchange.ExportGlb(new([owner], [source])), document =>
        {
            JsonArray actions = document["animations"]!.AsArray();
            JsonNode action = actions[0]!.DeepClone();
            action["name"] = "New flourish";
            actions.Add(action);
        });
        Assert.Equal(new SingleVisualTarget(owner.Target, true, false), ModelAssetExchange.InspectSingleVisualTarget(raw));
        EditableModel visual = ModelAssetExchange.ImportVisual(raw, "battle");
        Assert.Equal(2, visual.Animations.Count);
        Assert.Contains(visual.Animations, action => action.Name == "New flourish");
        ModelVisualMapping mapping = ModelAssetExchange.SuggestVisualMapping(owner.Model, visual);
        Assert.Equal(new ModelVisualSlotMap(3, ModelAssetExchange.VisualClipKey(visual, 0)), Assert.Single(mapping.Slots));
        Assert.Null(ModelAssetExchange.InspectSingleVisualTarget(ModelAssetExchange.ExportGlb(sample)));
        Assert.Throws<InvalidDataException>(() => ModelAssetExchange.ImportVisual(ModelAssetExchange.ExportGlb(sample), "battle"));
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void IdentifyUnlinkedAndPackageGeometryWhenReimportingAnEditedModel()
    {
        EditableModel visual = Visual();
        SingleVisualTarget unidentified = Assert.IsType<SingleVisualTarget>(ModelAssetExchange.InspectSingleVisualTarget(ModelExchange.ExportGlb(visual)));
        Assert.Null(unidentified.ModelId);

        const string target = "field/test/0";
        ModelImportTarget destination = new(4, target, "geometry") { VisualMapping = new([], [], true) };
        byte[] packaged = ModelExchange.ExportGlb(visual with { ImportTarget = destination });
        SingleVisualTarget bound = Assert.IsType<SingleVisualTarget>(ModelAssetExchange.InspectSingleVisualTarget(packaged));
        Assert.Equal(target, bound.ModelId);
        Assert.True(bound.HasVisualBinding);
        Assert.NotEmpty(ModelAssetExchange.ImportVisual(packaged, "field").Meshes);
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void VisualSpringSidecarResolvesDuplicateNamesByPathAndUsesCalibratedWorldForces()
    {
        EditableModel model = Visual();
        EditableBone root = model.Bones[0];
        EditableBone child = new("Tassel", 0, Vector3.UnitX, Quaternion.Identity, Vector3.One);
        model = model with { Bones = [root, child, child with { Name = "End", Parent = 1 }, root with { Name = "Other" }, child with { Parent = 3 }] };
        Quaternion axes = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2);
        FieldVisualBinding mapping = new([], [], true) { Scale = 3, AxisY = axes.Y, AxisW = axes.W };
        FieldModel native = new("base", [new(-1, 1)], [], [], [], []);
        FieldModel bound = FieldVisualRig.Bind(native, model, mapping);
        VrmSpringJoint segment = new(1, 0.1f, 4, 2, -Vector3.UnitY, 0.5f);
        VrmSpringBones springs = new([new(0, Vector3.Zero, 0.2f)], [new("body", [0])], [new("cloth", [segment, segment with { Node = 2 }], [0])]);
        var source = new FieldSpringBoneAsset(model.Bones, springs, null, true, true);
        FieldSpringBoneAsset packed = ModelExchange.ReadFieldSpringBoneAsset(ModelExchange.ExportFieldSpringBoneAsset(source))!;
        FieldSpringBoneJoint result = Assert.Single(packed.Bind(bound));
        Assert.Equal(1, result.Bone);
        Assert.Equal(12, result.Stiffness);
        Assert.Equal(0.3f, result.HitRadius, 5);
        Assert.Equal(0.6f, Assert.Single(result.Colliders).Radius, 5);
        Assert.True(Vector3.Distance(6 * Vector3.UnitX, result.WorldGravity) < 0.00001f);
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void StandaloneVrmKeepsVisibleSkinsAndUsesDeclaredHumanoidRoles()
    {
        EditableModel source = Visual();
        byte[] raw = ModelAssetExchangeTests.EditGlb(ModelExchange.ExportGlb(source), document =>
        {
            JsonArray nodes = document["nodes"]!.AsArray();
            foreach (JsonObject node in nodes.OfType<JsonObject>())
            {
                node.Remove("extras");
            }
            document["asset"]!.AsObject().Remove("extras");
            document["extensions"] = JsonNode.Parse("""{"VRMC_vrm":{"humanoid":{"humanBones":{"hips":{"node":0}}}}}""");
            document["extensionsRequired"] = new JsonArray("VRMC_vrm");
            document["materials"]![0]!["normalTexture"] = new JsonObject();
            int hidden = nodes.Count;
            nodes.Add(new JsonObject { ["name"] = "Discarded", ["mesh"] = 0 });
            document["scenes"]!.AsArray().Add(new JsonObject { ["nodes"] = new JsonArray(hidden) });
        });
        EditableModel result = ModelAssetExchange.ImportVisual(raw, "field", out var warnings);
        Assert.Contains(warnings, message => message.Contains("base-color", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Bones, bone => bone.Name == "Discarded");
        Assert.Equal(2, result.Meshes.Count);
        Assert.All(result.Meshes, mesh => Assert.True(mesh.Skinned));
        Assert.Equal("semantic:hips", ModelAssetExchange.VisualNodeKey(result, 0));
        EditableModel native = source with { Bones = [source.Bones[0] with { Name = "bone_0", NativeIndex = 0, SemanticId = "hips" }] };
        ModelVisualMapping mapping = ModelAssetExchange.SuggestVisualMapping(native, result);
        Assert.Equal(new ModelVisualJointMap(0, "semantic:hips"), Assert.Single(mapping.Joints));
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void SavedKeysRetainClipIdentityWhenActionsReorderAndRestIsExplicit()
    {
        EditableModel visual = Visual();
        ModelVisualMapping mapping = new([new(0, "path:/Root")], [new(0, null), new(1, "id:face")]) { Sockets = [new("weapon", "path:/Root/Grip") { OffsetY = 3 }] };
        visual = visual with { Name = "Root", Bones = [.. visual.Bones, new("Grip", 0, Vector3.Zero, Quaternion.Identity, Vector3.One, false)], Meshes = visual.Meshes.Select(mesh => mesh with { Name = "Root" }).ToArray() };
        visual = visual with { ImportTarget = new ModelImportTarget(4, "field/test/0", "geometry") { VisualMapping = mapping } };
        byte[] packed = ModelAssetExchangeTests.EditGlb(ModelExchange.ExportGlb(visual), document =>
        {
            JsonArray actions = document["animations"]!.AsArray();
            JsonNode? action = actions[0];
            actions.RemoveAt(0);
            actions.Add(action);
        });
        ModelAssetImportInventory inventory = ModelAssetExchange.InspectGlb(packed);
        Assert.Empty(inventory.Clips);
        EditableModel imported = Assert.Single(inventory.Objects).Model;
        FieldVisualBinding resolved = imported.ImportTarget!.VisualMapping!.Resolve(imported, 1, 2);
        Assert.Equal(new FieldVisualJointBinding(0, 0), Assert.Single(resolved.Joints));
        Assert.Equal(new FieldVisualSocketBinding("weapon", 1) { OffsetY = 3 }, Assert.Single(resolved.Sockets));
        Assert.Throws<InvalidDataException>(() => (mapping with { Sockets = [new("weapon", "path:/Lost")] }).Resolve(imported));
        Assert.Null(resolved.Slots[0].VisualClip);
        Assert.Equal(0, resolved.Slots[1].VisualClip);
        Assert.Equal("face", imported.Animations[0].StableId);
        Assert.Throws<InvalidDataException>(() => (mapping with { Slots = [new(1, "name:animation_0")] }).Resolve(imported));
        Assert.Throws<InvalidDataException>(() => (mapping with { Slots = [new(1, null), new(1, "id:face", "EMBEDDED")] }).Resolve(imported));
        Assert.Throws<InvalidDataException>(() => (visual.ImportTarget with { VisualMapping = mapping with { Slots = [new(0, null, "alt")] } }).Validate());
    }

    [Theory]
    [InlineData("LINEAR", 0.5f)]
    [InlineData("STEP", 0f)]
    [InlineData("CUBICSPLINE", 0.5f)]
    public void MorphOnlyClipsKeepWeightsLabelsAndNormalizedNormalsAfterRepacking(string interpolation, float midpoint)
    {
        EditableModel source = Visual();
        var channel = new EditableMorphChannel(0, 1, [0, 1], interpolation == "CUBICSPLINE" ? [0, 0, 0, 0, 1, 0] : [0, 1], interpolation);
        source = source with { Animations = [source.Animations[1] with { MorphChannels = [channel] }] };
        EditableModel packed = ModelAssetExchange.ImportVisual(ModelExchange.ExportGlb(source), "field");
        Assert.Equal(1, packed.Animations[0].Duration);
        Assert.Equal(2, packed.Animations[0].MorphChannels.Count);
        foreach (EditableMesh mesh in packed.Meshes)
        {
            Assert.Equal("Smile", Assert.Single(mesh.MorphTargets).Name);
            Assert.Equal(0.25f, Assert.Single(mesh.MorphWeights));
        }
        AssertShape(null, 0, 0.25f);
        AssertShape(0, 0.5f, midpoint);
        AssertShape(0, 1, interpolation == "STEP" ? 1f : 0.75f, 0, 0.25f);
        AssertShape(0, 1, 0, 0, 1f);

        void AssertShape(int? clip, float seconds, float expected, float? seam = null, float fraction = 0)
        {
            EditableModel posed = ModelExchange.WithMorphPose(packed, clip, seconds, seam, fraction);
            foreach (EditableMesh mesh in posed.Meshes)
            {
                Assert.Empty(mesh.MorphTargets);
                Assert.True(Vector3.Distance(Vector3.UnitX * expected, mesh.Vertices[0].Position) < 0.00001f);
                Assert.True(Vector3.Distance(Vector3.Normalize(Vector3.UnitZ + expected * Vector3.UnitX), mesh.Vertices[0].Normal) < 0.00001f);
            }
        }
    }

    [Fact]
    public void AmbiguousOrUnnamedNodesAndClipsRequireAuthoredIdentities()
    {
        EditableModel source = Visual();
        source = source with { Bones = [source.Bones[0], source.Bones[0], source.Bones[0] with { Name = "" }], Animations = [new("Shared", []), new("Shared", []), new("", [])] };
        Assert.All(ModelAssetExchange.VisualNodeKeys(source), key => Assert.Null(key));
        Assert.All(ModelAssetExchange.VisualClipKeys(source), key => Assert.Null(key));
        source = source with { Bones = source.Bones.Select((bone, index) => bone with { StableId = index == 0 ? "chosen" : null }).ToArray() };
        Assert.Equal("id:chosen", ModelAssetExchange.VisualNodeKey(source, 0));
    }

    [Fact]
    public void NamedHumanoidSidesRespectExplicitIdsAndLeaveAmbiguousLimbsUnmapped()
    {
        EditableModel visual = Visual();
        EditableBone root = visual.Bones[0];
        EditableModel native = visual with { Bones = [root with { NativeIndex = 0, SemanticId = "leftUpperArm" }, root with { NativeIndex = 1, SemanticId = "rightLowerArm" }], Meshes = [], Animations = [] };
        visual = visual with { Bones = [root with { Name = "upper_arm.L" }, root with { Name = "mixamorig:RightForeArm" }, root with { Name = "RightLowerArm" }], Meshes = [], Animations = [] };
        Assert.Equal(new ModelVisualJointMap(0, "path:/upper_arm.L"), Assert.Single(ModelAssetExchange.SuggestVisualMapping(native, visual).Joints));
        visual = visual with { Bones = [.. visual.Bones, root with { Name = "Retained", NativeIndex = 1, StableId = "keep" }] };
        Assert.Contains(new ModelVisualJointMap(1, "id:keep"), ModelAssetExchange.SuggestVisualMapping(native, visual).Joints);
    }

    private static EditableModel Visual()
    {
        EditableModel model = ModelAssetExchangeTests.Selection().Objects[0].Model;
        EditableMesh mesh = model.Meshes[0] with
        {
            MorphNode = 0,
            MorphTargets = [new("Smile", [Vector3.UnitX, Vector3.Zero, Vector3.Zero], [Vector3.UnitX, Vector3.Zero, Vector3.Zero])],
            MorphWeights = [0.25f]
        };
        EditableAnimation move = new("animation_0", [new(0, "translation", [0, 1], [Vector4.Zero, Vector4.UnitY])]) { StableId = "move" };
        EditableAnimation face = new("animation_0", []) { StableId = "face", MorphChannels = [new(0, 1, [0, 1], [0, 1])] };
        return model with { Kind = "field", Bones = [model.Bones[0] with { Name = "Root", NativeIndex = -1 }], Meshes = [mesh, mesh with { Name = "face" }], Animations = [move, face] };
    }
}
