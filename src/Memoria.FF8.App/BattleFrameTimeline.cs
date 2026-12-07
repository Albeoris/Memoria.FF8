using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal readonly record struct BattleFrameSample(long Callback, float Phase, long Deadline, long PrepareAt);

internal sealed class BattleFrameTimeline
{
    private const int NativeRateNumerator = (int)(BattlePresentationTiming.CallbacksPerSecond * 2);
    private readonly long firstCallback;
    private readonly long beginsAt;
    private readonly int displayRate;
    private readonly int phaseDenominator;

    internal BattleFrameTimeline(long firstCallback, long beginsAt, int displayRate)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(displayRate);
        this.firstCallback = firstCallback;
        this.beginsAt = beginsAt;
        this.displayRate = displayRate;
        phaseDenominator = checked(displayRate * 2);
    }

    internal static long AlignToDisplayedPhase(long timestamp, long sourceCallback, BattleSceneRecordedPhase? displayed)
    {
        if (displayed is { } visible && visible.Position.Callback == sourceCallback - 1)
        {
            // Start the absolute schedule at the phase already visible on the canonical target.
            return timestamp - (long)(visible.Position.Phase * Stopwatch.Frequency / BattlePresentationTiming.CallbacksPerSecond);
        }
        return timestamp;
    }

    internal bool TrySampleWindow(long timestamp, BattleSceneFrameWindow window, [NotNullWhen(true)] out BattleSceneEndpoint? previous, [NotNullWhen(true)] out BattleSceneEndpoint? current, out float phase)
    {
        long slot = SlotAt(timestamp);
        if (slot < 0)
        {
            previous = current = null;
            phase = 0;
            return false;
        }
        BattleFrameSample frame = At(slot);
        phase = frame.Phase;
        return window.TryGetInterval(frame.Callback, out previous, out current);
    }

    internal long SlotAt(long timestamp)
    {
        if (timestamp < beginsAt)
        {
            return -1;
        }
        return (timestamp - beginsAt) * displayRate / Stopwatch.Frequency;
    }

    internal BattleFrameSample At(long slot)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(slot);
        long offset = Math.DivRem(slot * NativeRateNumerator, phaseDenominator, out long phase);
        long firstSlot = (offset * phaseDenominator + NativeRateNumerator - 1) / NativeRateNumerator;
        int leadAt120 = slot - firstSlot <= 1 ? 4 : 3;
        long deadline = beginsAt + Offset(slot);
        long prepareAt = deadline - leadAt120 * Stopwatch.Frequency / 120;
        return new(firstCallback + offset, (float)phase / phaseDenominator, deadline, prepareAt);
    }

    private long Offset(long slot)
    {
        long ticks = Math.DivRem(slot * Stopwatch.Frequency, displayRate, out long remainder);
        return remainder > 0 ? ticks + 1 : ticks;
    }
}
