using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class ControllerFeedbackTests
{
    [Fact]
    public void ProportionalMotorsShareIntensityAndMuteWithoutBinaryConversion()
    {
        List<(ushort Left, ushort Right)> sent = [];
        ControllerFeedback feedback = new((left, right) =>
        {
            sent.Add((left, right));
            return true;
        });
        Assert.True(feedback.Update(1, 92, new(VibrationIntensityPercent: 50)));
        Assert.True(feedback.Update(1, 92, new(VibrationEnabled: false)));
        Assert.Equal(((ushort)129, (ushort)11822), sent[0]);
        Assert.Equal(((ushort)0, (ushort)0), sent[1]);
    }

    [Theory]
    [InlineData(0, 0, 100, 0, 0)]
    [InlineData(64, 127, 100, 16448, 0)]
    [InlineData(64, 128, 100, 16448, 65535)]
    [InlineData(64, 128, 50, 8224, 32768)]
    [InlineData(255, 255, 100, 65535, 65535)]
    public void Presentation_converts_native_motors_then_applies_intensity(byte large, byte small, int intensity, ushort low, ushort high)
    {
        List<(ushort Low, ushort High)> requests = [];
        ControllerFeedback feedback = new((low, high) =>
        {
            requests.Add((low, high));
            return true;
        });
        NativeVibrationProcessState cold = NativeVibrationProcessState.FromColdProcess();
        NativeVibrationPort nativePort = new(large, small, true);
        NativeVibrationProcessState process = cold with { Ports = cold.Ports.SetItem(0, nativePort) };

        Assert.True(feedback.Update(process, new(VibrationIntensityPercent: intensity)));
        Assert.Equal((low, high), Assert.Single(requests));
        Assert.Equal(nativePort, process.Ports[0]);
    }

    [Theory]
    [InlineData(false, 100)]
    [InlineData(true, 0)]
    public void Muted_preferences_stop_motor_output_without_changing_native_requests(bool enabled, int intensity)
    {
        List<(ushort Low, ushort High)> requests = [];
        ControllerFeedback feedback = new((low, high) =>
        {
            requests.Add((low, high));
            return true;
        });
        NativeVibrationProcessState cold = NativeVibrationProcessState.FromColdProcess();
        NativeVibrationPort nativePort = new(255, 255, true);
        NativeVibrationProcessState process = cold with { Ports = cold.Ports.SetItem(0, nativePort) };

        Assert.True(feedback.Update(process, new(VibrationEnabled: enabled, VibrationIntensityPercent: intensity)));
        Assert.Equal(((ushort)0, (ushort)0), Assert.Single(requests));
        Assert.Equal(nativePort, process.Ports[0]);
    }

    [Fact]
    public void Unsupported_actuator_is_reported_without_changing_native_owners()
    {
        ControllerFeedback feedback = new((_, _) => false);
        Assert.False(feedback.Update(NativeVibrationProcessState.FromColdProcess(), new()));
    }
}
