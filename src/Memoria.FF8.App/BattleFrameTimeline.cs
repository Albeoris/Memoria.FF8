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
    private readonly long interpolationBuffer;
    private readonly long initialPhase;
    private static readonly long NativePairTicks = Stopwatch.Frequency * 4 / NativeRateNumerator;

    internal BattleFrameTimeline(long firstCallback, long beginsAt, int displayRate, float? displayedPhase = null, long interpolationBuffer = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(displayRate);
        ArgumentOutOfRangeException.ThrowIfNegative(interpolationBuffer);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(interpolationBuffer, NativePairTicks / 2);
        this.firstCallback = firstCallback;
        this.beginsAt = displayedPhase.HasValue ? beginsAt : beginsAt + interpolationBuffer;
        this.displayRate = displayRate;
        this.interpolationBuffer = displayedPhase.HasValue ? interpolationBuffer : 0;
        initialPhase = (long)((double)(displayedPhase ?? 0) * (2 * Stopwatch.Frequency));
        phaseDenominator = checked(displayRate * 2);
    }

    internal static float? ReadStartingPhase(long sourceCallback, BattleSceneRecordedPhase? displayed)
    {
        if (displayed is not { } visible)
        {
            return null;
        }
        return visible.Position.Callback == sourceCallback - 1 ? visible.Position.Phase : 0;
    }

    internal static bool NeedsSourceAlignment(BattleSceneFrameWindow window, long openingCallback, long expectedCallback, long missingTicks)
    {
        long newest = window.Current.Source.Callback;
        if (missingTicks < NativePairTicks / 2 || newest <= openingCallback ||
            !window.TryGetInterval(newest, out BattleSceneEndpoint? previous, out _))
        {
            return false;
        }
        return expectedCallback < previous.Source.Callback || expectedCallback > newest;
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
        long displayElapsed = Offset(slot);
        long callback;
        float phase;
        bool firstTwoSlots;
        if (interpolationBuffer == 0 && initialPhase == 0)
        {
            callback = Math.DivRem(slot * NativeRateNumerator, phaseDenominator, out long phaseUnits);
            phase = (float)phaseUnits / phaseDenominator;
            long firstSlot = (callback * phaseDenominator + NativeRateNumerator - 1) / NativeRateNumerator;
            firstTwoSlots = slot - firstSlot <= 1;
        }
        else
        {
            // Build playback lead over two native intervals without reversing the visible pose.
            long accumulatedBuffer = Math.Min(displayElapsed, NativePairTicks) * interpolationBuffer / NativePairTicks;
            long sourceTime = initialPhase + (displayElapsed - accumulatedBuffer) * NativeRateNumerator;
            long interval = 2 * Stopwatch.Frequency;
            callback = Math.DivRem(sourceTime, interval, out long phaseUnits);
            phase = (float)phaseUnits / interval;
            firstTwoSlots = phaseUnits * displayRate < 2 * Stopwatch.Frequency * NativeRateNumerator;
        }
        int leadAt120 = firstTwoSlots ? 4 : 3;
        long deadline = beginsAt + displayElapsed;
        long prepareAt = deadline - leadAt120 * Stopwatch.Frequency / 120;
        return new(firstCallback + callback, phase, deadline, prepareAt);
    }

    private long Offset(long slot)
    {
        long ticks = Math.DivRem(slot * Stopwatch.Frequency, displayRate, out long remainder);
        return remainder > 0 ? ticks + 1 : ticks;
    }
}
