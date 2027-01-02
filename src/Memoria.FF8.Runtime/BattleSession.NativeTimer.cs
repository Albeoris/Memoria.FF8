namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    private NativeExamTimerState? nativeExamTimer;
    private NativeExactTimer? advancedExamClock;

    public NativeExamTimerState? NativeExamTimer
    {
        get
        {
            if (advancedExamClock is { } clock)
            {
                NativeExamTimer = clock.Capture(nativeExamTimer!);
            }
            return nativeExamTimer;
        }
        private set
        {
            nativeExamTimer = value;
            advancedExamClock = null;
        }
    }

    private void AdvanceNativeHostTime(NativeBattleFrameCadence? cadence = null)
    {
        if (Outcome == BattleOutcome.Active && NativeHostCallbacks is long callbacks)
        {
            NativeHostCallbacks = checked(callbacks + 1);
            if (nativeExamTimer is { } timer)
            {
                // Logical turns can advance many times before anyone reads a detached display snapshot.
                cadence ??= NativeBattleFrameCadence.Original;
                if (advancedExamClock is null)
                {
                    timer.Validate();
                }
                if ((advancedExamClock ?? timer.ExactClock) is { } clock)
                {
                    advancedExamClock = clock.Advance(cadence.ExamClockCallsPerFrame);
                }
                else
                {
                    NativeExamTimer = timer.AdvanceBattleClockFrame(cadence);
                }
            }
        }
    }
}
