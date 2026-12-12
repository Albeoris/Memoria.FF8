using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class InstalledFieldVisualBindingTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("reparented")]
    [InlineData("humanoid")]
    [InlineData("creature")]
    [InlineData("prop")]
    public void PlainGlbSurvivesPublicationRestoreAndActualFieldDrawing(string kind)
    {
        string? configured = Environment.GetEnvironmentVariable("MEMORIA_FF8_FIELD_RIG_STATE");
        string checkpoint = string.IsNullOrWhiteSpace(configured) ? TestResources.FixturePath("field-rig-presentation") : Path.GetFullPath(configured);
        Assert.SkipUnless(File.Exists(checkpoint), "Configure a standalone field save with a visible d024 actor.");
        string directory = TestResources.GameDirectory;
        using GameWorld stock = new(new GameSession(PlayerStateLoader.Load(checkpoint, directory)), directory);
        Assert.True(stock.EnsureField());
        FieldAssets field = stock.Field!;
        ActorVisual actor = Assert.Single(stock.Events.Actors.Select(stock.CreateVisual), actor => actor.Visible && (uint)actor.ModelId < field.Models.Count && field.Models[actor.ModelId].MainCharacterSourceId == "d024");
        FieldModel native = field.Models[actor.ModelId];
        EditableModel original = ModelExchange.FromField(native);
        string target = $"field/{field.Name}/{actor.ModelId}";
        int head = Enumerable.Range(0, original.Bones.Count).Single(index => original.Bones[index].SemanticId == "head");
        byte[] source = PlainGlb(kind, head);
        EditableModel imported = ModelAssetExchange.ImportVisual(source, "field");
        ModelVisualMapping mapping = ModelAssetExchange.SuggestVisualMapping(original, imported);
        if (kind == "creature")
        {
            string key = ModelAssetExchange.VisualClipKey(imported, 0)!;
            mapping = mapping with { Slots = Enumerable.Range(0, native.Animations.Count).Select(slot => new ModelVisualSlotMap(slot, key)).ToArray() };
        }
        if (kind == "humanoid")
        {
            Assert.Contains(mapping.Joints, joint => joint.NativeBone == head && joint.VisualKey == "semantic:head");
        }
        if (kind == "reparented")
        {
            Assert.NotEqual(0, native.Bones[head].Parent);
            Assert.Contains(mapping.Joints, joint => joint.NativeBone == head);
            Assert.True(mapping.Joints.Count < native.Bones.Count);
        }
        if (kind == "prop")
        {
            Assert.True(mapping.Static);
        }
        ModelModInstallPlan plan = ModelModInstaller.Plan([new ModelModReplacement(target, imported, true, []) { VisualMapping = mapping }]);
        DirectoryInfo temp = Directory.CreateTempSubdirectory("field-visual-");
        try
        {
            string mods = Path.Combine(temp.FullName, "Mods");
            string packages = Path.Combine(mods, "Memoria");
            string package = Path.Combine(packages, "Visual");
            Directory.CreateDirectory(packages);
            using GameResourceHost host = new(directory, temp.FullName, watch: false, modLocations: new(mods, [mods], mods, mods));
            ModelModInstaller.Install(packages, package, plan);
            File.WriteAllText(Path.Combine(package, "mod.ini"), "enabled = 1");
            host.Mods.Refresh();
            Assert.True(host.Pump(force: true), string.Join(Environment.NewLine, host.Mods.Diagnostics));
            using GameWorld live = new(new GameSession(PlayerStateLoader.Load(checkpoint, directory, resources: host.Resources, modelOverrides: host)), directory, resources: host.Resources, modelOverrides: host);
            Assert.True(live.EnsureField());
            live.SetRenderSize(640, 448);
            FieldModel effective = live.Field!.Models[actor.ModelId];
            Assert.NotNull(effective.VisualRig);
            Assert.Equal(4, effective.EditableOverride!.ImportTarget!.Version);
            FieldModelAuthorPreview preview = new(effective);
            long first = live.Events.Frame;
            int previewPixels = 0;
            Vector3? firstSpan = null;
            float spanTravel = 0;
            for (int tick = 0; tick < 48; tick++)
            {
                PlayerAction action = tick < 24 ? new(PlayerActionKind.Wait, WaitWhilePlayable: true) : new(PlayerActionKind.Move, Vertical: -1);
                foreach (GameWorld world in new[] { stock, live })
                {
                    PlayerActionResult result = world.Apply(action);
                    Assert.True(result.Accepted, result.Detail);
                    Assert.Null(world.Events.LastFault);
                    world.CommitFieldPresentation();
                }
                ActorVisual before = stock.CreateVisual(stock.Events.Actors[actor.ObjectId]);
                ActorVisual after = live.CreateVisual(live.Events.Actors[actor.ObjectId]);
                Assert.Equal(before.AnimationId, after.AnimationId);
                Assert.Equal(before.AnimationFrame, after.AnimationFrame);
                Assert.Equal(before.ModelToField(), after.ModelToField());
                Assert.Equal(before.FirstControlRotation, after.FirstControlRotation);
                Assert.Equal(native.GetFirstControlBoneAnchor(before.AnimationId, before.AnimationFrame, before.RootTranslationZ, before.FirstControlRotation), effective.GetFirstControlBoneAnchor(after.AnimationId, after.AnimationFrame, after.RootTranslationZ, after.FirstControlRotation));
                ActorVisual author = preview.Sample(after.AnimationId, after.AnimationFrame, loop: true);
                Vector3[] posed = effective.Pose(after.AnimationId, after.AnimationFrame, after.FirstControlRotation, after.RootTranslationZ);
                Vector3 span = posed[3] - posed[0];
                firstSpan ??= span;
                spanTravel = Math.Max(spanTravel, Vector3.Distance(firstSpan.Value, span));
                if (tick == 47)
                {
                    ModelPreviewCamera camera = new();
                    byte[] drawn = ModelPreviewRenderer.RenderFieldActor(null, effective, camera, author, preview.Bounds, 320, 224);
                    byte[] hidden = ModelPreviewRenderer.RenderFieldActor(null, effective, camera, author with { Visible = false }, preview.Bounds, 320, 224);
                    previewPixels = DifferentPixels(drawn, hidden);
                }
            }
            byte[] visible = live.Render(TimeSpan.Zero, rareCardMarkers: false).ToArray();
            live.ApplyDebug(new(DebugSceneTarget.Actor, ActorId: actor.ObjectId, Visible: false));
            live.CommitFieldPresentation();
            int fieldPixels = DifferentPixels(visible, live.Render(TimeSpan.Zero, rareCardMarkers: false));
            output.WriteLine($"{kind}: {target}, actor {actor.ObjectId}, frames {first} to {live.Events.Frame}, {mapping.Joints.Count} joint bindings, {mapping.Slots.Count} slot bindings, {fieldPixels} visible field pixels, {previewPixels} preview pixels, relative tip travel {spanTravel:G6} native units.");
            Assert.True(fieldPixels > 0);
            Assert.True(previewPixels > 0);
            if (kind == "prop")
            {
                Assert.InRange(spanTravel, 0, 0.001f);
                string path = Assert.Single(plan.Files).RelativePath;
                File.WriteAllBytes(Path.Combine(package, path), source[..12]);
                host.Mods.Refresh();
                bool rejected = SpinWait.SpinUntil(() =>
                {
                    Assert.False(host.Pump(force: true));
                    return host.Mods.Diagnostics.Any(issue => issue.Code == "Memoria.InvalidModel" && issue.RelativePath == path);
                }, TimeSpan.FromSeconds(10));
                Assert.True(rejected, string.Join(Environment.NewLine, host.Mods.Diagnostics));
                Assert.NotNull(host.Apply(target, native).VisualRig);
            }
            else
            {
                Assert.True(spanTravel > 0.01f);
            }
        }
        finally
        {
            temp.Delete(true);
        }
    }

    private static int DifferentPixels(byte[] left, byte[] right)
    {
        Assert.Equal(left.Length, right.Length);
        int count = 0;
        for (int offset = 0; offset < left.Length; offset += 4)
        {
            if (!left.AsSpan(offset, 4).SequenceEqual(right.AsSpan(offset, 4)))
            {
                count++;
            }
        }
        return count;
    }

    internal static byte[] PlainGlb(string kind, int nativeHead, float width = 0.45f)
    {
        string rootName = kind == "reparented" ? "bone_0" : "body";
        string tipName = kind == "reparented" ? $"bone_{nativeHead}" : "crest";
        EditableBone[] bones = [new(rootName, -1, Vector3.Zero, Quaternion.Identity, Vector3.One), new(tipName, 0, Vector3.UnitY, Quaternion.Identity, Vector3.One)];
        List<string> roles = ["hips", "spine", "chest", "neck", "head"];
        if (kind == "humanoid")
        {
            List<EditableBone> skeleton = [];
            for (int index = 0; index < roles.Count; index++)
            {
                skeleton.Add(new($"trunk-{index}", index - 1, index == 0 ? Vector3.Zero : Vector3.UnitY * 0.3f, Quaternion.Identity, Vector3.One));
            }
            foreach (string side in new[] { "left", "right" })
            {
                int parent = 2;
                foreach (string role in new[] { "UpperArm", "LowerArm", "Hand" })
                {
                    roles.Add(side + role);
                    skeleton.Add(new($"limb-{skeleton.Count}", parent, Vector3.UnitX * (side == "left" ? 0.3f : -0.3f), Quaternion.Identity, Vector3.One));
                    parent = skeleton.Count - 1;
                }
                parent = 0;
                foreach (string role in new[] { "UpperLeg", "LowerLeg", "Foot" })
                {
                    roles.Add(side + role);
                    skeleton.Add(new($"limb-{skeleton.Count}", parent, new(role == "UpperLeg" ? side == "left" ? 0.12f : -0.12f : 0, -0.3f, 0), Quaternion.Identity, Vector3.One));
                    parent = skeleton.Count - 1;
                }
            }
            bones = skeleton.ToArray();
        }
        Vector3[] points = [new(-width, 0, -0.3f), new(width, 0, -0.3f), new(0, 0, 0.6f), new(0, 1.5f, 0)];
        int tip = kind == "humanoid" ? 4 : 1;
        EditableVertex[] vertices = points.Select((point, index) => new EditableVertex(point, Vector3.UnitZ, Vector2.Zero, new(index == 3 ? tip : 0, 0, 0, 0), Vector4.UnitX, Vector4.One)).ToArray();
        int[] front = [0, 1, 2, 0, 3, 1, 1, 3, 2, 2, 3, 0];
        EditableMesh mesh = new("surface", vertices, [.. front, .. front.Reverse()], -1, Matrix4x4.Identity) { Skinned = kind != "prop" };
        Quaternion tilt = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.9f);
        EditableAnimation clip = new("Flare", [new(1, "rotation", [0, 1], [new(0, 0, 0, 1), new(tilt.X, tilt.Y, tilt.Z, tilt.W)])]);
        EditableModel model = new("visual", "field", kind == "prop" ? [] : bones, [mesh], [], kind == "creature" ? [clip] : [], JsonSerializer.SerializeToElement(new { }));
        byte[] exported = ModelExchange.ExportGlb(model);
        int length = BinaryPrimitives.ReadInt32LittleEndian(exported.AsSpan(12));
        JsonObject document = JsonNode.Parse(exported.AsSpan(20, length))!.AsObject();
        StripMetadata(document);
        document["asset"]!["generator"] = "Field visual test fixture";
        if (kind == "humanoid")
        {
            document["extensionsUsed"] = new JsonArray("VRMC_vrm");
            document["extensions"] = JsonSerializer.SerializeToNode(new { VRMC_vrm = new { specVersion = "1.0", meta = new { name = "Field humanoid", authors = new[] { "Memoria" }, licenseUrl = "https://vrm.dev/licenses/1.0/" }, humanoid = new { humanBones = roles.Index().ToDictionary(pair => pair.Item, pair => new { node = pair.Index }) } } });
        }
        byte[] json = Encoding.UTF8.GetBytes(document.ToJsonString());
        int padded = (json.Length + 3) & ~3;
        byte[] result = new byte[exported.Length - length + padded];
        exported.AsSpan(0, 20).CopyTo(result);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(8), result.Length);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(12), padded);
        result.AsSpan(20, padded).Fill(0x20);
        json.CopyTo(result, 20);
        exported.AsSpan(20 + length).CopyTo(result.AsSpan(20 + padded));
        return result;

        static void StripMetadata(JsonNode node)
        {
            if (node is JsonObject obj)
            {
                obj.Remove("extras");
            }
            foreach (JsonNode child in node is JsonObject properties ? properties.Select(pair => pair.Value).OfType<JsonNode>() : node is JsonArray array ? array.OfType<JsonNode>() : [])
            {
                StripMetadata(child);
            }
        }
    }
}
