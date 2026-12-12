using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;

namespace Memoria.FF8.App.Tests;

public sealed class FieldModelImportTests
{
    private const string Target = "field/sample/0";

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void ReorderedFieldBranchesKeepStockSlotsAndAnIndependentClipProvider()
    {
        FieldModel native = Native();
        EditableModel stock = ModelExchange.FromField(native);
        EditableBone[] bones = [new("Cloth", 2, Vector3.UnitZ, Quaternion.Identity, Vector3.One), stock.Bones[2] with { Parent = 2 }, stock.Bones[1] with { Parent = 3 }, stock.Bones[0]];
        EditableMesh mesh = stock.Meshes[0] with
        {
            Vertices = stock.Meshes[0].Vertices.Select(vertex => vertex with { Joints = new(0, 2, 0, 0), Weights = new(0.75f, 0.25f, 0, 0) }).ToArray(),
            InverseBindMatrices = new Dictionary<int, Matrix4x4> { [0] = Matrix4x4.CreateTranslation(1, 2, 3), [2] = Matrix4x4.Identity }
        };
        EditableModel authored = stock with { Bones = bones, Meshes = [mesh], Animations = [] };
        ModelModReplacement geometry = new(Target, authored, true, []);
        EditableModel preview = ModelMods.Preview(stock, geometry);
        Assert.Equal(3, preview.ImportTarget!.Version);
        Assert.Equal([0, 1, 2, -1], preview.Bones.Select(bone => bone.NativeIndex));
        Assert.Equal(1, preview.Bones[3].Parent);
        Assert.All(preview.Meshes[0].Vertices, vertex => Assert.Equal(new Vector4(3, 1, 0, 0), vertex.Joints));
        Near(Matrix4x4.CreateTranslation(1, 2, 3), preview.Meshes[0].InverseBindMatrices![3]);

        EditableAnimation clip = new("stand", [new(0, "translation", [0], [new(19, 0, 0, 0)])]);
        ModelModInstallPlan motion = ModelModInstaller.Plan([new(Target, stock, false, [new("embedded", 1, clip)])]);
        ModelModInstallPlan skin = ModelModInstaller.Plan([geometry]);
        EditableBone[] springNodes = [.. bones, new("Hem tip", 0, Vector3.UnitZ, Quaternion.Identity, Vector3.One, false)];
        VrmSpring chain = new(null, [new(0, 0, 1, 0, Vector3.Zero, 0.5f), new(4, 0, 1, 0, Vector3.Zero, 0.5f)], []);
        FieldSpringBoneAsset springs = new(springNodes, new([], [], [chain]), null, false, false);
        Assert.Throws<InvalidDataException>(() => RecreateGame.SpringImportNeedsGeometry(springs, native, null));
        IEnumerable<ModFile> Files(ModelModInstallPlan plan, string provider) => plan.Files.Select(file => new ModFile(provider, ModFormat.Memoria, file.RelativePath, 0, () => file.Content));
        foreach (bool geometryFirst in new[] { true, false })
        {
            IEnumerable<ModFile> components = geometryFirst ? Files(skin, "skin").Concat(Files(motion, "clip")) : Files(motion, "clip").Concat(Files(skin, "skin"));
            Assert.True(ModelMods.TryPrepare(new(0, [], components), out ModelMods mods, out _));
            FieldModel resolved = mods.Apply(Target, native);
            Assert.True(RecreateGame.SpringImportNeedsGeometry(springs, native, () => resolved));
            Assert.False(RecreateGame.SpringImportNeedsGeometry(springs, resolved, null));
            Assert.Same(native.Bones, resolved.Bones);
            Assert.Same(native.Animations[0], resolved.Animations[0]);
            Near(new(19, 0, 0), resolved.Animations[1].Frames[0].Translation);
            Near(preview.Meshes[0].InverseBindMatrices![3], resolved.EditableOverride!.Meshes[0].InverseBindMatrices![3]);
            Assert.Equal(4, resolved.ReadPresentationBoneTransforms(1, 0, null, 0, null).Length);
        }
    }

    [Theory]
    [Trait("Category", "GameplayRegression")]
    [InlineData("orphan")]
    [InlineData("native parent")]
    [InlineData("claimed ID")]
    [InlineData("duplicate name")]
    [InlineData("animated")]
    public void AdditionalFieldJointsRequireAnAnchoredUnambiguousBranch(string problem)
    {
        EditableModel stock = ModelExchange.FromField(Native());
        List<EditableBone> bones = [.. stock.Bones, new("Panel", 1, Vector3.UnitZ, Quaternion.Identity, Vector3.One)];
        List<ModelModClipReplacement> clips = [];
        switch (problem)
        {
            case "orphan":
                bones[3] = bones[3] with { Parent = -1 };
                break;
            case "native parent":
                bones[2] = bones[2] with { Parent = 3 };
                break;
            case "claimed ID":
                bones[3] = bones[3] with { NativeIndex = 99 };
                break;
            case "duplicate name":
                bones.Add(bones[3]);
                break;
            case "animated":
                clips.Add(new("embedded", 0, new("action", [new(3, "translation", [0], [new(3, 0, 0, 0)])])));
                break;
        }
        ModelModReplacement replacement = new(Target, stock with { Bones = bones }, true, clips);
        Assert.Throws<NotSupportedException>(() => ModelMods.Preview(stock, replacement));
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void AdditionalBonesComposeWithExplicitEditedRestAndBakedRestKeys()
    {
        FieldModel native = Native();
        EditableModel stock = ModelExchange.FromField(native);
        EditableBone[] rotated = stock.Bones.ToArray();
        rotated[1] = rotated[1] with { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.4f) };
        EditableModel oldRig = stock with { Bones = rotated };
        EditableModel extended = oldRig with { Bones = [.. rotated, new("Cloth", 1, Vector3.UnitZ, Quaternion.Identity, Vector3.One)] };
        ModelModReplacement editedRest = new(Target, oldRig, true, []) { FieldRestRotation = ModelImportTarget.LocalRotationDelta };
        Assert.Throws<NotSupportedException>(() => ModelMods.Preview(stock, new(Target, extended, true, [])));
        EditableAnimation clip = stock.Animations[1];
        EditableAnimation withBakedRest = clip with { Channels = [.. clip.Channels, new(3, "rotation", [0, clip.Duration], [Pack(Quaternion.Identity), Pack(Quaternion.Identity)])] };
        ModelModReplacement replacement = editedRest with { Model = extended, Clips = [new("embedded", 1, withBakedRest)] };
        FieldModel baseline = ModelMods.Empty.WithDraft(ModelModInstaller.Plan([editedRest])).Apply(Target, native);
        FieldModel result = ModelMods.Empty.WithDraft(ModelModInstaller.Plan([replacement])).Apply(Target, native);
        Matrix4x4[] expected = baseline.ReadPresentationBoneTransforms(0, 1, null, 0, null);
        Matrix4x4[] actual = result.ReadPresentationBoneTransforms(0, 1, null, 0, null);
        for (int i = 0; i < expected.Length; i++)
        {
            Near(expected[i], actual[i]);
        }
        Assert.Equal(clip.Duration, result.EditableOverride!.Animations[1].Duration);
        Assert.All(result.EditableOverride.Animations[1].Channels, channel => Assert.InRange(channel.Bone, 0, native.Bones.Count - 1));
    }

    [Fact]
    public void ClipCacheReusesTheLiveOwnerAndReleasesAbandonedOwners()
    {
        FieldModel live = Native();
        EditableModel stock = ModelExchange.FromField(live);
        EditableAnimation clip = new("shift", [new(0, "translation", [0], [new(2, 0, 0, 0)])]);
        ModelMods mods = ModelMods.Empty.WithDraft(ModelModInstaller.Plan([new(Target, stock, false, [new("embedded", 0, clip)])]));
        FieldModel selected = mods.Apply(Target, live);
        Assert.NotSame(live, selected);

        (WeakReference<FieldModel> original, WeakReference<FieldModel> replacement) = CacheAndForget(mods);
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);

        Assert.False(original.TryGetTarget(out _));
        Assert.False(replacement.TryGetTarget(out _));
        Assert.Same(selected, mods.Apply(Target.ToUpperInvariant(), live));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference<FieldModel> Original, WeakReference<FieldModel> Replacement) CacheAndForget(ModelMods mods)
    {
        FieldModel original = Native();
        FieldModel selected = mods.Apply(Target, original);
        return (new(original), new(selected));
    }

    [Fact]
    public void AbsoluteNativeSamplesApplyJointLocalDeltaAndRetainControlAnchor()
    {
        FieldModel native = Native();
        EditableModel stock = ModelExchange.FromField(native);
        Quaternion rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.63f) * Quaternion.CreateFromAxisAngle(Vector3.UnitY, -0.44f);
        EditableModel authored = stock with { Bones = [stock.Bones[0] with { Rotation = rotation }, stock.Bones[1], stock.Bones[2]] };

        NotSupportedException strict = Assert.Throws<NotSupportedException>(() => ModelMods.Preview(stock, new(Target, authored, true, [])));
        Assert.Contains("FF8 joint 0", strict.Message);
        Assert.Contains("local rest rotation", strict.Message);

        ModelModReplacement replacement = new(Target, authored, true, []) { FieldRestRotation = ModelImportTarget.LocalRotationDelta };
        EditableModel preview = ModelMods.Preview(stock, replacement);
        ModelModInstallPlan plan = ModelModInstaller.Plan([replacement]);
        Assert.Equal(2, ModelExchange.ImportGlb(Assert.Single(plan.Files).Content).Model.ImportTarget!.Version);
        FieldModel applied = ModelMods.Empty.WithDraft(plan).Apply(Target, native);
        Matrix4x4 inverseRest = Matrix4x4.CreateFromQuaternion(Quaternion.Inverse(stock.Bones[0].Rotation));
        Matrix4x4 editedRest = Matrix4x4.CreateFromQuaternion(rotation);
        Matrix4x4 toGltf = Matrix4x4.CreateRotationX(-MathF.PI / 2);
        Matrix4x4 toNative = Matrix4x4.Transpose(toGltf);

        for (int frame = 0; frame < 2; frame++)
        {
            Matrix4x4 stockSample = native.ReadBoneTransforms(0, frame)[0];
            Vector3 root = stockSample.Translation;
            stockSample.Translation = Vector3.Zero;
            Matrix4x4 expected = stockSample * toGltf * inverseRest * editedRest * toNative;
            expected.Translation = root;
            Near(expected, applied.ReadBoneTransforms(0, frame)[0]);
            Near(expected, ModelMods.ApplyResolvedFieldModel(native, preview, true).ReadBoneTransforms(0, frame)[0]);

            Matrix4x4 temptingWrongOrder = toGltf * inverseRest * editedRest * toNative * stockSample;
            if (frame == 1)
            {
                Assert.True(Vector3.Distance(Vector3.TransformNormal(Vector3.UnitY, expected), Vector3.TransformNormal(Vector3.UnitY, temptingWrongOrder)) > 0.05f);
            }
            Assert.Equal(root, applied.Animations[0].Frames[frame].Translation);
            Near(applied.ReadBoneTransforms(0, frame)[2].Translation, applied.GetFirstControlBoneAnchor(0, frame));
        }
        Near(toGltf * editedRest * toNative, applied.ReadBoneTransforms(0, 0)[0]);

        FieldModel identity = ModelMods.Empty.WithDraft(ModelModInstaller.Plan([replacement with { Model = stock }])).Apply(Target, native);
        Near(native.ReadBoneTransforms(0, 1)[0], identity.ReadBoneTransforms(0, 1)[0]);
    }

    [Fact]
    public void SuppliedSlotUsesAuthoredAbsoluteKeysAndSparseTracksUseEditedRest()
    {
        FieldModel native = Native();
        EditableModel stock = ModelExchange.FromField(native);
        Quaternion rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.7f);
        EditableModel authored = stock with { Bones = [stock.Bones[0], stock.Bones[1] with { Rotation = rotation }, stock.Bones[2]] };
        Quaternion key = Quaternion.CreateFromAxisAngle(Vector3.UnitY, -0.6f);
        EditableAnimation clip = new("supplied", [new(0, "rotation", [0, 1f / 30], [Pack(key), Pack(key)])]);
        ModelModReplacement replacement = new(Target, authored, true, [new("embedded", 1, clip)]) { FieldRestRotation = ModelImportTarget.LocalRotationDelta };
        EditableModel result = ModelMods.Empty.WithDraft(ModelModInstaller.Plan([replacement])).Resolve(Target, stock);
        Assert.NotEqual(stock.Animations[0].Channels.Single(channel => channel.Bone == 1 && channel.Path == "rotation").Values[1], result.Animations[0].Channels.Single(channel => channel.Bone == 1 && channel.Path == "rotation").Values[1]);
        Assert.Equal(Pack(key), Assert.Single(result.Animations[1].Channels).Values[1]);

        FieldModel applied = ModelMods.ApplyResolvedFieldModel(native, result, true);
        Matrix4x4[] globals = applied.ReadPresentationBoneTransforms(1, 1, null, 0, null);
        Assert.True(Matrix4x4.Invert(globals[0], out Matrix4x4 parentInverse));
        Matrix4x4 local = globals[1] * parentInverse;
        Matrix4x4 toGltf = Matrix4x4.CreateRotationX(-MathF.PI / 2);
        Matrix4x4 expected = toGltf * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.Transpose(toGltf);
        Near(expected, local);
        Assert.Throws<NotSupportedException>(() => ModelMods.Preview(stock, replacement with { FieldRestRotation = ModelImportTarget.RequireReplacementClips }));
        Assert.Equal(2, ModelMods.Preview(stock, replacement with { FieldRestRotation = ModelImportTarget.RequireReplacementClips, Clips = [new("embedded", 0, clip), new("embedded", 1, clip)] }).Animations.Count);
    }

    [Fact]
    public void ReloadResolvesEachClipSlotBeforeApplyingTheGeometryPolicy()
    {
        FieldModel native = Native();
        EditableModel stock = ModelExchange.FromField(native);
        EditableBone[] rig = [stock.Bones[0], stock.Bones[1] with { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.6f) }, stock.Bones[2]];
        EditableModel authored = stock with { Bones = rig };
        EditableAnimation Replace(float x)
        {
            return new("authored", [new(0, "translation", [0, 1f / 30], [new(x, 0, 0, 0), new(x, 0, 0, 0)])]);
        }

        ModelModInstallPlan geometry = ModelModInstaller.Plan([new(Target, authored, true, []) { FieldRestRotation = ModelImportTarget.RequireReplacementClips }]);
        ModelModInstallPlan initialClips = ModelModInstaller.Plan([new(Target, stock, false, [new("embedded", 0, Replace(20)), new("embedded", 1, Replace(30))])]);
        ModelModInstallPlan changedSlot = ModelModInstaller.Plan([new(Target, stock, false, [new("embedded", 1, Replace(40))])]);
        Assert.True(ModelMods.TryPrepare(new(1, [], Files(geometry, "geometry").Concat(Files(initialClips, "initial"))), out ModelMods initial, out _));

        FieldModel before = initial.Apply(Target, native);
        Near(new(20, 0, 0), before.Animations[0].Frames[0].Translation);
        Near(new(30, 0, 0), before.Animations[1].Frames[0].Translation);
        Assert.True(ModelMods.TryPrepare(new(2, [], Files(changedSlot, "updated").Concat(Files(geometry, "geometry")).Concat(Files(initialClips, "initial"))), out ModelMods updated, out _));
        FieldModel after = updated.Apply(Target, native);
        Assert.Equal("initial", updated.ClipProvider(Target, "embedded", 0));
        Assert.Equal("updated", updated.ClipProvider(Target, "embedded", 1));
        Near(before.Animations[0].Frames[0].Translation, after.Animations[0].Frames[0].Translation);
        Near(new(40, 0, 0), after.Animations[1].Frames[0].Translation);

        Assert.True(ModelMods.TryPrepare(new(3, [], Files(changedSlot, "updated").Concat(Files(geometry, "geometry"))), out ModelMods missing, out _));
        Assert.Throws<NotSupportedException>(() => missing.Apply(Target, native));
        Near(new(30, 0, 0), initial.Apply(Target, native).Animations[1].Frames[0].Translation);

        static IEnumerable<ModFile> Files(ModelModInstallPlan plan, string provider)
        {
            return plan.Files.Select(file => new ModFile(provider, ModFormat.Memoria, file.RelativePath, 0, () => file.Content));
        }
    }

    [Theory]
    [InlineData("translation")]
    [InlineData("scale")]
    [InlineData("parent")]
    [InlineData("unique")]
    public void OptInRejectsStructuralChanges(string reason)
    {
        EditableModel stock = ModelExchange.FromField(Native());
        EditableBone[] bones = stock.Bones.ToArray();
        bones[2] = reason switch
        {
            "translation" => bones[2] with { Translation = Vector3.UnitX },
            "scale" => bones[2] with { Scale = Vector3.One * 2 },
            "parent" => bones[2] with { Parent = 0 },
            _ => bones[2] with { NativeIndex = bones[1].NativeIndex }
        };
        NotSupportedException failure = Assert.Throws<NotSupportedException>(() => ModelMods.Preview(stock, new(Target, stock with { Bones = bones }, true, []) { FieldRestRotation = ModelImportTarget.LocalRotationDelta }));
        Assert.Contains("FF8 joint", failure.Message);
        Assert.Contains(reason, failure.Message);
    }

    [Fact]
    public void AuthorPreviewUsesTheNativeSpringSampleAndDeformsWeightedGeometry()
    {
        FieldModel native = Native();
        EditableModel stock = ModelExchange.FromField(native);
        EditableModel authored = stock with { Bones = [stock.Bones[0], stock.Bones[1] with { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.5f) }, stock.Bones[2]] };
        FieldModel effective = ModelMods.Empty.WithDraft(ModelModInstaller.Plan([new(Target, authored, true, []) { FieldRestRotation = ModelImportTarget.LocalRotationDelta }])).Apply(Target, native);
        FieldSpringBoneJoint spring = new(1, Vector3.UnitZ * 10, 0.1f, 0, Vector3.UnitX * 100);
        effective = effective with { SpringBones = [spring] };
        FieldModelAuthorPreview preview = new(effective);
        var actor = preview.Sample(0, 1, false);
        var simulated = Assert.IsType<Memoria.FF8.Rendering.FieldSpringBoneVisual>(actor.SpringBones);
        Matrix4x4[] animated = effective.ReadPresentationBoneTransforms(0, 1, null, 0, actor.AnimationBlend);
        FieldSpringBoneSimulation runtime = new(effective.GetSpringBoneParents(), [spring]);
        var warmUp = preview.Sample(0, 0, false, springsEnabled: false);
        runtime.Step(effective.ReadPresentationBoneTransforms(0, 0, null, 0, warmUp.AnimationBlend), actor.ModelToField(), 1f / 30);
        runtime.Step(animated, actor.ModelToField(), 1f / 30);
        Matrix4x4[] modified = simulated.Simulation.Pose(animated, actor.ModelToField(), simulated.Current, simulated.Current, 1);
        Near(runtime.Pose(animated, actor.ModelToField())[1], modified[1]);
        Assert.Contains(effective.PosePresentationBones(modified, null).Zip(effective.Pose(0, 1)), pair => Vector3.Distance(pair.First, pair.Second) > 0.01f);
    }

    [Fact]
    public void InstallRejectsDuplicateSpringAddressesBeforeWritingGeometry()
    {
        EditableModel stock = ModelExchange.FromField(Native());
        VrmSpringBones springs = new([], [], [new("chain", [new(1, 0, 1, 0, Vector3.UnitX, 0.1f), new(2, 0, 0, 0, Vector3.UnitX, 0)], [])]);
        FieldSpringBoneAsset asset = new(stock.Bones, springs, null, false, false);
        ModelModInstallPlan plan = ModelModInstaller.Plan([new(Target, stock, true, [])], [new(Target, asset)]);
        using TemporaryModelPackage folder = new();
        string destination = folder.Path;
        ModelModOutput spring = Assert.Single(plan.Files, file => file.RelativePath.EndsWith(".springs.glb", StringComparison.Ordinal));
        string otherPath = Path.Combine(destination, System.IO.Path.ChangeExtension(spring.RelativePath, ".vrm"));
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(otherPath)!);
        File.WriteAllBytes(otherPath, spring.Content);

        InvalidDataException failure = Assert.Throws<InvalidDataException>(() => ModelModInstaller.Install(destination, destination, plan));
        Assert.Contains("more than once", failure.Message);
        Assert.Equal(spring.Content, File.ReadAllBytes(otherPath));
        Assert.All(plan.Files, file => Assert.False(File.Exists(System.IO.Path.Combine(destination, file.RelativePath))));
    }

    [Fact]
    public void LinkedSpringImportUsesTheOnlyGeometryDestinationAndInstallsASidecar()
    {
        byte[] glb = LinkedSpringGlb();
        ModelAssetImportInventory inventory = RecreateGame.InspectBrowserModelImport(glb);
        FieldSpringBoneAsset spring = Assert.IsType<FieldSpringBoneAsset>(ModelExchange.ReadFieldSpringBoneAsset(glb));
        Assert.Equal(2, inventory.Objects.Count);
        Assert.Empty(inventory.Clips);
        ModelAssetObject geometry = Assert.Single(inventory.Objects, item => item.GeometrySelected);
        string target = Assert.IsType<string>(RecreateGame.ResolveBrowserSpringTarget(spring, inventory, "field/sample/1"));
        Assert.Equal(Target, target);

        FieldModel native = Native();
        EditableModel edited = ModelMods.Preview(ModelExchange.FromField(native), new(target, geometry.Model, true, []));
        ModelModInstallPlan plan = ModelModInstaller.Plan([new(target, edited, true, [])], [new(target, spring)]);
        ModelModOutput sidecar = Assert.Single(plan.Files, file => file.RelativePath.EndsWith(".springs.glb", StringComparison.Ordinal));
        Assert.Equal($"models/{target}.springs.glb", sidecar.RelativePath);
        Assert.False(ModelExchange.ReadFieldSpringBoneAsset(sidecar.Content)!.HasModelContent);

        ModCatalogSnapshot catalog = new(0, [], plan.Files.Select(file => new ModFile("sample", ModFormat.Memoria, file.RelativePath, 0, () => file.Content)));
        ModelMods models = ModelMods.Empty.WithDraft(plan);
        Assert.True(FieldSpringBoneMods.TryPrepare(catalog, out FieldSpringBoneMods springs, out IReadOnlyList<ModDiagnostic> diagnostics, models.Variants));
        Assert.Empty(diagnostics);
        FieldModel resolved = springs.Apply(target, native, models.Apply(target, native));
        Assert.NotNull(resolved.EditableOverride);
        Assert.Equal(1, Assert.Single(resolved.SpringBones).Bone);
        Assert.Empty(springs.Apply("field/sample/1", native, native).SpringBones);
    }

    [Fact]
    public void LinkedSpringImportRequiresAnExplicitTargetForCompetingContentOrUnownedJoints()
    {
        byte[] glb = LinkedSpringGlb();
        ModelAssetImportInventory inventory = RecreateGame.InspectBrowserModelImport(glb);
        FieldSpringBoneAsset spring = Assert.IsType<FieldSpringBoneAsset>(ModelExchange.ReadFieldSpringBoneAsset(glb));
        ModelAssetObject other = Assert.Single(inventory.Objects, item => !item.GeometrySelected);
        ModelAssetImportInventory twoMeshes = inventory with { Objects = [inventory.Objects[0], other with { GeometrySelected = true }] };
        ModelAssetImportInventory twoRigs = inventory with { Objects = [inventory.Objects[0], other with { RigId = other.Target }] };
        ModelAssetImportInventory otherClip = inventory with
        {
            Clips = [new(other.Target + "/clips/embedded/0", other.Target, other.RigId, "clip", "", "", ModelExchange.FromField(Native()).Animations[0], 2, 1f / 30)]
        };
        EditableBone[] foreignNodes = spring.Nodes.Select(node => node with { RigId = other.Target }).ToArray();

        Assert.Null(RecreateGame.ResolveBrowserSpringTarget(spring, twoMeshes, Target));
        Assert.Null(RecreateGame.ResolveBrowserSpringTarget(spring, twoRigs, Target));
        Assert.Null(RecreateGame.ResolveBrowserSpringTarget(spring, otherClip, Target));
        Assert.Null(RecreateGame.ResolveBrowserSpringTarget(spring with { Nodes = foreignNodes }, inventory, Target));
        Assert.Equal(other.Target, RecreateGame.ResolveBrowserSpringTarget(spring with { Destination = new(1, other.Target, "geometry") }, twoMeshes, Target));
    }

    [Fact]
    public void AuthoredInverseBindsSurvivePackageReloadAndDriveTheEditedSkin()
    {
        FieldModel native = Native();
        EditableModel stock = ModelExchange.FromField(native);
        Matrix4x4 inverseBind = Matrix4x4.CreateTranslation(4, 5, 6);
        EditableMesh mesh = stock.Meshes[0] with { InverseBindMatrices = new Dictionary<int, Matrix4x4> { [1] = inverseBind } };
        EditableModel authored = stock with { Meshes = [mesh], Bones = [stock.Bones[0], stock.Bones[1] with { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.6f) }, stock.Bones[2]] };
        ModelModInstallPlan plan = ModelModInstaller.Plan([new(Target, authored, true, []) { FieldRestRotation = ModelImportTarget.LocalRotationDelta }]);
        FieldModel applied = ModelMods.Empty.WithDraft(plan).Apply(Target, native);
        Matrix4x4 stored = applied.EditableOverride!.Meshes[0].InverseBindMatrices![1];
        Near(inverseBind, stored);

        Matrix4x4 toGltf = Matrix4x4.CreateRotationX(-MathF.PI / 2);
        Matrix4x4 nativeGlobal = applied.ReadPresentationBoneTransforms(0, 0, null, 0, null)[1];
        Vector3 expected = Vector3.Transform(mesh.Vertices[0].Position, inverseBind * Matrix4x4.Transpose(toGltf));
        expected = Vector3.Transform(expected, nativeGlobal);
        Near(expected, applied.Pose(0, 0)[0]);
    }

    [Fact]
    public void BulkSelectionCannotApproveARestRotationChange()
    {
        ModelBrowserController controller = new([], () => { }, (_, _) => { }, (_, _) => { });
        controller.AddAsset(new("geometry", "Edited geometry", "Geometry", false) { RequiresExplicitSelection = true });
        controller.AddAsset(new("spring", "Spring Bones", "Spring Bones", false));
        controller.SelectAssets(visibleOnly: false);
        controller.ToggleGroup("Geometry");
        Assert.Equal("spring", Assert.Single(controller.SelectedAssets));
        controller.ToggleAsset("geometry");
        Assert.Contains("geometry", controller.SelectedAssets);
    }

    private static byte[] LinkedSpringGlb()
    {
        EditableModel stock = ModelExchange.FromField(Native());
        ModelAssetObject geometry = new(Target, "original", "", Target, stock);
        ModelAssetObject alias = new("field/sample/1", "original", "", Target, stock, GeometrySelected: false);
        byte[] glb = ModelAssetExchange.ExportGlb(new([geometry, alias], []));
        int length = BinaryPrimitives.ReadInt32LittleEndian(glb.AsSpan(12));
        JsonObject root = JsonNode.Parse(glb.AsSpan(20, length))!.AsObject();
        JsonArray nodes = root["nodes"]!.AsArray();
        int Joint(int native) => Enumerable.Range(0, nodes.Count).Single(index => nodes[index]?["extras"]?["FF8_bone_index"]?.GetValue<int>() == native);
        root["extensionsUsed"] = new JsonArray("VRMC_springBone");
        root["extensions"] = new JsonObject
        {
            ["VRMC_springBone"] = new JsonObject
            {
                ["specVersion"] = "1.0",
                ["springs"] = new JsonArray(new JsonObject
                {
                    ["joints"] = new JsonArray(new JsonObject { ["node"] = Joint(1) }, new JsonObject { ["node"] = Joint(2) })
                })
            }
        };
        byte[] json = Encoding.UTF8.GetBytes(root.ToJsonString());
        int aligned = (json.Length + 3) & ~3;
        byte[] updated = new byte[glb.Length - length + aligned];
        glb.AsSpan(0, 20).CopyTo(updated);
        BinaryPrimitives.WriteInt32LittleEndian(updated.AsSpan(8), updated.Length);
        BinaryPrimitives.WriteInt32LittleEndian(updated.AsSpan(12), aligned);
        json.CopyTo(updated.AsSpan(20));
        updated.AsSpan(20 + json.Length, aligned - json.Length).Fill((byte)' ');
        glb.AsSpan(20 + length).CopyTo(updated.AsSpan(20 + aligned));
        return updated;
    }

    private static FieldModel Native()
    {
        ModelFace face = new([0, 1, 2], [Vector2.Zero, Vector2.Zero, Vector2.Zero], 0, false);
        AnimationFrame neutral = new(Vector3.Zero, [Vector3.Zero, Vector3.Zero, Vector3.Zero]);
        AnimationFrame moved = new(new(2, -3, 5), [new(0.35f, 0.5f, -0.4f), new(0.2f, -0.2f, 0.2f), Vector3.Zero]);
        return new("sample", [new(-1, 0), new(0, 10), new(1, 8)], [new(new(3, 0, 0), 1), new(new(0, 3, 0), 1), new(new(0, 0, 8), 1)], [face], [new PixelImage(1, 1)], [new([neutral, moved]), new([neutral, moved])]) { ControlBones = new(2, -1, -1, 0) };
    }

    private sealed class TemporaryModelPackage : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("field-model-import-").FullName;

        public void Dispose()
        {
            Directory.Delete(Path, true);
        }
    }

    private static Vector4 Pack(Quaternion value) => new(value.X, value.Y, value.Z, value.W);

    private static void Near(Matrix4x4 expected, Matrix4x4 actual)
    {
        Near(expected.Translation, actual.Translation);
        Near(Vector3.TransformNormal(Vector3.UnitX, expected), Vector3.TransformNormal(Vector3.UnitX, actual));
        Near(Vector3.TransformNormal(Vector3.UnitY, expected), Vector3.TransformNormal(Vector3.UnitY, actual));
        Near(Vector3.TransformNormal(Vector3.UnitZ, expected), Vector3.TransformNormal(Vector3.UnitZ, actual));
    }

    private static void Near(Vector3 expected, Vector3 actual)
    {
        Assert.True(Vector3.Distance(expected, actual) < 0.001f, $"Expected {expected}, got {actual}.");
    }
}
