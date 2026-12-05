using System.Numerics;
using Albeoris.Games.FF8.Jsm.Core;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Rendering;

namespace Memoria.FF8.Assets.Tests;

public sealed class Ff7ModelAppearanceLoopTests
{
    [Theory]
    [InlineData(1, "adcc.a")]
    [InlineData(2, "adcd.a")]
    public void SeiferUsesNativeCoatMotionAcrossTheBarretLocomotionLoop(int slot, string clipName)
    {
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8 = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(ff7) || string.IsNullOrWhiteSpace(ff8), "Explicit FFVII and FFVIII installations are required.");
        using GameAssets assets = new(ff8!);
        Ff7Installation installation = Ff7Installation.Discover(ff7!);
        PcFieldModelDescriptor descriptor = Ff7FieldResources.Load(installation, "md1stin").Models.Models[1];
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.CharacterArchive).Path);
        Ff7FieldModelResources original = Ff7FieldModelResources.Load(archive, descriptor);
        Ff7ModelAppearance appearance = Ff7ModelAppearance.CreateFieldCharacter(assets, (int)CharacterId.Seifer, descriptor, original);
        Ff8FieldAnatomy anatomy = Ff8FieldAnatomy.Profiles.Single(item => item.Character == CharacterId.Seifer);
        ModelCatalogEntry entry = assets.GetFieldModelSource("test3", 2);
        FieldModel target = CrossWorldSpringPackages.Apply(anatomy, entry, assets.LoadFieldModelSource(entry));
        Ff7FieldAnatomy source = Ff7FieldAnatomy.Resolve(original.Hierarchy);
        Matrix4x4 calibration = Ff7ModelAppearance.CalibrateNeutralGeometry(target, descriptor, original, anatomy.LeftArm[^1], anatomy.RightArm[^1], source.Feet, source.Hands).Transform;
        float scale = Vector3.TransformNormal(Vector3.UnitX, calibration).Length();
        Matrix4x4 springSpace = calibration * Matrix4x4.CreateScale(1 / scale);
        FieldSpringBoneSimulation constraints = new(target.GetSpringBoneParents(), target.SpringBones);
        int sourceFrames = original.Animations[clipName].Frames.Count;
        int targetFrames = target.Animations[slot].Frames.Count;
        Ff7ActorVisual actor = new(2, 1, 0, 0, 0, 0, slot, 0) { PartyCharacter = 1, AnimationLoop = true, FirstAnimationFrame = 39, LastAnimationFrame = sourceFrames - 1 };

        foreach (int phase16 in new[] { 0, 7 * 16, sourceFrames * 16 - 8 })
        {
            float phase = phase16 / 16f * targetFrames / sourceFrames;
            Vector3[] expected = ConstrainDonorPose(phase);
            Assert.True(appearance.TrySampleVertices(actor with { AnimationFrame16 = phase16 }, descriptor, original, out var submitted));
            Assert.Equal(expected.Length, submitted.Count);
            for (int vertex = 0; vertex < expected.Length; vertex++)
            {
                Assert.InRange(Vector3.Distance(Vector3.Transform(expected[vertex], calibration), submitted[vertex]), 0, 0.002f);
            }
        }

        foreach (int speed16 in new[] { 16, 24 })
        {
            int last16 = (sourceFrames - 1) * 16;
            int samples = (last16 + speed16 - 1) / speed16;
            for (int tick = 0; tick < samples; tick++)
            {
                int previous = Math.Min((tick + 1) * speed16, last16);
                int next = tick + 1 == samples ? sourceFrames * 16 + speed16 : Math.Min(previous + speed16, last16);
                foreach (float fraction in new[] { 0f, 0.5f })
                {
                    int phase16 = (int)float.Lerp(previous, next, fraction) % (sourceFrames * 16);
                    float phase = (tick + fraction) * targetFrames / samples;
                    Vector3[] expected = ConstrainDonorPose(phase);
                    Assert.True(appearance.TrySampleVertices(actor with { AnimationFrame16 = phase16, FieldLoopClock = new(speed16, ResetBeforeAdvance: true) }, descriptor, original, out var submitted));
                    Assert.Equal(expected.Length, submitted.Count);
                    for (int vertex = 0; vertex < expected.Length; vertex++)
                    {
                        Assert.InRange(Vector3.Distance(Vector3.Transform(expected[vertex], calibration), submitted[vertex]), 0, 0.002f);
                    }
                }
            }
        }

        Ff7ActorVisual held = actor with { AnimationFrame16 = 8 * 16, FirstAnimationFrame = 4, LastAnimationFrame = 8, AnimationLoop = false };
        Assert.True(appearance.TrySampleVertices(held, descriptor, original, out var endpoint));
        Assert.True(appearance.TrySampleVertices(held with { AnimationFrame16 = held.AnimationFrame16 + 8 }, descriptor, original, out var heldEndpoint));
        Assert.Equal(endpoint, heldEndpoint);
        Assert.True(appearance.TryCreate(actor, descriptor, original, out var triangles));
        Assert.NotEmpty(triangles);
        Assert.All(triangles, triangle => Assert.NotNull(triangle.FrontFace));

        Vector3[] ConstrainDonorPose(float phase)
        {
            Matrix4x4[] pose = target.ReadPresentationBoneTransforms(slot, phase, null, 0, new(phase, phase, 0, Loop: true));
            return target.PoseSpringPresentationBones(constraints.Constrain(pose, springSpace), null);
        }
    }

    [Fact]
    public void InstalledReplacementFollowsEachDescriptorScale()
    {
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8 = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR") ?? Environment.GetEnvironmentVariable("FF8_GAME_DIRECTORY");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(ff7) || string.IsNullOrWhiteSpace(ff8), "Explicit FFVII and FFVIII installations are required.");
        using GameAssets assets = new(ff8!);
        Ff7Installation installation = Ff7Installation.Discover(ff7!);
        Ff7FieldResources station = Ff7FieldResources.Load(installation, "md1stin");
        Ff7FieldResources next = Ff7FieldResources.Load(installation, "md1_1");
        using Memoria.FF7.Formats.LgpArchive archive = Memoria.FF7.Formats.LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.CharacterArchive).Path);
        Ff7FieldModelResources original = Ff7FieldModelResources.Load(archive, station.Models.Models[0]);
        Ff7ModelAppearance appearance = Ff7ModelAppearance.CreateStandardFieldSquall(installation, assets);
        Ff7ActorVisual actor = new(0, 0, 0, 0, 0, 0, 0, 0);
        Assert.True(appearance.TryCreate(actor, station.Models.Models[0], original, out var first));
        Assert.True(appearance.TryCreate(actor, next.Models.Models[0], original, out var second));
        PcFieldModelDescriptor resolvedScale = station.Models.Models[0] with { NativeRenderScale = 1024 };
        Assert.True(appearance.TryCreate(actor, resolvedScale, original, out var fromNativeScale));
        float ratio = float.Parse(next.Models.Models[0].Scale, System.Globalization.CultureInfo.InvariantCulture) / float.Parse(station.Models.Models[0].Scale, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(2, ratio);
        Assert.Equal(first.Count, second.Count);
        Assert.Equal(second, fromNativeScale);
        for (int index = 0; index < first.Count; index++)
        {
            Assert.True(Vector3.Distance(first[index].A.Position * ratio, second[index].A.Position) < 0.002f);
            Assert.True(Vector3.Distance(first[index].B.Position * ratio, second[index].B.Position) < 0.002f);
            Assert.True(Vector3.Distance(first[index].C.Position * ratio, second[index].C.Position) < 0.002f);
        }
    }

    [Fact]
    public void OptionalInstalledFactorySamplesNativeSquallAcrossWalkAndRunLoopSeams()
    {
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8 = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR") ?? Environment.GetEnvironmentVariable("FF8_GAME_DIRECTORY");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(ff7) || string.IsNullOrWhiteSpace(ff8), "Explicit FFVII and FFVIII installations are required.");
        using GameAssets assets = new(ff8!);
        Ff7Installation installation = Ff7Installation.Discover(ff7!);
        Ff7FieldResources field = Ff7FieldResources.Load(installation, "md1stin");
        using Memoria.FF7.Formats.LgpArchive characters = Memoria.FF7.Formats.LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.CharacterArchive).Path);
        Ff7FieldModelResources original = Ff7FieldModelResources.Load(characters, field.Models.Models[0]);
        FieldModel target = assets.LoadFieldModelSource(assets.GetFieldModelSource("bghall_1", 0));
        Matrix4x4 calibration = Ff7ModelAppearance.CalibrateNeutralGeometry(target, field.Models.Models[0], original, 21, 22).Transform;
        Ff7ModelAppearance appearance = Ff7ModelAppearance.CreateStandardFieldSquall(installation, assets);
        foreach (int slot in new[] { 0, 1, 2 })
        {
            string originalName = Path.GetFileNameWithoutExtension(field.Models.Models[0].Animations[slot]) + ".a";
            int sourceCount = original.Animations[originalName].Frames.Count;
            int targetCount = target.Animations[slot].Frames.Count;
            int sourcePhase16 = slot == 0 ? 0 : sourceCount * 16 - 1;
            Ff7ActorVisual actor = new(0, 0, 100 * 4096, 200 * 4096, 300 * 4096, 73, slot, sourcePhase16) { AnimationLoop = true };
            Assert.True(appearance.TryCreate(actor, field.Models.Models[0], original, out var triangles));
            float phase = sourcePhase16 / 16f * targetCount / sourceCount;
            Vector3[] nativePose = target.PoseInterpolated(slot, phase, phase, 0, loop: true);
            Vector3[] clampedPose = target.PoseInterpolated(slot, phase, phase, 0, loop: false);
            Matrix4x4 world = calibration * Matrix4x4.CreateRotationZ(actor.Direction * MathF.Tau / 256) * Matrix4x4.CreateTranslation(100, 200, 300);
            if (slot != 0)
            {
                Assert.Contains(nativePose.Select((vertex, index) => Vector3.Distance(vertex, clampedPose[index])), distance => distance > 0.01f);
                float scriptedPhase = (sourceCount - 1.5f) * targetCount / (sourceCount - 1);
                Vector3[] scriptedPose = target.PoseInterpolated(slot, scriptedPhase, scriptedPhase, 0, loop: true);
                Ff7ActorVisual scripted = actor with { AnimationFrame16 = 0, FieldLoopClock = new(16, ResetBeforeAdvance: true) };
                Assert.True(appearance.TrySampleVertices(scripted, field.Models.Models[0], original, out var scriptedVertices));
                Assert.Equal(scriptedPose.Length, scriptedVertices.Count);
                for (int vertex = 0; vertex < scriptedPose.Length; vertex++)
                {
                    Assert.InRange(Vector3.Distance(Vector3.Transform(scriptedPose[vertex], world), scriptedVertices[vertex]), 0, 0.002f);
                }

                Ff7ActorVisual held = scripted with { AnimationLoop = false, FirstAnimationFrame = 2, LastAnimationFrame = 4, AnimationFrame16 = 4 * 16 };
                Vector3[] heldPose = appearance.PoseNativeClip(original, original.Animations[originalName], held.AnimationFrame16);
                Assert.True(appearance.TrySampleVertices(held, field.Models.Models[0], original, out var heldVertices));
                Assert.Equal(heldPose.Length, heldVertices.Count);
                for (int vertex = 0; vertex < heldPose.Length; vertex++)
                {
                    Assert.InRange(Vector3.Distance(Vector3.Transform(heldPose[vertex], world), heldVertices[vertex]), 0, 0.002f);
                }
            }
            List<Vector3> expected = [];
            foreach (ModelFace face in target.Faces)
            {
                Add(face.Vertices[0], face.Vertices[1], face.Vertices[2]);
                if (face.Quad)
                {
                    Add(face.Vertices[1], face.Vertices[3], face.Vertices[2]);
                }
            }
            Vector3[] actual = triangles.SelectMany(triangle => new[] { triangle.A.Position, triangle.B.Position, triangle.C.Position }).ToArray();
            Assert.Equal(expected.Count, actual.Length);
            for (int index = 0; index < actual.Length; index++)
            {
                Assert.True(Vector3.Distance(expected[index], actual[index]) < 0.002f, $"Native Squall slot {slot}, submitted vertex {index} did not sample the native loop seam.");
            }
            Assert.All(triangles.SelectMany(triangle => new[] { triangle.A, triangle.B, triangle.C }), vertex => Assert.Null(vertex.Normal));

            void Add(int first, int second, int third)
            {
                Vector3 a = Vector3.Transform(nativePose[first], world);
                Vector3 b = Vector3.Transform(nativePose[second], world);
                Vector3 c = Vector3.Transform(nativePose[third], world);
                if (Vector3.Cross(b - a, c - a).LengthSquared() != 0)
                {
                    expected.Add(a);
                    expected.Add(b);
                    expected.Add(c);
                }
            }
        }
    }
}
