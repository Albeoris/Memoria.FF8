namespace Memoria.FF8.Runtime;

public sealed record TripleTriadClockSetup(ushort InitialSeconds, byte IncrementSeconds)
{
    public TripleTriadTurnClock Start()
    {
        Validate();
        return new TripleTriadTurnClock(this, InitialSeconds * TripleTriadTurnClock.MicrosecondsPerSecond);
    }

    public void Validate()
    {
        if (InitialSeconds == 0)
        {
            throw new InvalidDataException("A Triple Triad clock requires a positive starting time.");
        }
    }
}

public sealed record TripleTriadTurnClock(TripleTriadClockSetup Setup, long RemainingMicroseconds)
{
    internal const long MicrosecondsPerSecond = 1_000_000;
    private const long MaximumFrameMicroseconds = 100_000;

    public long PlacementRemainingMicroseconds { get; init; }
    public bool Expired => RemainingMicroseconds <= -MicrosecondsPerSecond;
    public int DisplaySeconds => checked((int)((Math.Max(0, RemainingMicroseconds) + MicrosecondsPerSecond - 1) / MicrosecondsPerSecond));

    public TripleTriadTurnClock BeginHumanPlacement(TimeSpan duration)
    {
        if (Expired || PlacementRemainingMicroseconds > 0)
        {
            throw new InvalidOperationException("The Triple Triad clock is already resolving a human turn.");
        }
        ArgumentOutOfRangeException.ThrowIfLessThan(duration, TimeSpan.Zero);
        long placement = duration.Ticks / TimeSpan.TicksPerMicrosecond;
        return placement == 0 ? CompleteHumanPlacement() : this with { PlacementRemainingMicroseconds = placement };
    }

    public TripleTriadTurnClock Advance(TimeSpan elapsed, bool awaitingHumanTurn)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(elapsed, TimeSpan.Zero);
        if (Expired || elapsed == TimeSpan.Zero || !awaitingHumanTurn && PlacementRemainingMicroseconds == 0)
        {
            return this;
        }
        long frame = elapsed.Ticks / TimeSpan.TicksPerMicrosecond;
        long remaining = Math.Max(-MicrosecondsPerSecond, RemainingMicroseconds - Math.Min(frame, MaximumFrameMicroseconds));
        long placement = Math.Max(0, PlacementRemainingMicroseconds - frame);
        TripleTriadTurnClock next = this with
        {
            RemainingMicroseconds = remaining,
            PlacementRemainingMicroseconds = remaining <= -MicrosecondsPerSecond ? 0 : placement
        };
        return PlacementRemainingMicroseconds > 0 && placement == 0 && !next.Expired ? next.CompleteHumanPlacement() : next;
    }

    private TripleTriadTurnClock CompleteHumanPlacement()
    {
        return this with { RemainingMicroseconds = RemainingMicroseconds + Setup.IncrementSeconds * MicrosecondsPerSecond };
    }

    public void Validate(int handSize)
    {
        if (Setup is null)
        {
            throw new InvalidDataException("The Triple Triad clock requires its deal settings.");
        }
        Setup.Validate();
        long maximum = (Setup.InitialSeconds + handSize * Setup.IncrementSeconds) * MicrosecondsPerSecond;
        if (RemainingMicroseconds < -MicrosecondsPerSecond || RemainingMicroseconds > maximum || PlacementRemainingMicroseconds is < 0 or > 30 * MicrosecondsPerSecond || Expired && PlacementRemainingMicroseconds != 0)
        {
            throw new InvalidDataException("The Triple Triad clock contains invalid remaining time.");
        }
    }
}
