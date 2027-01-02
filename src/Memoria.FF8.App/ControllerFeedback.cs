using Memoria.FF8.Runtime;

namespace Memoria.FF8;

/// <summary>Host actuator presentation of the retained game-owned vibration requests.</summary>
internal sealed class ControllerFeedback(Func<ushort, ushort, bool> setVibration)
{
    public bool Update(NativeVibrationProcessState? process, ControllerSettings settings)
    {
        if (process is null)
        {
            return Stop();
        }

        NativeVibrationPort port = process.Ports[0];
        // The DualShock uses a proportional large actuator and a one-bit small actuator.
        // Apply the host setting after converting the game's two requests.
        byte small = port.RequestedB >= 128 ? byte.MaxValue : (byte)0;
        return Update(port.RequestedA, small, settings);
    }

    public bool Update(byte left, byte right, ControllerSettings settings)
    {
        if (!settings.VibrationEnabled || settings.VibrationIntensityPercent == 0)
        {
            return Stop();
        }
        return setVibration(Scale(left, settings.VibrationIntensityPercent), Scale(right, settings.VibrationIntensityPercent));
    }

    public bool Stop() => setVibration(0, 0);

    private static ushort Scale(int value, int percent) => (ushort)((value * 257 * percent + 50) / 100);
}
