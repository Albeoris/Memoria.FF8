using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff7FieldAppearanceMatrixTests
{
    [Theory]
    [InlineData("ancnt1", 0, 0)]
    [InlineData("ancnt1", 1, 1)]
    [InlineData("ancnt1", 2, 2)]
    [InlineData("ancnt1", 3, 8)]
    [InlineData("ancnt1", 4, 3)]
    [InlineData("ancnt1", 5, 7)]
    [InlineData("ancnt1", 6, 5)]
    [InlineData("ancnt1", 7, 6)]
    [InlineData("ancnt1", 8, 4)]
    [InlineData("elm", 4, 4)]
    [InlineData("fship_12", 0, 0)]
    [InlineData("fship_12", 2, 2)]
    public void EveryStandardStoryRigAndWitnessedVariantsRenderEveryDonorsNativeGaits(string fieldName, int story, int modelIndex)
    {
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8 = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(ff7) || string.IsNullOrWhiteSpace(ff8), "Selected installed resources are required.");
        using GameAssets assets = new(ff8!);
        Ff7Installation installation = Ff7Installation.Discover(ff7!);
        Ff7FieldResources field = Ff7FieldResources.Load(installation, fieldName);
        PcFieldModelDescriptor descriptor = field.Models.Models[modelIndex];
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.CharacterArchive).Path);
        Ff7FieldModelResources original = Ff7FieldModelResources.Load(archive, descriptor with { Animations = descriptor.Animations.Take(3).ToArray() });
        Ff7FieldAnatomy source = Ff7FieldAnatomy.Resolve(original.Hierarchy);
        bool feetHaveMeshes = source.Feet.All(name => original.Geometry.Any(part => original.Hierarchy.Bones[part.BoneIndex].Name.Equals(name, StringComparison.OrdinalIgnoreCase) && part.Polygon.Vertices.Count > 0));
        PcFieldCamera front = new(Vector3.UnitX * 4096, -Vector3.UnitZ * 4096, Vector3.UnitY * 4096, 0, new(0, 70, 430), 0, 300);
        PcFieldCamera rear = front with { AxisX = -front.AxisX, AxisZ = -front.AxisZ };
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        Dictionary<int, Ff7FieldModelResources> models = new() { [modelIndex] = original };
        string[] moveAliases = [descriptor.Animations[0], "walk-alias.a", "run-alias.a"];
        PcFieldModelDescriptor aliasedDescriptor = descriptor with { Animations = moveAliases };
        Ff7FieldModelResources aliased = original with
        {
            Animations = new Dictionary<string, PcFieldAnimation>(StringComparer.OrdinalIgnoreCase)
            {
                [Path.ChangeExtension(moveAliases[0], ".a")] = original.Animations[Path.ChangeExtension(descriptor.Animations[0], ".a")],
                [moveAliases[1]] = original.Animations[Path.ChangeExtension(descriptor.Animations[1], ".a")],
                [moveAliases[2]] = original.Animations[Path.ChangeExtension(descriptor.Animations[2], ".a")]
            }
        };

        foreach (Ff8FieldAnatomy anatomy in Ff8FieldAnatomy.Profiles)
        {
            string[] address = anatomy.Source.Split('/');
            ModelCatalogEntry entry = assets.GetFieldModelSource(address[1], int.Parse(address[2], System.Globalization.CultureInfo.InvariantCulture));
            FieldModel target = CrossWorldSpringPackages.Apply(anatomy, entry, assets.LoadFieldModelSource(entry));
            bool[] springInfluence = new bool[target.Bones.Count];
            foreach (int bone in target.SpringBones.Select(joint => joint.Bone))
            {
                springInfluence[bone] = true;
            }
            for (int bone = 0; bone < springInfluence.Length; bone++)
            {
                int parent = target.Bones[bone].Parent;
                if (parent >= 0)
                {
                    springInfluence[bone] |= springInfluence[parent];
                }
            }
            Ff7AppearanceCalibration calibration = Ff7ModelAppearance.CalibrateNeutralGeometry(target, descriptor, original, anatomy.LeftArm[^1], anatomy.RightArm[^1], source.Feet, source.Hands, alignHandSides: !feetHaveMeshes);
            IFf7ActorAppearance appearance = Assert.IsAssignableFrom<IFf7ActorAppearance>(Ff7AppearanceSelection.Create(CharacterMappingAssociations.Assign([], story, (int)anatomy.Character), installation, assets));
            Ff7FieldRenderer renderer = new(field, models, new(50, 32000), appearance);
            var pair = $"{CrossoverCharacterCatalog.StoryNames[story]} / {anatomy.Character}";
            Ff7ActorVisual actor = new(story, modelIndex, 0, 0, 0, 0, 0, 0) { PartyCharacter = story };
            Ff7ActorVisual blinking = actor with { NativeEyeLeft = 2, NativeEyeRight = 2 };
            Assert.True(appearance.TryCreate(blinking, descriptor, original, out var triangles), pair);
            var closedEyes = FieldEyeMaterial.Resolve(target, closed: true);
            Assert.True(triangles.Any(triangle => triangle.Material.Texture is { } texture && texture.Pixels.AsSpan().SequenceEqual(closedEyes.Pixels)), pair);
            Draw(front, blinking);
            if (fieldName == "ancnt1" && story == 0)
            {
                Ff7ActorVisual wink = blinking with { NativeEyeRight = 1 };
                var openEyes = FieldEyeMaterial.Resolve(target, closed: false);
                Assert.True(appearance.TryCreate(wink, descriptor, original, out var winking), pair);
                Assert.True(winking.Any(triangle => triangle.Material.Texture is { } texture && texture.Pixels.AsSpan().SequenceEqual(openEyes.Pixels)), pair);
                Assert.True(winking.Any(triangle => triangle.Material.Texture is { } texture && texture.Pixels.AsSpan().SequenceEqual(closedEyes.Pixels)), pair);
                int[] left = winking.Where(triangle => triangle.Material.Texture is { } texture && texture.Pixels.AsSpan().SequenceEqual(closedEyes.Pixels)).SelectMany(triangle => new[] { triangle.A.AppearanceVertexIndex, triangle.B.AppearanceVertexIndex, triangle.C.AppearanceVertexIndex }).ToArray();
                Assert.All(left, vertex => Assert.Equal(anatomy.Head, target.Vertices[vertex].Bone));
                Assert.True(left.Average(vertex => target.Vertices[vertex].Position.Y) < 0, pair);
                Draw(front, wink);
            }

            for (int slot = 1; slot <= 2; slot++)
            {
                string clipName = Path.ChangeExtension(descriptor.Animations[slot], ".a");
                int sourceFrames = original.Animations[clipName].Frames.Count;
                int phase16 = sourceFrames * 16 - 8;
                float phase = phase16 / 16f * target.Animations[slot].Frames.Count / sourceFrames;
                Ff7ActorVisual moving = actor with { AnimationIndex = slot, AnimationFrame16 = phase16, AnimationLoop = true, FirstAnimationFrame = 39, LastAnimationFrame = sourceFrames - 1 };
                AssertPose(moving, descriptor, original, phase);
                Draw(rear, moving);

                const int scriptedStep16 = 16;
                int last16 = (sourceFrames - 1) * 16;
                int period16 = sourceFrames * 16;
                int scriptedTicks = sourceFrames - 1;
                for (int tick = 0; tick < scriptedTicks; tick++)
                {
                    int start = (tick + 1) * scriptedStep16;
                    int next = tick + 1 == scriptedTicks ? period16 + scriptedStep16 : start + scriptedStep16;
                    Ff7ActorVisual scripted = moving with
                    {
                        AnimationFrame16 = ((start + next) / 2) % period16,
                        FieldGait = (Ff7FieldGait)slot,
                        FieldLoopClock = new(scriptedStep16, ResetBeforeAdvance: true)
                    };
                    AssertPose(scripted, aliasedDescriptor, aliased, (tick + 0.5f) * target.Animations[slot].Frames.Count / scriptedTicks);
                }

                const int playerStep16 = 32;
                int freeLastTick = last16 / playerStep16;
                int freeMidSeam = (freeLastTick * playerStep16 + period16) / 2;
                Ff7ActorVisual accelerated = moving with { AnimationFrame16 = freeMidSeam, FieldLoopClock = new(playerStep16, ResetBeforeAdvance: false) };
                AssertPose(accelerated, descriptor, original, (freeLastTick + 0.5f) * target.Animations[slot].Frames.Count / (freeLastTick + 1));

                void AssertPose(Ff7ActorVisual pose, PcFieldModelDescriptor sourceDescriptor, Ff7FieldModelResources sourceResources, float targetPhase)
                {
                    Vector3[] expected = target.PoseInterpolated(slot, targetPhase, targetPhase, 0, loop: true);
                    Assert.True(appearance.TrySampleVertices(pose, sourceDescriptor, sourceResources, out var submitted), pair);
                    Assert.Equal(expected.Length, submitted.Count);
                    for (int vertex = 0; vertex < expected.Length; vertex++)
                    {
                        if (springInfluence[target.Vertices[vertex].Bone])
                        {
                            continue;
                        }
                        float difference = Vector3.Distance(Vector3.Transform(expected[vertex], calibration.Transform), submitted[vertex]);
                        Assert.True(difference < 0.003f, $"{pair}, {clipName}, vertex {vertex}, native gait difference {difference}.");
                    }
                }
            }

            void Draw(PcFieldCamera camera, Ff7ActorVisual pose)
            {
                renderer.Render(gpu, 320, 240, new(0, Vector2.Zero, [pose], new ushort[256], MovieActive: true, CameraOverride: camera));
                Assert.True(GpuTestDevice.Read(gpu.Target).Any(color => color.R != 0 || color.G != 0 || color.B != 0), pair);
            }
        }
    }

    [Fact]
    public void EveryDonorRetainsCloudsInvertedTrainingPoses()
    {
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8 = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(ff7) || string.IsNullOrWhiteSpace(ff8), "Selected installed resources are required.");
        using GameAssets assets = new(ff8!);
        Ff7Installation installation = Ff7Installation.Discover(ff7!);
        PcFieldModelDescriptor descriptor = Ff7FieldResources.Load(installation, "trnad_53").Models.Models.Single(model => string.Equals(Path.GetFileNameWithoutExtension(model.Animations.FirstOrDefault()), "hsgb", StringComparison.OrdinalIgnoreCase));
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.CharacterArchive).Path);
        Ff7FieldModelResources original = Ff7FieldModelResources.Load(archive, descriptor);
        Assert.NotNull(original.AppearanceReference);
        foreach (Ff8FieldAnatomy anatomy in Ff8FieldAnatomy.Profiles)
        {
            string[] address = anatomy.Source.Split('/');
            FieldModel target = assets.LoadFieldModelSource(assets.GetFieldModelSource(address[1], int.Parse(address[2], System.Globalization.CultureInfo.InvariantCulture)));
            IFf7ActorAppearance appearance = Assert.IsAssignableFrom<IFf7ActorAppearance>(Ff7AppearanceSelection.Create(CharacterMappingAssociations.Assign([], 0, (int)anatomy.Character), installation, assets));
            for (int slot = 0; slot < 3; slot++)
            {
                string clipName = Path.ChangeExtension(descriptor.Animations[slot], ".a");
                int middlePhase16 = (original.Animations[clipName].Frames.Count / 2) * 16;
                Ff7ActorVisual actor = new(0, 0, 0, 0, 0, 0, slot, middlePhase16) { PartyCharacter = 0, AnimationLoop = true };
                Assert.True(appearance.TrySampleVertices(actor, descriptor, original, out var vertices));
                float head = AverageHeight(anatomy.Head, vertices);
                float feet = (AverageHeight(anatomy.LeftLeg[^1], vertices) + AverageHeight(anatomy.RightLeg[^1], vertices)) / 2;
                Assert.True(head < feet, $"{anatomy.Character} must retain the inverted body in {clipName}.");
            }

            float AverageHeight(int bone, IReadOnlyList<Vector3> vertices)
            {
                return target.Vertices.Select((vertex, index) => (vertex, index)).Where(item => item.vertex.Bone == bone).Average(item => vertices[item.index].Z);
            }
        }
    }
}
