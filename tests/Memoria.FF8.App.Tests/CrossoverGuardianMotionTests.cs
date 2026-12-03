using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverGuardianMotionTests
{
    [Fact]
    public void Intermediate_presents_sample_the_fractional_host_time_without_advancing_the_native_clock()
    {
        BattlePresentationCallbackStep prior = BattlePresentationTiming.Advance(0, false, TimeSpan.FromTicks(TimeSpan.TicksPerSecond * 3 / Ff7BattleSession.LogicUpdatesPerSecond));
        Assert.Equal(0, prior.Callbacks);
        Assert.Equal(0.775f, CrossoverGuardianMotionTimeline.Fraction(prior.Subticks, prior.HalfSubtick, 0), 6);
        Assert.Equal(0.904167f, CrossoverGuardianMotionTimeline.Fraction(prior.Subticks, prior.HalfSubtick, 1d / 120), 6);
        Assert.Equal(1, CrossoverGuardianMotionTimeline.Fraction(prior.Subticks, prior.HalfSubtick, 0.0165));

        BattlePresentationCallbackStep next = BattlePresentationTiming.Advance(0, false, TimeSpan.FromTicks(TimeSpan.TicksPerSecond * 4 / Ff7BattleSession.LogicUpdatesPerSecond));
        Assert.Equal(1, next.Callbacks);
        Assert.Equal(0.033332f, CrossoverGuardianMotionTimeline.Fraction(next.Subticks, next.HalfSubtick, 0), 6);
    }

    [Fact]
    public void A_continued_native_camera_segment_samples_but_a_cut_or_unproved_camera_change_does_not()
    {
        NativeBattleCameraPose before = new(new(0, 0, 0), new(0, 0, 100), 100, 0);
        NativeBattleCameraPose after = before with { Eye = new(1, 0, 0) };
        NativeBattleCameraProjection beforeProjection = new(NativeBattlePoseMatrices.CameraView(before), 100, 160, 120);
        NativeBattleCameraProjection afterProjection = new(NativeBattlePoseMatrices.CameraView(after), 100, 160, 120);
        NativeBattleGuardianCameraProcess cold = NativeBattleGuardianCameraProgram.FromColdProcess();
        NativeBattleGuardianCameraProcess first = cold with { Sign = 1, Eye = cold.Eye with { Opcode = 2, Delta = new(1, 0, 0), Remaining = 4 }, Target = cold.Target with { Remaining = 10 } };
        NativeBattleGuardianCameraProcess second = first with { PreviousPose = before, Eye = first.Eye with { Current = new(1, 0, 0), Remaining = 3 }, Target = first.Target with { Remaining = 9 } };

        Assert.True(CrossoverGuardianMotionTimeline.CanSampleCamera(before, beforeProjection, first, after, afterProjection, second));
        Assert.False(CrossoverGuardianMotionTimeline.CanSampleCamera(before, beforeProjection, first, after, afterProjection, second with { Eye = second.Eye with { Current = new(2, 0, 0) } }));
        Assert.False(CrossoverGuardianMotionTimeline.CanSampleCamera(before, beforeProjection, first, after, afterProjection, second with { Eye = second.Eye with { Remaining = 0 } }));
        Assert.False(CrossoverGuardianMotionTimeline.CanSampleCamera(before, beforeProjection, first, after, afterProjection with { OffsetY = 108 }, second));
        Assert.False(CrossoverGuardianMotionTimeline.CanSampleCamera(before, beforeProjection, null, after, afterProjection, null));
        Assert.True(CrossoverGuardianMotionTimeline.CanSampleCamera(before, beforeProjection, null, before, beforeProjection with { View = NativeBattlePoseMatrices.CameraView(before) }, null));
    }

    [Fact]
    public void Native_camera_track_samples_only_consecutive_publications_from_the_same_loaded_segment()
    {
        NativeBattleCameraPose before = new(new(0, 0, 0), new(0, 0, 100), 100, 0);
        NativeBattleCameraPose after = before with { Eye = new(1, 0, 0), FocalLength = 110 };
        NativeBattleCameraProjection beforeProjection = new(NativeBattlePoseMatrices.CameraView(before), 100, 160, 120);
        NativeBattleCameraProjection afterProjection = new(NativeBattlePoseMatrices.CameraView(after), 110, 160, 120);
        NativeBattleCameraTrackPose firstPose = new(0, [new(0, 0xFB, before.Eye, 0xFB, before.Target), new(64, 0xFB, after.Eye, 0xFB, after.Target)], [], 100, 120, 0, 0, before.Eye, before.Target);
        NativeBattleCameraTask firstTask = new(0, new([0, 0]), 8, 16, 64) { Pose = firstPose };
        NativeBattleCameraState first = new(1, [firstTask, null], [0]) { SelectedSlot = 0, BlendProgress = 0, CurrentPose = before };
        NativeBattleCameraTask secondTask = firstTask with { Elapsed = 32, Pose = firstPose with { Eye = after.Eye, Target = after.Target } };
        NativeBattleCameraState second = first with { Tasks = [secondTask, null], CurrentPose = after };

        Assert.True(CrossoverGuardianMotionTimeline.CanSampleCamera(before, beforeProjection, null, after, afterProjection, null, first, second));
        Assert.False(CrossoverGuardianMotionTimeline.CanSampleCamera(before, beforeProjection, null, after, afterProjection, null, first, second with { Tasks = [secondTask with { ProgramOffset = 10 }, null] }));
        Assert.False(CrossoverGuardianMotionTimeline.CanSampleCamera(before, beforeProjection, null, after, afterProjection, null, first, second with { Tasks = [secondTask with { Elapsed = 48 }, null] }));
        Assert.False(CrossoverGuardianMotionTimeline.CanSampleCamera(before, beforeProjection, null, after, afterProjection, null, first, second with { PoseCaptureCount = 1 }));
        Assert.False(CrossoverGuardianMotionTimeline.CanSampleCamera(before, beforeProjection, null, after, afterProjection, null, first, second with { BlendProgress = 512 }));
    }

    [Fact]
    public void Interpolated_ordering_uses_the_same_sampled_projection_as_the_host_and_rejects_an_unsupported_layer()
    {
        NativeBattlePreparedPresentation earlier = BattlePilotPresentationTests.Frame(10, 0);
        NativeBattlePreparedPresentation later = BattlePilotPresentationTests.Frame(11, 10);
        NativeBattleCameraProjection firstProjection = earlier.PilotProjection!;
        NativeBattleCameraProjection projection = firstProjection with { View = firstProjection.View! with { X = 10 } };
        CrossoverNativeSpriteRenderer compositor = new(new([], [], [], [], []), [], new(0, 0, 1, 0));
        CrossoverNativeEffectVisual visual = new(compositor, [], NativeBattleEffectTextureState.FromColdProcess(), Matrix4x4.Identity, 1);
        CrossoverNativeEffectVisual sampled = Assert.IsType<CrossoverNativeEffectVisual>(compositor.BindGuardianMotion(visual, earlier, later, projection, 0.5f));
        Capture capture = new();

        Assert.Equal(1, sampled.Draw(capture, new SceneCameraPlacement(Vector3.Zero, Vector3.UnitZ), 320, 240));
        Assert.Equal(175, capture.First.Position.X, 3);

        NativeBattleLogicalResolvedCommand primitive = later.Primitives.LastCommands[0];
        NativeBattlePreparedPresentation unavailable = later with { Primitives = later.Primitives with { LastCommands = [primitive with { Command = primitive.Command.ToCommand() with { PilotGeometry = null } }] } };
        Assert.Null(compositor.BindGuardianMotion(visual, earlier, unavailable, projection, 0.5f));
    }

    private sealed class Capture : ITriangleRenderer
    {
        public TriangleVertex First { get; private set; }

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            First = a;
        }

        public void End()
        {
        }
    }
}
