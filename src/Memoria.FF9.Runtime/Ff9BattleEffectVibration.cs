using System.Runtime.InteropServices;
using Memoria.FF9.Formats;

namespace Memoria.FF9.Runtime;

internal sealed partial class Ff9BattleEffectNative
{
    private VibrationClip? vibrationClip;
    private VibrationPlayback? vibrationPlayback;

    private void SetVibration(int action, nint address)
    {
        switch (action)
        {
            case 0:
                vibrationClip = null;
                vibrationPlayback = null;
                break;
            case 1:
                if (address == 0)
                {
                    throw new InvalidDataException("Missing effect vibration bank.");
                }
                byte[] bank = new byte[1800];
                Marshal.Copy(address, bank, 0, bank.Length);
                vibrationClip = VibrationClip.Read(bank);
                vibrationPlayback = VibrationPlayback.Create(vibrationClip);
                vibrationPlayback.Play(1);
                break;
            case 2:
                if (vibrationPlayback == null)
                {
                    throw new InvalidDataException("No active bank for a vibration track change.");
                }
                vibrationPlayback.Select(1, 0, true, exclusive: true);
                vibrationPlayback.Select(1, 1, true, exclusive: true);
                vibrationPlayback.Play(1);
                break;
            default:
                throw new InvalidDataException($"Invalid vibration command {action}.");
        }
    }
}

public sealed partial class Ff9Battle
{
    public ControllerVibration Vibration
    {
        get
        {
            if (Performance == null)
            {
                return default;
            }

            ControllerVibration result = default;
            foreach (BattlePerformance.Playback effect in Performance.Effects)
            {
                int index = Frame - 1 - effect.Start;
                if ((uint)index >= effect.Frames.Count)
                {
                    continue;
                }
                ControllerVibration sample = effect.Frames[index].Vibration;
                if (sample != default)
                {
                    result = sample;
                }
            }
            return result;
        }
    }
}
