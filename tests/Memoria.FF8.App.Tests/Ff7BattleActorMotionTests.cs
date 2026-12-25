using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Rendering;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7BattleActorMotionTests
{
    [Theory]
    [InlineData(5, 0, 0f)]
    [InlineData(5, 1, 0.125f)]
    [InlineData(6, 0, 0.25f)]
    [InlineData(7, 0, 0.5f)]
    [InlineData(8, 1, 0.875f)]
    public void ActorSamplesUseTheCommittedBattleClock(long tick, int halfStep, float expected)
    {
        Ff7BattleActorMotionTimeline timeline = new();
        Ff7BattleActorVisual start = new("rt", Vector3.Zero, MathF.Tau - 0.2f, 4, 2);
        Ff7BattleActorVisual end = start with { Position = new(64, 0, 0), FacingRadians = 0.2f, ClipFrame = 3 };
        timeline.BeginFrame(1, 1, 0);
        Assert.Null(timeline.Sample(0, start, false, null).Blend);
        timeline.BeginFrame(2, tick, halfStep / 120d);
        var sample = timeline.Sample(0, end, false, null);
        Assert.Equal(expected * 64, sample.Position.X);
        Assert.Equal(MathF.Tau - 0.2f + 0.4f * expected, sample.Facing, 5);
        Assert.Equal(new Ff7BattlePoseBlend(2, expected), sample.Blend);
        Assert.Equal(sample, timeline.Sample(0, end, false, null));
        Assert.Equal(3, end.ClipFrame);
    }

    [Fact]
    public void DiscontinuitiesAndAttachmentsKeepTheirCommittedPoses()
    {
        Ff7BattleActorMotionTimeline timeline = new();
        Ff7BattleActorVisual start = new("sf", Vector3.Zero, 0, 1, 0, 2);
        Ff7BattleActorVisual end = start with { Position = Vector3.One, ClipFrame = 1 };
        timeline.BeginFrame(1, 1, 0);
        for (int slot = 0; slot < 10; slot++)
        {
            timeline.Sample(slot, start, false, null);
        }
        timeline.BeginFrame(2, 7, 0);
        Assert.Null(timeline.Sample(0, end with { ModelPrefix = "sj" }, false, null).Blend);
        Assert.Null(timeline.Sample(1, end with { ClipIndex = 5 }, false, null).Blend);
        Assert.Null(timeline.Sample(2, end with { ClipFrame = 8 }, false, null).Blend);
        Assert.Null(timeline.Sample(4, end with { PresentationTransform = Matrix4x4.Identity }, false, null).Blend);
        Assert.Null(timeline.Sample(5, end, true, null).Blend);
        Assert.Null(timeline.Sample(6, end with { ModelModifiers = new(Visible: false) }, false, null).Blend);
        Assert.Null(timeline.Sample(7, end with { Limit = new([], []) }, false, null).Blend);
        Assert.Null(timeline.Sample(8, end with { WeaponIndex = null }, false, null).Blend);
        Assert.NotNull(timeline.Sample(9, end, false, null).Blend);
        timeline.BeginFrame(4, 15, 0);
        Assert.Null(timeline.Sample(9, end with { ClipFrame = 2 }, false, null).Blend);
        timeline.Reset();
        timeline.BeginFrame(5, 19, 0);
        Assert.Null(timeline.Sample(9, end with { ClipFrame = 3 }, false, null).Blend);
    }

    [Fact]
    public void LocalRotationInterpolationPreservesRigidAttachmentsAcrossTheAngleWrap()
    {
        BattleModelData model = new(2, [new(-1, 100, true), new(0, 50, true)], [], []);
        BattleClipFrame start = new(0, 0, 0, [default, new(0, 4000, 0), new(0, 0, 1000)]);
        BattleClipFrame end = new(20, 10, 4, [default, new(0, 96, 0), new(0, 0, 1200)]);
        Matrix4x4 world = Matrix4x4.CreateTranslation(3, 5, 7);
        Span<Matrix4x4> expected = stackalloc Matrix4x4[2];
        Span<Matrix4x4> output = stackalloc Matrix4x4[2];
        BattleRigidPose.WriteTransforms(model, start, world, expected);
        BattleRigidPose.WriteTransforms(model, end, world, output, null, start, 0);
        Assert.True(output.SequenceEqual(expected));
        BattleRigidPose.WriteTransforms(model, end, world, expected);
        BattleRigidPose.WriteTransforms(model, end, world, output, null, start, 1);
        Assert.True(output.SequenceEqual(expected));
        Matrix4x4 root = BattleRigidPose.WriteTransforms(model, end, world, output, null, start, 0.5f);
        Assert.Equal(new Vector3(13, 10, 9), root.Translation);
        Assert.InRange(Vector3.Distance(output[0].Translation, output[1].Translation), 99.999f, 100.001f);
        Assert.InRange(Vector3.Distance(new(13, 10, 109), output[1].Translation), 0, 0.001f);
        Assert.InRange(output[1].GetDeterminant(), 0.99999f, 1.00001f);
        Assert.Throws<InvalidDataException>(() => BattleRigidPose.FrameTransform(end, null, start, float.NaN));
        Assert.Throws<InvalidDataException>(() => BattleRigidPose.FrameTransform(end, null, start with { Rotations = [default] }, 0.5f));
    }

    [Fact]
    public void SamplingAndTransformingCachedClipsRequiresNoPerFrameAllocation()
    {
        Ff7BattleActorMotionTimeline timeline = new();
        Ff7BattleActorVisual actor = new("rt", Vector3.Zero, 0, 0, 0);
        Ff7BattleActorVisual next = actor with { ClipFrame = 1, Position = new(0, 0, 100) };
        BattleModelData model = new(2, [new(-1, 50, true)], [], []);
        BattleClipFrame start = new(0, 0, 0, [default, new(0, 0, 10)]);
        BattleClipFrame end = new(20, 10, 4, [new(0, 50, 0), new(0, 0, 150)]);
        Span<Matrix4x4> transform = stackalloc Matrix4x4[1];
        timeline.BeginFrame(1, 1, 0);
        timeline.Sample(0, actor, false, null);
        BattleRigidPose.WriteTransforms(model, end, Matrix4x4.Identity, transform, null, start, 0.5f);
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 2; index < 4098; index++)
        {
            timeline.BeginFrame(index, index * 4 - 1, 0);
            var sample = timeline.Sample(0, index % 2 == 0 ? actor : next, false, null);
            BattleRigidPose.WriteTransforms(model, end, Matrix4x4.Identity, transform, null, start, sample.Blend?.Fraction ?? 1);
        }
        long delta = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Assert.Equal(0, delta);
        Assert.Equal(new Vector3(10, 5, 2), transform[0].Translation);
        TestContext.Current.TestOutputHelper!.WriteLine($"The actor timeline and rigid pose loop allocated {delta} bytes in 4096 samples.");
    }

    [Fact]
    public void SummonMotionSharesTheActorClockAndCutsAtModelChanges()
    {
        Ff7BattleActorMotionTimeline timeline = new();
        Ff7BattleSummonModelDraw first = new(false, 0, 3, new(0, -20, 0), 4000) { Pitch = -64 };
        Ff7BattleSummonModelDraw last = first with { Frame = 4, Position = new(80, 20, -40), Yaw = 96, Pitch = 64, Scale = 2048 };
        timeline.BeginFrame(1, 1, 0);
        Assert.Null(timeline.SampleSummon(first, null));
        timeline.BeginFrame(2, 5, 1d / 120);
        Ff7BattleSummonBlend early = timeline.SampleSummon(last, null)!.Value;
        Assert.Equal(0.125f, early.Fraction);
        Assert.Equal(new Vector3(10, -15, -5), early.WorldTransform(last).Translation);
        timeline.BeginFrame(2, 7, 0);
        Matrix4x4 middle = timeline.SampleSummon(last, null)!.Value.WorldTransform(last);
        Assert.Equal(new Vector3(40, 0, -20), middle.Translation);
        Assert.Equal(0.75f, middle.M11, 5);
        Assert.Equal(0.75f, middle.M22, 5);
        Assert.Equal(first.WorldTransform(), (early with { Fraction = 0 }).WorldTransform(last));
        Assert.Equal(last.WorldTransform(), (early with { Fraction = 1 }).WorldTransform(last));
        Assert.Throws<InvalidDataException>(() => (early with { Fraction = float.NaN }).WorldTransform(last));
        Assert.Null(timeline.SampleSummon(last with { Clip = 1 }, null));
        Assert.Null(timeline.SampleSummon(last with { ModelBank = "other" }, null));
        Assert.Null(timeline.SampleSummon(last with { Frame = 6 }, null));
        Assert.Null(timeline.SampleSummon(last with { Transparency = 4096 }, null));
        Assert.Null(timeline.SampleSummon(null, null));
        timeline.BeginFrame(3, 10, 0);
        Assert.Null(timeline.SampleSummon(last, null));
        timeline.BeginFrame(5, 18, 0);
        Assert.Null(timeline.SampleSummon(last, null));
        timeline.Reset();
        Assert.Null(timeline.SampleSummon(last, null));
    }

    [Fact]
    public void WarmSummonMotionDoesNotAllocate()
    {
        Ff7BattleActorMotionTimeline timeline = new();
        Ff7BattleSummonModelDraw model = new(false, 0, 0, new(1, 2, 3), 0);
        Matrix4x4 transform = default;
        for (int step = 1; step <= 64; step++)
        {
            timeline.BeginFrame(step, step * 4 - 1, 0);
            transform = timeline.SampleSummon(model, null)?.WorldTransform(model) ?? default;
        }
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int step = 65; step <= 4160; step++)
        {
            timeline.BeginFrame(step, step * 4 - 1, 0);
            transform = timeline.SampleSummon(model, null)!.Value.WorldTransform(model);
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.Equal(0, bytes);
        Assert.Equal(new Vector3(1, 2, 3), transform.Translation);
    }

    [Fact]
    public void InstalledVincentAndCloudMeshesUseTheirInterpolatedSkeletons()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "An installed FFVII battle archive is required.");
        Ff7Installation installation = Ff7Installation.Discover(root);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path))[300];
        Ff7BattleRenderer renderer = new(archive, formation.LocationId);
        foreach (string model in new[] { "rt", "sj", "sk", "sl", "sm" })
        {
            Ff7BattleActorVisual actor = new(model, Vector3.Zero, 0, 0, 0, model == "rt" ? 0 : null);
            int count = renderer.GetClipFrameCount(model, 0);
            Assert.True(count > 1);
            Ff7BattleActorGeometry first = renderer.CaptureActorPoseGeometry(actor);
            Ff7BattleActorGeometry last = renderer.CaptureActorPoseGeometry(actor with { ClipFrame = 1 });
            Ff7BattleActorGeometry midpoint = renderer.CaptureActorGeometry(actor with { ClipFrame = 1, PoseBlend = new(0, 0.5f) });
            Assert.NotEmpty(midpoint.Faces);
            Assert.Equal(first.Bones.Length, midpoint.Bones.Length);
            Assert.False(first.BoneTransforms.SequenceEqual(midpoint.BoneTransforms));
            Assert.False(last.BoneTransforms.SequenceEqual(midpoint.BoneTransforms));
            for (int bone = 0; bone < first.Bones.Length; bone++)
            {
                float length = Vector3.Distance(first.Bones[bone].Start, first.Bones[bone].End);
                float sampled = Vector3.Distance(midpoint.Bones[bone].Start, midpoint.Bones[bone].End);
                Assert.InRange(Math.Abs(length - sampled), 0, 0.001f);
            }
        }
    }
}
