namespace Memoria.FF8.Runtime;

public readonly record struct BattlePresentationCallbackStep(long Callbacks, long Subticks, bool HalfSubtick);

internal readonly record struct NativeBattleHostFrame(bool BattleLogic, bool BattleData, int FirstUiPoll, int UiPolls);

internal sealed class NativeBattleFrameCadence
{
    // These are host rate numerators over two. The shared denominator retains the original fractional clock format.
    internal const int OriginalRateNumerator = 31;
    internal const int Denominator = 2;
    internal static NativeBattleFrameCadence Original { get; } = new(OriginalRateNumerator, 1, 1);
    internal static NativeBattleFrameCadence Data30 { get; } = new(60, 2, 1);
    internal static NativeBattleFrameCadence Display60 { get; } = new(120, 4, 2);

    private readonly int numerator;
    private readonly int logicPeriod;
    private readonly int dataPeriod;

    private NativeBattleFrameCadence(int numerator, int logicPeriod, int dataPeriod)
    {
        this.numerator = numerator;
        this.logicPeriod = logicPeriod;
        this.dataPeriod = dataPeriod;
    }

    internal double CallbacksPerSecond => (double)numerator / Denominator;
    internal int UiPollsPerFrame => BattlePresentationTiming.NativeUiServicePollsPerCallback / logicPeriod;
    internal int UiWindowPublicationDivisor => logicPeriod;
    // The battle clock filters calls to 4701B0 independently of UI publication.
    internal int ExamClockCallsPerFrame => NativeExamTimerState.OriginalBattleClockCalls / logicPeriod;

    internal NativeBattleHostFrame Frame(long ordinal)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(ordinal);
        int phase = (int)(ordinal % logicPeriod);
        return new(phase == 0, phase % dataPeriod == 0, phase * UiPollsPerFrame, UiPollsPerFrame);
    }

    internal TimeSpan ElapsedForCallbacks(long callbacks)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(callbacks);
        long ticks = Math.DivRem(checked(callbacks * TimeSpan.TicksPerSecond * Denominator), numerator, out long remainder);
        return TimeSpan.FromTicks(remainder == 0 ? ticks : checked(ticks + 1));
    }

    internal TimeSpan ElapsedForUiPolls(int polls)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(polls);
        long ticks = (long)polls * TimeSpan.TicksPerSecond * Denominator / (numerator * UiPollsPerFrame);
        return TimeSpan.FromTicks(ticks);
    }

    internal BattlePresentationCallbackStep Advance(long subticks, bool halfSubtick, TimeSpan elapsed)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(elapsed.Ticks);
        if (subticks is < 0 or >= TimeSpan.TicksPerSecond)
        {
            throw new ArgumentOutOfRangeException(nameof(subticks));
        }
        long units = checked(Denominator * subticks + (halfSubtick ? 1 : 0) + numerator * elapsed.Ticks);
        long denominator = Denominator * TimeSpan.TicksPerSecond;
        long remainder = units % denominator;
        return new(units / denominator, remainder / Denominator, (remainder & 1) != 0);
    }
}

public static class BattlePresentationTiming
{
    // The original 47CE10 instruction callback interval is independent of the display and host update rate.
    public const int NativeUiServicePollsPerCallback = 4;
    public const double CallbacksPerSecond = (double)NativeBattleFrameCadence.OriginalRateNumerator / NativeBattleFrameCadence.Denominator;

    public static TimeSpan ElapsedForCallbacks(long callbacks) => NativeBattleFrameCadence.Original.ElapsedForCallbacks(callbacks);

    public static TimeSpan NativeUiElapsed(int polls) => NativeBattleFrameCadence.Original.ElapsedForUiPolls(polls);

    public static BattlePresentationCallbackStep Advance(long subticks, bool halfSubtick, TimeSpan elapsed) => NativeBattleFrameCadence.Original.Advance(subticks, halfSubtick, elapsed);
}
