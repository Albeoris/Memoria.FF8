namespace Memoria.FF8.Audio;

/// <summary>Maps queued output frames back to source positions, including pauses, underruns and loop boundaries.</summary>
public sealed class AudioPlaybackTimeline
{
    private const int Capacity = 16384;
    private const int PageSize = 512;
    private readonly long[]? positions;
    private readonly long[]?[]? pages;
    private long count;
    private long initial;
    private long firstChangedFrame = long.MaxValue;

    public AudioPlaybackTimeline() : this(false)
    {
    }

    internal AudioPlaybackTimeline(bool incrementalHistory)
    {
        if (incrementalHistory)
        {
            pages = new long[Capacity / PageSize][];
        }
        else
        {
            positions = new long[Capacity];
        }
    }

    public long RecordedFrames => count;

    public void Reset(long position)
    {
        initial = position;
        count = 0;
        firstChangedFrame = long.MaxValue;
    }

    public void Record(long position)
    {
        int index = (int)(count % Capacity);
        if (positions is not null)
        {
            positions[index] = position;
        }
        else if (position != initial || firstChangedFrame != long.MaxValue)
        {
            firstChangedFrame = Math.Min(firstChangedFrame, count);
            (pages![index / PageSize] ??= new long[PageSize])[index % PageSize] = position;
        }
        count++;
    }

    public long PositionBeforeQueuedFrames(int queuedFrames)
    {
        if (queuedFrames < 0 || queuedFrames >= Capacity)
        {
            throw new ArgumentOutOfRangeException(nameof(queuedFrames));
        }
        long index = count - queuedFrames - 1;
        if (index < 0)
        {
            return initial;
        }
        int slot = (int)(index % Capacity);
        if (positions is not null)
        {
            return positions[slot];
        }
        return index < firstChangedFrame ? initial : pages![slot / PageSize]![slot % PageSize];
    }
}
