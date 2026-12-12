using System.Numerics;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class InstalledFieldAccessoryRigTests(ITestOutputHelper output)
{
    [Fact]
    public void CardiganSidesFollowTheNativeActorAndMoveSeparatelyInTheFieldAndAuthorPreview()
    {
        string? configured = Environment.GetEnvironmentVariable("MEMORIA_FF8_FIELD_RIG_STATE");
        string checkpoint = string.IsNullOrWhiteSpace(configured) ? TestResources.FixturePath("field-rig-presentation") : Path.GetFullPath(configured);
        Assert.SkipUnless(File.Exists(checkpoint), "The configured standalone field rig save must contain a visible d024 actor.");
        string directory = TestResources.GameDirectory;
        using GameWorld originalWorld = new(new GameSession(PlayerStateLoader.Load(checkpoint, directory)), directory);
        Assert.True(originalWorld.EnsureField());
        FieldAssets field = Assert.IsType<FieldAssets>(originalWorld.Field);
        ActorVisual actor = Assert.Single(originalWorld.Events.Actors.Select(originalWorld.CreateVisual), actor => actor.Visible && (uint)actor.ModelId < field.Models.Count && field.Models[actor.ModelId].MainCharacterSourceId == "d024");
        FieldModel native = field.Models[actor.ModelId];
        EditableModel stock = ModelExchange.FromField(native);
        string target = $"field/{field.Name}/{actor.ModelId}";
        ModelModInstallPlan plan = CardiganPlan(target, stock);
        DirectoryInfo temp = Directory.CreateTempSubdirectory("field-accessories-");
        try
        {
            string mods = Path.Combine(temp.FullName, "Mods");
            string packages = Path.Combine(mods, "Memoria");
            string package = Path.Combine(packages, "Cardigan");
            ModelModInstaller.Install(packages, package, plan);
            File.WriteAllText(Path.Combine(package, "mod.ini"), "enabled = 1");
            using GameResourceHost host = new(directory, temp.FullName, watch: false, modsDirectory: mods);
            FieldModel selected = host.Apply(target, native);
            Assert.Equal(3, selected.EditableOverride?.ImportTarget?.Version);
            Assert.Equal(2, selected.SpringBones.Count);
            Assert.Equal(native.Bones.Count + 2, selected.GetSpringBoneParents().Length);
            CheckHeldPose(selected, actor);
            CheckAuthorPreview(native, stock, selected);

            GameResourceHost.ModelPublication geometryOnly = new(host.ModelMods, FieldSpringBoneMods.Empty);
            using GameWorld fixedCloth = OpenWorld(geometryOnly);
            using GameWorld springCloth = OpenWorld(host);
            FieldModel liveModel = springCloth.Field!.Models[actor.ModelId];
            Assert.Equal(2, liveModel.SpringBones.Count);
            long startFrame = originalWorld.Events.Frame;
            originalWorld.CommitFieldPresentation();
            HashSet<(int Slot, float Phase)> livePhases = [];
            int changedPixels = 0;
            int changedMidpointPixels = 0;
            for (int tick = 0; tick < 48; tick++)
            {
                PlayerAction action = tick < 24 ? new(PlayerActionKind.Wait, WaitWhilePlayable: true) : new(PlayerActionKind.Move, Vertical: -1);
                foreach (GameWorld world in new[] { originalWorld, fixedCloth, springCloth })
                {
                    PlayerActionResult result = world.Apply(action);
                    Assert.True(result.Accepted, result.Detail);
                    Assert.Null(world.Events.LastFault);
                    world.CommitFieldPresentation();
                }
                Assert.Equal(originalWorld.Events.Frame, springCloth.Events.Frame);
                Assert.Equal(fixedCloth.Events.Frame, springCloth.Events.Frame);
                ActorVisual stockActor = originalWorld.CreateVisual(originalWorld.Events.Actors[actor.ObjectId]);
                ActorVisual modActor = springCloth.CreateVisual(springCloth.Events.Actors[actor.ObjectId]);
                Assert.Equal(actor.ModelId, modActor.ModelId);
                Assert.Equal(stockActor.AnimationId, modActor.AnimationId);
                Assert.Equal(stockActor.AnimationFrame, modActor.AnimationFrame);
                Assert.Equal(stockActor.FirstControlRotation, modActor.FirstControlRotation);
                Assert.Equal(stockActor.ModelToField(), modActor.ModelToField());
                livePhases.Add((modActor.AnimationId, modActor.AnimationFrame));
                Matrix4x4[] stockBones = native.ReadPresentationBoneTransforms(stockActor.AnimationId, stockActor.AnimationFrame, stockActor.FirstControlRotation, stockActor.RootTranslationZ, null);
                Matrix4x4[] modBones = liveModel.ReadPresentationBoneTransforms(modActor.AnimationId, modActor.AnimationFrame, modActor.FirstControlRotation, modActor.RootTranslationZ, null);
                Assert.Equal(stockBones, modBones[..stockBones.Length]);
                if (tick is 0 or 7 or 15 or 23)
                {
                    changedPixels = Math.Max(changedPixels, ChangedFieldPixels(1));
                    changedMidpointPixels = Math.Max(changedMidpointPixels, ChangedFieldPixels(0.5f));
                }
                if (tick == 23 && (OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("MEMORIA_FF8_GRAPHICS_HOST_TEST") == "1"))
                {
                    using GpuTestDevice device = new();
                    using GpuTriangleRenderer backend = new(device.Device);
                    fixedCloth.Render(TimeSpan.Zero, triangleRenderer: backend);
                    var fixedPixels = GpuTestDevice.Read(backend.Target);
                    springCloth.Render(TimeSpan.Zero, triangleRenderer: backend);
                    var springPixels = GpuTestDevice.Read(backend.Target);
                    int gpuChange = fixedPixels.Zip(springPixels).Count(pair => pair.First != pair.Second);
                    output.WriteLine($"Field GPU readback changed {gpuChange} pixels.");
                    Assert.True(gpuChange > 0);
                }
            }
            output.WriteLine($"{target}, actor {actor.ObjectId}, frames {startFrame}–{springCloth.Events.Frame}, native actions {string.Join(',', livePhases.Select(sample => sample.Slot).Distinct())}, {livePhases.Count} action/phase samples, maximum changed pixels at endpoint {changedPixels} and midpoint {changedMidpointPixels}.");
            Assert.True(livePhases.Count > 1, "Rinoa must advance a native field action.");
            Assert.True(changedPixels > 0, "Enabling the springs must move visible cloth in the committed field image.");
            Assert.True(changedMidpointPixels > 0, "An interpolated field image must also show the independently skinned cloth.");

            GameWorld OpenWorld(IModelOverrideSource overrides)
            {
                GameSession session = new(PlayerStateLoader.Load(checkpoint, directory, resources: host.Resources, modelOverrides: overrides));
                GameWorld world = new(session, directory, resources: host.Resources, modelOverrides: overrides);
                Assert.True(world.EnsureField());
                world.SetRenderSize(640, 448);
                world.CommitFieldPresentation();
                return world;
            }

            int ChangedFieldPixels(float fraction)
            {
                byte[] left = fixedCloth.Render(TimeSpan.Zero, fieldInterpolation: fraction, smoothFieldAnimation: true);
                byte[] right = springCloth.Render(TimeSpan.Zero, fieldInterpolation: fraction, smoothFieldAnimation: true);
                return CountChangedPixels(left, right);
            }
        }
        finally
        {
            temp.Delete(true);
        }
    }

    private void CheckHeldPose(FieldModel model, ActorVisual actor)
    {
        Assert.Null(model.SpringSurface);
        Assert.All(model.SpringBones, joint => Assert.Empty(joint.Colliders));
        FieldSpringBoneJoint[] joints = model.SpringBones.Select(joint => joint with { WorldGravity = Vector3.Zero }).ToArray();
        FieldSpringBoneSimulation simulation = new(model.GetSpringBoneParents(), joints);
        Matrix4x4[] animated = model.ReadPresentationBoneTransforms(actor.AnimationId, actor.AnimationFrame, actor.FirstControlRotation, actor.RootTranslationZ, actor.AnimationBlend);
        Vector3[] neutral = model.PosePresentationBones(animated, actor.SkinTranslations);
        float maxTipError = 0;
        float maxMeshError = 0;
        for (int tick = 0; tick < 30; tick++)
        {
            Matrix4x4[] simulated = simulation.Step(animated, actor.ModelToField(), 1f / EventEngine.SimulationFps);
            foreach (FieldSpringBoneJoint joint in joints)
            {
                Vector3 expected = Vector3.Transform(joint.LocalTail, animated[joint.Bone]);
                Vector3 actual = Vector3.Transform(joint.LocalTail, simulated[joint.Bone]);
                maxTipError = Math.Max(maxTipError, Vector3.Distance(expected, actual));
            }
            Vector3[] posed = model.PoseSpringPresentationBones(simulated, actor.SkinTranslations);
            for (int i = 0; i < posed.Length; i++)
            {
                maxMeshError = Math.Max(maxMeshError, Vector3.Distance(neutral[i], posed[i]));
            }
        }
        output.WriteLine($"Held slot {actor.AnimationId} phase {actor.AnimationFrame}, zero gravity, no contacts, 30 callbacks. Maximum tip drift {maxTipError:G9}, mesh drift {maxMeshError:G9} native units.");
        Assert.True(maxTipError < 0.002f);
        Assert.True(maxMeshError < 0.002f);
    }

    private static ModelModInstallPlan CardiganPlan(string target, EditableModel stock)
    {
        int left = stock.Bones.Count;
        int right = left + 1;
        EditableBone[] bones = [.. stock.Bones, new("Cardigan.Left", 18, new(0, 0, -16), Quaternion.Identity, Vector3.One), new("Cardigan.Right", 18, new(0, 0, 16), Quaternion.Identity, Vector3.One)];
        EditableMesh[] meshes = stock.Meshes.Select(mesh => mesh with
        {
            Vertices = mesh.Vertices.Select(vertex => vertex.Joints.X == 18 ? vertex with { Joints = new(vertex.Position.Z < 0 ? left : right, 0, 0, 0) } : vertex).ToArray()
        }).ToArray();
        EditableModel geometry = stock with { Bones = bones, Meshes = meshes, Animations = [] };
        EditableBone[] springNodes = [.. bones, new("Cardigan.Left.Tip", left, new(0, -60, 0), Quaternion.Identity, Vector3.One, false), new("Cardigan.Right.Tip", right, new(0, -60, 0), Quaternion.Identity, Vector3.One, false)];
        VrmSpring[] chains = [Chain(left, right + 1, -Vector3.UnitX), Chain(right, right + 2, Vector3.UnitX)];
        FieldSpringBoneAsset physics = new(springNodes, new([], [], chains), null, false, false);
        return ModelModInstaller.Plan([new(target, geometry, true, [])], [new(target, physics)]);

        static VrmSpring Chain(int joint, int tip, Vector3 force)
        {
            return new(null, [new(joint, 0, 8, 240, force, 0.6f), new(tip, 0, 1, 0, Vector3.Zero, 1)], []);
        }
    }

    private void CheckAuthorPreview(FieldModel native, EditableModel stock, FieldModel model)
    {
        FieldModelAuthorPreview preview = new(model);
        int slot = Enumerable.Range(0, native.Animations.Count).First(slot => native.Animations[slot].Frames.Count > 1);
        int frames = native.Animations[slot].Frames.Count;
        ModelPreviewCamera camera = new();
        int left = model.EditableOverride!.Bones.ToList().FindIndex(bone => bone.Name == "Cardigan.Left");
        int right = model.EditableOverride.Bones.ToList().FindIndex(bone => bone.Name == "Cardigan.Right");
        Assert.Contains(model.SpringBones, joint => joint.Bone == left);
        Assert.Contains(model.SpringBones, joint => joint.Bone == right);
        Vector3[] displacement = new Vector3[2];
        EditableVertex[] weights = model.EditableOverride.Meshes.SelectMany(mesh => mesh.Vertices).ToArray();
        int changedPixels = 0;
        for (int tick = 0; tick < 16; tick++)
        {
            float phase = (tick + 0.5f) % frames;
            ActorVisual actor = preview.Sample(slot, phase, loop: true, elapsed: tick / 30f);
            ActorVisual rigid = actor with { SpringBones = null };
            FieldSpringBoneVisual springs = Assert.IsType<FieldSpringBoneVisual>(actor.SpringBones);
            Matrix4x4[] animated = model.ReadPresentationBoneTransforms(slot, phase, null, 0, actor.AnimationBlend);
            Matrix4x4[] expected = native.ReadPresentationBoneTransforms(slot, phase, null, 0, actor.AnimationBlend);
            Matrix4x4[] simulated = springs.Simulation.Pose(animated, actor.ModelToField(), springs.Current, springs.Current, 1);
            for (int bone = 0; bone < expected.Length; bone++)
            {
                Assert.Equal(expected[bone], animated[bone]);
                Assert.Equal(expected[bone], simulated[bone]);
            }
            Vector3[] body = ModelExchange.PoseWithTransforms(stock, expected.Select(ModelExchange.ConvertTransform).ToArray()).SelectMany(mesh => mesh).Select(ModelExchange.ToNative).ToArray();
            Vector3[] neutral = model.PosePresentationBones(animated, null);
            Vector3[] posed = model.PoseSpringPresentationBones(simulated, null);
            Assert.Equal(body.Length, weights.Length);
            for (int i = 0; i < body.Length; i++)
            {
                Assert.True(Vector3.Distance(body[i], neutral[i]) < 0.002f);
                int joint = (int)weights[i].Joints.X;
                Vector3 delta = posed[i] - neutral[i];
                if (joint == left || joint == right)
                {
                    int side = joint == left ? 0 : 1;
                    if (delta.LengthSquared() > displacement[side].LengthSquared())
                    {
                        displacement[side] = delta;
                    }
                }
                else
                {
                    Assert.True(delta.Length() < 0.002f);
                }
            }
            if (tick == 15)
            {
                byte[] fixedPixels = ModelPreviewRenderer.RenderFieldActor(null, model, camera, rigid, preview.Bounds, 320, 224);
                byte[] springPixels = ModelPreviewRenderer.RenderFieldActor(null, model, camera, actor, preview.Bounds, 320, 224);
                changedPixels = CountChangedPixels(fixedPixels, springPixels);
            }
        }
        output.WriteLine($"Native preview slot {slot}, cardigan left/right travel {displacement[0].Length():F2}/{displacement[1].Length():F2}, {changedPixels} changed pixels.");
        Assert.All(displacement, vector => Assert.True(vector.Length() > 1));
        Assert.True(Vector3.Distance(displacement[0], displacement[1]) > 1);
        Assert.True(changedPixels > 0, "The author preview must render the simulated cloth.");
    }

    private static int CountChangedPixels(byte[] left, byte[] right)
    {
        Assert.Equal(left.Length, right.Length);
        int changed = 0;
        for (int i = 0; i < left.Length; i += 4)
        {
            if (!left.AsSpan(i, 4).SequenceEqual(right.AsSpan(i, 4)))
            {
                changed++;
            }
        }
        return changed;
    }
}
