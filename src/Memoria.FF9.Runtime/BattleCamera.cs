namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Battle
{
    private IReadOnlyList<BattleCameraSample> cameraSamples = [];
    private int cameraIndex;

    internal ReadOnlyMemory<float> ActionCamera => cameraSamples.Count == 0 ? default : cameraSamples[cameraIndex].Matrix;

    internal bool SelectEnemyCamera(BattleCommandTiming timing, bool required)
    {
        return required || SelectOptionalCamera(timing.Slot, timing.TargetMask);
    }

    private bool SelectOptionalCamera(int slot, int targets)
    {
        if (Configuration.Settings.FixedCamera)
        {
            return false;
        }
        int mask = targets | (1 << slot);
        if (Units.Any(unit => (unit.Mask & mask) != 0 && unit.Has(BattleCondition.Mini | BattleCondition.Vanish)))
        {
            return false;
        }
        return _random.Byte() < 128;
    }

    private void SetActionCamera(int camera, BattleCommandTiming? timing = null)
    {
        cameraSamples = Ff9BattleEffectNative.CaptureActionCamera(this, camera, timing);
        cameraIndex = 0;
    }

    private void TickCamera()
    {
        while (cameraIndex + 1 < cameraSamples.Count && cameraSamples[cameraIndex + 1].Frame <= Frame)
        {
            cameraIndex++;
        }
    }
}

internal readonly record struct BattleCameraSample(int Frame, float[] Matrix);
