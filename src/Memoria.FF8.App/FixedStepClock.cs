namespace Memoria.FF8;

/// <summary>Accumulates elapsed time, preserving unspent seconds when the next scene uses a different rate.</summary>
internal sealed class FixedStepClock
{
    private double accumulatedSeconds;

    public float Fraction(double rate) => CommittedPresentationTime.Fraction(accumulatedSeconds, rate);

    public void Accumulate(TimeSpan elapsed)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(elapsed, TimeSpan.Zero);
        accumulatedSeconds += elapsed.TotalSeconds;
    }

    public bool TryStep(double rate)
    {
        if (!double.IsFinite(rate) || rate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(rate));
        }
        double step = 1d / rate;
        if (accumulatedSeconds + 1e-9 < step)
        {
            return false;
        }
        accumulatedSeconds = Math.Max(0, accumulatedSeconds - step);
        return true;
    }

    public void Reset()
    {
        accumulatedSeconds = 0;
    }
}
