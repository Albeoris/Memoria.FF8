namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    public NativeExamTimerState? NativeExamTimer { get; private set; }

    private void AdvanceNativeHostTime(NativeBattleFrameCadence? cadence = null)
    {
        if (Outcome == BattleOutcome.Active && NativeHostCallbacks is long callbacks)
        {
            NativeHostCallbacks = checked(callbacks + 1);
            if (NativeExamTimer is { } timer)
            {
                NativeExamTimer = timer.AdvanceBattleClockFrame(cadence ?? NativeBattleFrameCadence.Original);
            }
        }
    }
}
