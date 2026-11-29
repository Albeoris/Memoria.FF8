using System.Text.Json;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class BattlePilotCameraCompatibilityTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Singular_camera_intervals_use_exact_native_frames_and_report_the_camera_boundary(bool singularEarlier)
    {
        NativeBattleCameraPose valid = new(new(0, 0, 0), new(0, 0, 100), 100, 0);
        NativeBattleCameraPose singular = valid with { Target = valid.Eye };
        NativeBattlePreparedPresentation earlier = Frame(1, 0x200000FF, singularEarlier ? singular : valid);
        NativeBattlePreparedPresentation later = Frame(2, 0x2000FF00, singularEarlier ? valid : singular);
        string frozen = JsonSerializer.Serialize(new[] { earlier, later });
        BattleRenderer renderer = new(320, 216);
        Assert.False(renderer.CanSampleNativePilotInterval(earlier, later));
        Assert.Equal(1, renderer.LastPilotFallbackCount);
        Assert.Contains("noninvertible native camera pose basis", renderer.LastPilotFallbackReason!);
        byte[] a = renderer.RenderNativePrimitiveFrame(earlier.Primitives, null).ToArray();
        byte[] b = renderer.RenderNativePrimitiveFrame(later.Primitives, null).ToArray();
        Assert.NotEqual(a, b);
        foreach (float alpha in new[] { 0f, 0.25f, 0.5f, 0.75f, 1f })
        {
            Assert.Equal(alpha == 1 ? b : a, renderer.RenderNativePilotPrimitiveFrame(earlier, later, alpha).ToArray());
        }
        Assert.Equal(frozen, JsonSerializer.Serialize(new[] { earlier, later }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Singular_emitted_views_hold_exact_native_frames_until_both_endpoints_can_be_sampled(bool singularEarlier)
    {
        NativeBattleCameraPose pose = new(new(0, 0, 0), new(0, 0, 100), 100, 0);
        const uint red = 0x200000FF;
        const uint green = 0x2000FF00;
        NativeBattlePreparedPresentation earlier = Frame(1, red, pose);
        NativeBattlePreparedPresentation later = Frame(2, green, pose, 20);
        NativeBattleCameraProjection emitted = earlier.PilotProjection!;
        NativeBattleCameraProjection singular = emitted with { View = emitted.View! with { Rotation = [4096, 0, 0, 0, 0, 0, 0, 0, 4096] } };
        Assert.True(NativeBattlePilotVisualGeometry.CanSampleProjection(pose, pose));
        if (singularEarlier)
        {
            earlier = earlier with { PilotProjection = singular };
        }
        else
        {
            later = later with { PilotProjection = singular };
        }

        BattleRenderer renderer = new(320, 216);
        Assert.False(renderer.CanSampleNativePilotInterval(earlier, later));
        Assert.Equal(1, renderer.LastPilotFallbackCount);
        Assert.Contains("noninvertible native camera view", renderer.LastPilotFallbackReason!);
        byte[] earlierPixels = renderer.RenderNativePrimitiveFrame(earlier.Primitives, null).ToArray();
        byte[] laterPixels = renderer.RenderNativePrimitiveFrame(later.Primitives, null).ToArray();
        Assert.NotEqual(earlierPixels, laterPixels);
        foreach (float alpha in new[] { 0f, 0.25f, 0.5f, 0.75f, 1f })
        {
            Assert.Equal(alpha == 1 ? laterPixels : earlierPixels, renderer.RenderNativePilotPrimitiveFrame(earlier, later, alpha));
        }

        NativeBattlePreparedPresentation third = Frame(3, green, pose, 40);
        NativeBattlePreparedPresentation resumedEarlier = later;
        NativeBattlePreparedPresentation resumedLater = third;
        int midpointShift = 30;
        if (!singularEarlier)
        {
            Assert.False(renderer.CanSampleNativePilotInterval(later, third));
            resumedEarlier = third;
            resumedLater = Frame(4, red, pose, 60);
            midpointShift = 50;
        }
        byte[] expected = renderer.RenderNativePrimitiveFrame(Frame(3, green, pose, midpointShift).Primitives, null).ToArray();
        byte[] resumedEarlierPixels = renderer.RenderNativePrimitiveFrame(resumedEarlier.Primitives, null).ToArray();
        byte[] resumedLaterPixels = renderer.RenderNativePrimitiveFrame(resumedLater.Primitives, null).ToArray();
        Assert.NotEqual(expected, resumedEarlierPixels);
        Assert.NotEqual(expected, resumedLaterPixels);
        Assert.True(renderer.CanSampleNativePilotInterval(resumedEarlier, resumedLater));
        Assert.Equal(expected, renderer.RenderNativePilotPrimitiveFrame(resumedEarlier, resumedLater, 0.5f));
        Assert.Equal(0, renderer.LastPilotFallbackCount);
        Assert.Null(renderer.LastPilotFallbackReason);
    }

    private static NativeBattlePreparedPresentation Frame(long callback, uint color, NativeBattleCameraPose pose, int horizontalShift = 0)
    {
        int left = 120 + horizontalShift;
        int right = 190 + horizontalShift;
        NativeBattleLogicalCommand command = new(new("camera-test", 0, 0), 1, 0x20, [color, Point(left, 80), Point(right, 80), Point(left, 150)], 0, [], null)
        {
            OrderingBucket = 50,
            PilotGeometry = new(new(327, 1, 0, 1, 0), new(left - 160, -28, 100), new(right - 160, -28, 100), new(left - 160, 42, 100), default, 3)
        };
        NativeBattlePreparedPrimitiveFrame primitives = new([new(command, new(0), 1)], [])
        {
            LastDescriptorPerspective = false,
            LastDepthState = NativeBattlePrimitiveDepthState.FromColdProcess(),
            LastColorState = NativeBattlePrimitiveColorState.FromColdProcess()
        };
        return new(callback, callback, callback, false, primitives, null, null, null, pose, [], null, null, [], null)
        {
            PilotEffect = 327,
            PilotGeneration = 1,
            PilotCamera = pose,
            PilotProjection = new(NativeBattlePoseMatrices.CameraView(pose), 100, 160, 108)
        };
    }

    private static uint Point(int x, int y) => unchecked((ushort)(x * 8) | (uint)(ushort)(y * 8) << 16);
}
