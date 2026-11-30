using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Memoria.FF8;

internal sealed record EffectComponentFrameReport(string Scope, int ObservedPresentedFrameCount, int PresentedFrameCount, int IntervalCount, double ElapsedMilliseconds, double IntervalMilliseconds, double EffectiveFps, double MedianIntervalMilliseconds, double P95IntervalMilliseconds, double MaximumIntervalMilliseconds, int IntervalsBelow50Fps, int IntervalsBelowTargetFps, int TargetFps, string BoundaryPolicy)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DiagnosticPacingSummary? PresentationPacing { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EffectComponentProcessWork? ProcessWorkThroughReport { get; init; }
}

internal sealed record EffectComponentProcessWork(double CpuMilliseconds, long AllocatedBytes, int[] Collections);

internal sealed class EffectComponentFrameMeasurements
{
    internal const int MaximumTimestampCount = 65_536;
    private readonly int targetFps;
    private const string Scope = "installed-source-controlled-component-gpu-presentation";
    private const string BoundaryPolicy = "Only whole consecutive successful-present intervals with both endpoints inside dispatch through first drain are included. The first in-window presentation seeds the interval boundary; admission and trailing boundary intervals are excluded without clipping. Retrospectively observed tail presentations are excluded.";
    private readonly double timestampFrequency;
    private readonly long[] timestamps;
    private long started;
    private int count;
    private bool invalid;
    private DiagnosticPresentationPacing? pacing;
    private EffectComponentProcessWork? startWork;

    internal EffectComponentFrameMeasurements(double timestampFrequency, int maximumTimestamps = MaximumTimestampCount, int targetFps = 60)
    {
        if (!double.IsFinite(timestampFrequency) || timestampFrequency <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(timestampFrequency), "Presentation timestamps require a finite positive frequency.");
        }
        if (maximumTimestamps is < 2 or > MaximumTimestampCount)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumTimestamps), "Presentation timestamp storage must remain within the supported finite budget.");
        }
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(targetFps);
        this.targetFps = targetFps;
        this.timestampFrequency = timestampFrequency;
        timestamps = new long[maximumTimestamps];
    }

    internal bool IsActive { get; private set; }

    internal void Begin(long timestamp, bool observeProcessWork = false)
    {
        if (IsActive)
        {
            throw new InvalidOperationException("A component presentation measurement is already active.");
        }
        if (timestamp < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(timestamp));
        }
        started = timestamp;
        count = 0;
        invalid = false;
        pacing = null;
        startWork = observeProcessWork ? SampleProcessWork() : null;
        IsActive = true;
    }

    internal void Presented(long timestamp, long presentBegin = 0, long presentEnd = 0, PresentationPacerObservation pacer = default, DiagnosticHostFramePhases? phases = null)
    {
        if (!IsActive)
        {
            return;
        }
        if (timestamp < started || count > 0 && timestamp <= timestamps[count - 1])
        {
            invalid = true;
            throw new InvalidDataException("Successful presentation timestamps must increase monotonically within the active component window.");
        }
        if (count == timestamps.Length)
        {
            invalid = true;
            throw new InvalidDataException("Component presentation timestamp collection exceeded its finite budget.");
        }
        if (count > 0)
        {
            double milliseconds = (timestamp - timestamps[count - 1]) * (1000d / timestampFrequency);
            if (!double.IsFinite(milliseconds) || milliseconds <= 0)
            {
                invalid = true;
                throw new InvalidDataException("Component presentation duration is not finite and positive.");
            }
        }
        if (phases.HasValue)
        {
            if (pacing is null)
            {
                pacing = new(checked((long)timestampFrequency), timestamps.Length - 1, timestamp, pacer);
            }
            else
            {
                pacing.Record(count + 1, timestamp, presentBegin, presentEnd, pacer, phases);
            }
        }
        timestamps[count++] = timestamp;
    }

    internal EffectComponentFrameReport Complete(long? timestamp = null)
    {
        if (!IsActive)
        {
            throw new InvalidOperationException("No component presentation measurement is active.");
        }
        if (invalid)
        {
            throw new InvalidDataException("Invalid or overflowing presentation samples cannot produce a valid component FPS report.");
        }
        long completed = timestamp ?? (count == 0 ? started : timestamps[count - 1]);
        if (completed < started)
        {
            throw new InvalidDataException("The component completion boundary precedes dispatch.");
        }
        int included = 0;
        while (included < count && timestamps[included] <= completed)
        {
            included++;
        }
        if (included < 2)
        {
            throw new InvalidDataException("The component has no whole successful-present interval inside its active window.");
        }
        double[] intervals = new double[included - 1];
        int below50 = 0;
        int belowTarget = 0;
        for (int index = 0; index < intervals.Length; index++)
        {
            double milliseconds = Milliseconds(timestamps[index + 1] - timestamps[index]);
            intervals[index] = milliseconds;
            below50 += milliseconds > 20 ? 1 : 0;
            belowTarget += milliseconds > 1000d / targetFps ? 1 : 0;
        }
        double duration = Milliseconds(timestamps[included - 1] - timestamps[0]);
        double elapsed = Milliseconds(completed - started);
        double effectiveFps = intervals.Length * 1000d / duration;
        if (!double.IsFinite(effectiveFps) || effectiveFps <= 0)
        {
            throw new InvalidDataException("Component presentation FPS is not finite and positive.");
        }
        Array.Sort(intervals);
        int middle = intervals.Length / 2;
        double median = intervals.Length % 2 == 0 ? intervals[middle - 1] + (intervals[middle] - intervals[middle - 1]) / 2 : intervals[middle];
        double p95 = intervals[checked((int)Math.Ceiling(intervals.Length * 0.95)) - 1];
        EffectComponentFrameReport report = new(Scope, count, included, intervals.Length, elapsed, duration, effectiveFps, median, p95, intervals[^1], below50, belowTarget, targetFps, BoundaryPolicy)
        {
            PresentationPacing = pacing?.Complete(completed),
            ProcessWorkThroughReport = CompleteProcessWork()
        };
        IsActive = false;
        return report;
    }

    private EffectComponentProcessWork? CompleteProcessWork()
    {
        if (startWork is not { } start)
        {
            return null;
        }
        EffectComponentProcessWork finish = SampleProcessWork();
        return new(finish.CpuMilliseconds - start.CpuMilliseconds, finish.AllocatedBytes - start.AllocatedBytes, finish.Collections.Select((value, index) => value - start.Collections[index]).ToArray());
    }

    private static EffectComponentProcessWork SampleProcessWork()
    {
        using Process process = Process.GetCurrentProcess();
        return new(process.TotalProcessorTime.TotalMilliseconds, GC.GetTotalAllocatedBytes(), Enumerable.Range(0, GC.MaxGeneration + 1).Select(GC.CollectionCount).ToArray());
    }

    private double Milliseconds(long ticks)
    {
        double milliseconds = ticks * (1000d / timestampFrequency);
        if (!double.IsFinite(milliseconds) || milliseconds <= 0)
        {
            throw new InvalidDataException("Component presentation duration is not finite and positive.");
        }
        return milliseconds;
    }
}
