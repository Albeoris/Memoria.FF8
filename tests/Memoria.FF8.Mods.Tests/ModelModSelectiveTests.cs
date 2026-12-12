using System.Numerics;
using Memoria.FF8.Assets;
using Albeoris.Games.FF8.Imaging;

namespace Memoria.FF8.Mods.Tests;

public sealed class ModelModSelectiveTests
{
    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void VisualGeometryAndAuthoredClipsComposeWithIndependentGameplaySlots()
    {
        const string address = "battle/test.dat";
        BattleModel battle = Battle();
        EditableModel native = ModelExchange.FromBattle(battle);
        EditableModel visual = native with { Bones = [native.Bones[0] with { Name = "Creature", NativeIndex = -1 }], Animations = [native.Animations[1] with { Name = "Curl" }] };
        ModelVisualMapping mapping = new([new(0, "path:/Creature")], [new(0, null), new(1, "name:Curl"), new(1, "name:Curl", "secondary")]);
        ModelModReplacement geometry = new(address, visual, true, []) { VisualMapping = mapping };
        EditableModel preview = ModelMods.Preview(native, geometry);
        Assert.Equal(4, preview.ImportTarget!.Version);
        ModelModInstallPlan appearance = ModelModInstaller.Plan([geometry]);
        ModelModInstallPlan clips = ModelModInstaller.Plan([new(address, native, false, [new("embedded", 1, ShiftRoot(native.Animations[1], 12))])]);
        ModFile[] files = Files(clips, "motions").Concat(Files(appearance, "creature")).ToArray();
        Assert.True(ModelMods.TryPrepare(new(1, [], files), out ModelMods mods, out var diagnostics), string.Join(Environment.NewLine, diagnostics.Select(issue => issue.Message)));
        EditableModel resolved = mods.Resolve(address, native);
        Assert.Equal("Curl", Assert.Single(resolved.Animations).Name);
        Assert.Equal(12, resolved.NativeClipSource!.Animations[1].Channels.First(channel => channel.Path == "translation").Values[0].X);
        Assert.Equal("secondary", Assert.Single(mods.BattleBanks(address)));
        BattleModel result = mods.Apply(address, battle);
        Assert.NotNull(result.VisualRig);
        Assert.Equal("Curl", Assert.Single(ModelExchange.FromBattle(result).Animations).Name);
        Assert.Same(battle.Bones, result.Bones);
        Assert.Same(battle.Animations[0], result.Animations[0]);
        Assert.NotEqual(battle.Animations[1].Frames[0].Translation, result.Animations[1].Frames[0].Translation);
        Assert.NotNull(mods.ApplyBattleBank(address, "secondary", battle).VisualRig);
        var superseding = ModelModInstaller.Plan([new(address, native, true, [])]);
        Assert.True(ModelMods.TryPrepare(new(2, [], Files(superseding, "stock-style").Concat(files)), out ModelMods shadowed, out _));
        Assert.Empty(shadowed.BattleBanks(address));
        Assert.Same(battle, shadowed.ApplyBattleBank(address, "secondary", battle));
    }

    [Fact]
    public void PackageLocalVisualAndSpringSiblingsInstallWithoutGlobalDestinations()
    {
        EditableModel native = ModelExchange.FromBattle(Battle());
        var plan = ModelModInstaller.Plan([new ModelModReplacement("battle/test.dat", native, true, []) { VisualMapping = new([], [], true) }]);
        byte[] content = Assert.Single(plan.Files).Content;
        plan = new([.. plan.Files, new("visuals/guest.glb", content), new("visuals/guest.springs.glb", [1, 2, 3])]);
        DirectoryInfo temp = Directory.CreateTempSubdirectory("model-visual-package-");
        try
        {
            string package = Path.Combine(temp.FullName, "selected");
            ModelModInstaller.Install(temp.FullName, package, plan);
            Assert.Equal(content, File.ReadAllBytes(Path.Combine(package, "visuals/guest.glb")));
            ModFile[] files = Files(plan, "package").ToArray();
            Assert.True(ModelMods.TryPrepare(new(1, [], files), out ModelMods mods, out var diagnostics));
            Assert.Empty(diagnostics);
            Assert.Single(mods.Variants);
            Assert.True(FieldSpringBoneMods.TryPrepare(new(1, [], files), out _, out var springIssues, mods.Variants));
            Assert.Empty(springIssues);
            Assert.Throws<InvalidDataException>(() => ModelModInstaller.Install(temp.FullName, package, new([new("visuals/../outside.glb", content)])));
        }
        finally
        {
            temp.Delete(true);
        }
    }

    [Theory]
    [InlineData("GLB", true)]
    [InlineData("VRM", false)]
    public void OptionalAuthoredBlenderSceneKeepsShapeKeysAcrossPackaging(string format, bool animated)
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF8_VISUAL_BLENDER_" + format);
        Assert.SkipUnless(File.Exists(path), "Configure a two-mesh Blender scene with the Smile shape key on Body and Badge.");
        byte[] bytes = File.ReadAllBytes(path!);
        EditableModel external = ModelAssetExchange.ImportVisual(bytes, "field");
        Assert.Equal(2, external.Meshes.Count);
        Assert.All(external.Meshes, mesh => Assert.Equal("Smile", Assert.Single(mesh.MorphTargets).Name));
        Assert.All(external.Meshes, mesh => Assert.True(mesh.Skinned));
        int joint = external.Bones.Index().Single(pair => pair.Item.Name == "External Spine").Index;
        string key = ModelAssetExchange.VisualNodeKey(external, joint)!;
        ModelVisualMapping mapping = new([new(0, key)], animated ? [new(0, "name:Raise smile")] : []);
        FieldModel native = new("sample", [new(-1, 1)], [], [], [], [new([new(Vector3.Zero, [Vector3.Zero]), new(Vector3.Zero, [Vector3.Zero])])]);
        ModelModReplacement replacement = new("field/sample/0", external, true, []) { VisualMapping = mapping };
        EditableModel preview = ModelMods.Preview(ModelExchange.FromField(native), replacement);
        Assert.Equal(2, preview.Meshes.Count);
        ModelMods mods = Prepare(ModelModInstaller.Plan([replacement]), "performer");
        EditableModel packed = mods.Resolve("field/sample/0", ModelExchange.FromField(native));
        Assert.Equal(2, packed.Meshes.Count);
        Assert.Equal(key, Assert.Single(packed.ImportTarget!.VisualMapping!.Joints).VisualKey);
        FieldModel bound = mods.Apply("field/sample/0", native);
        Assert.NotNull(bound.VisualRig);
        if (ModelExchange.ReadFieldSpringBoneAsset(bytes, visualAuthoringBasis: true) is { } springs)
        {
            IReadOnlyList<FieldSpringBoneJoint> before = springs.Bind(bound);
            Assert.NotEmpty(before);
            byte[] combined = ModelExchange.ExportVisualGlb(packed, springs);
            EditableModel visual = ModelAssetExchange.ImportVisual(combined, "field");
            FieldSpringBoneAsset embedded = ModelExchange.ReadFieldSpringBoneAsset(combined)!;
            FieldModel reimported = FieldVisualRig.Bind(native, visual, visual.ImportTarget!.VisualMapping!.Resolve(visual));
            IReadOnlyList<FieldSpringBoneJoint> after = embedded.Bind(reimported);
            Assert.Equal(before.Select(joint => joint.Bone), after.Select(joint => joint.Bone));
            Assert.Equal(before.Select(joint => joint.LocalTail), after.Select(joint => joint.LocalTail));
        }
        if (animated)
        {
            var clip = Assert.Single(packed.Animations);
            Assert.NotEmpty(clip.MorphChannels);
            int face = packed.Meshes.Index().Single(pair => pair.Item.Name == "Body").Index;
            Vector3[] start = ModelExchange.Pose(packed, 0, 0)[face];
            Vector3[] end = ModelExchange.Pose(packed, 0, clip.Duration)[face];
            Assert.Contains(start.Zip(end), pair => Vector3.Distance(pair.First, pair.Second) > 0.49f);
        }
    }

    [Fact]
    public void OneClipUpdatesGameplayTracksAndLeavesOtherSlotsAndGeometry()
    {
        BattleModel original = Battle();
        EditableModel editable = ModelExchange.FromBattle(original);
        EditableAnimation changed = ShiftRoot(editable.Animations[1], 5);
        ModelModInstallPlan plan = ModelModInstaller.Plan([new("battle/test.dat", editable, false, [new("embedded", 1, changed)])]);
        ModelMods mods = Prepare(plan, "first");
        BattleModel result = mods.Apply("battle/test.dat", original);
        Assert.Equal(2, result.Animations.Count);
        Assert.Same(original.Animations[0], result.Animations[0]);
        Assert.Same(original.Bones, result.Bones);
        Assert.Equal(editable.Meshes.Count, result.EditableOverride!.Meshes.Count);
        Assert.NotEqual(original.Animations[1].Frames[0].Translation, result.Animations[1].Frames[0].Translation);
        Assert.Equal(changed.Channels[0].Values[0], result.EditableOverride.Animations[1].Channels[0].Values[0]);
        Assert.Single(plan.Files);
        Assert.Empty(ModelExchange.ImportGlb(plan.Files[0].Content, allowBoneCountChange: true).Model.Meshes);
    }

    [Fact]
    public void GeometryOnlyPreservesAllClipsAndNativeRig()
    {
        BattleModel original = Battle();
        EditableModel editable = ModelExchange.FromBattle(original);
        EditableMesh changed = editable.Meshes[0] with { Vertices = editable.Meshes[0].Vertices.Select(vertex => vertex with { Position = vertex.Position * 2 }).ToArray() };
        ModelMods mods = Prepare(ModelModInstaller.Plan([new("battle/test.dat", editable with { Meshes = [changed] }, true, [])]), "first");
        BattleModel result = mods.Apply("battle/test.dat", original);
        Assert.Same(original.Bones, result.Bones);
        Assert.Same(original.Animations[0], result.Animations[0]);
        Assert.Same(original.Animations[1], result.Animations[1]);
        Assert.Equal(changed.Vertices[1].Position, result.EditableOverride!.Meshes[0].Vertices[1].Position);
    }

    [Fact]
    public void PrecedenceResolvesEachClipSeparatelyAndSpecificProviderIsInspectable()
    {
        EditableModel editable = ModelExchange.FromBattle(Battle());
        ModelModInstallPlan high = ModelModInstaller.Plan([new("battle/test.dat", editable, false, [new("embedded", 1, ShiftRoot(editable.Animations[1], 7))])]);
        ModelModInstallPlan low = ModelModInstaller.Plan([new("battle/test.dat", editable, false, [new("embedded", 0, ShiftRoot(editable.Animations[0], 3)), new("embedded", 1, ShiftRoot(editable.Animations[1], 4))])]);
        ModFile[] files = Files(high, "high").Concat(Files(low, "low")).ToArray();
        Assert.True(ModelMods.TryPrepare(new(1, [], files), out ModelMods mods, out _));
        EditableModel resolved = mods.Resolve("battle/test.dat", editable);
        Assert.Equal(3, resolved.Animations[0].Channels[0].Values[0].X);
        Assert.Equal(7, resolved.Animations[1].Channels[0].Values[0].X);
        Assert.Equal(4, mods.Resolve("battle/test.dat", editable, "low").Animations[1].Channels[0].Values[0].X);
    }

    [Fact]
    public void DuplicateTargetsAndRigChangesAreRejected()
    {
        EditableModel model = ModelExchange.FromBattle(Battle());
        ModelModReplacement replacement = new("battle/test.dat", model, true, []);
        Assert.Throws<InvalidDataException>(() => ModelModInstaller.Plan([replacement, replacement]));
        ModelMods mods = Prepare(ModelModInstaller.Plan([replacement with { Model = model with { Bones = [model.Bones[0] with { Translation = Vector3.One }] } }]), "first");
        Assert.Throws<NotSupportedException>(() => mods.Resolve("battle/test.dat", model));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InstallPreservesSettingsAndUnselectedFilesAndRollsBackOnFailure(bool externalDestination)
    {
        string temporary = Path.Combine(Path.GetTempPath(), "Memoria.ModelInstall", Guid.NewGuid().ToString("N"));
        string allowed = Path.Combine(temporary, "Mods", "Memoria");
        string destination = externalDestination ? Path.Combine(temporary, "Exports", "Nested", "Sample") : Path.Combine(allowed, "Sample");
        try
        {
            Directory.CreateDirectory(destination);
            string settings = Path.Combine(destination, "mod.ini");
            File.WriteAllText(settings, "enabled=0\npriority=3\n");
            string unrelated = Path.Combine(destination, "unrelated.txt");
            File.WriteAllText(unrelated, "retained");
            EditableModel model = ModelExchange.FromBattle(Battle());
            ModelModInstallPlan plan = ModelModInstaller.Plan([new("battle/test.dat", model, true, [new("embedded", 1, model.Animations[1])])]);
            Assert.Empty(plan.GetConflicts(allowed, destination));
            ModelModInstaller.Install(allowed, destination, plan);
            Assert.Equal(plan.Files.Count, plan.GetConflicts(allowed, destination).Count);
            if (externalDestination)
            {
                Assert.False(Directory.Exists(allowed));
            }
            Assert.Empty(Directory.EnumerateDirectories(destination, ".model-stage-*"));
            byte[] old = File.ReadAllBytes(Path.Combine(destination, plan.Files[0].RelativePath));
            string failure = Path.Combine(destination, plan.Files[1].RelativePath);
            File.Delete(failure);
            Directory.CreateDirectory(failure);
            Exception? failureException = Record.Exception(() => ModelModInstaller.Install(allowed, destination, plan));
            Assert.True(failureException is IOException or UnauthorizedAccessException);
            Assert.Equal(old, File.ReadAllBytes(Path.Combine(destination, plan.Files[0].RelativePath)));
            Assert.Equal("enabled=0\npriority=3\n", File.ReadAllText(settings));
            Assert.Equal("retained", File.ReadAllText(unrelated));
            Assert.Empty(Directory.EnumerateDirectories(destination, ".model-stage-*"));
            ModelModInstallPlan escaping = new([new("models/../../escaped.glb", plan.Files[0].Content)]);
            Assert.Throws<InvalidDataException>(() => ModelModInstaller.Install(allowed, destination, escaping));
            Assert.False(File.Exists(Path.Combine(temporary, "escaped.glb")));
        }
        finally
        {
            if (Directory.Exists(temporary))
            {
                Directory.Delete(temporary, true);
            }
        }
    }

    private static ModelMods Prepare(ModelModInstallPlan plan, string package)
    {
        Assert.True(ModelMods.TryPrepare(new(1, [], Files(plan, package)), out ModelMods mods, out var diagnostics), string.Join("; ", diagnostics.Select(item => item.Message)));
        return mods;
    }

    private static IEnumerable<ModFile> Files(ModelModInstallPlan plan, string package) => plan.Files.Select(output => new ModFile(package, ModFormat.Memoria, output.RelativePath, 1, () => output.Content));
    private static EditableAnimation ShiftRoot(EditableAnimation animation, float x) => animation with { Channels = animation.Channels.Select(channel => channel.Path == "translation" ? channel with { Values = channel.Values.Select(value => value with { X = x }).ToArray() } : channel).ToArray() };

    private static BattleModel Battle()
    {
        BattlePose pose = new(Vector3.Zero, [Vector3.Zero], [Vector3.One]);
        BattleMesh mesh = new([new(Vector3.Zero, 0), new(Vector3.UnitX, 0), new(Vector3.UnitY, 0)], [new([0, 1, 2], [Vector2.Zero, Vector2.Zero, Vector2.Zero], 0, new(255, 255, 255, 255)) { NativeMaterial = new(128, 0, [Vector2.Zero, Vector2.Zero, Vector2.Zero]), NativePolygon = System.Collections.Immutable.ImmutableArray.CreateRange(new byte[16]) }]);
        return new("test.dat", [new(-1, 0)], [mesh], [new PixelImage(1, 1)], [new([pose]), new([pose, pose])], 1);
    }
}
