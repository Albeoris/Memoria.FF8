using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

/// <summary>Visual timing occupied by a Cure-family ring and its existing particle producers.</summary>
public sealed record NativeBattleCureRingTuning
{
    internal static NativeBattleCureRingTuning Stock { get; } = new();

    public int RingScale { get; init; } = 4096;
    public int RingEndTick { get; init; } = 20;
    public int GlowTicks { get; init; } = 20;
    public int GlowBrightness { get; init; } = 60;
    public int GlowFade { get; init; } = 3;
    public int SparkleFirstTick { get; init; } = 1;
    public int SparkleLastTick { get; init; } = 16;
    public ImmutableArray<int> MoteCounts { get; init; } = [1, 2, 3, 2];
    public bool GlintsEnabled { get; init; } = true;

    public void Validate()
    {
        if (RingScale is < 1 or > 8192 || RingEndTick is < 1 or > 60 || GlowTicks is < 0 or > 60 ||
            GlowBrightness is < 0 or > 127 || GlowFade is < 0 or > 127 || SparkleFirstTick is < 0 or > 60 ||
            SparkleLastTick < SparkleFirstTick || SparkleLastTick > 60 || MoteCounts.IsDefault || MoteCounts.Length != 4 ||
            MoteCounts.Any(count => count is < 0 or > 8))
        {
            throw new InvalidDataException("A recovery ring variant exceeds its visual timeline or particle limits.");
        }
    }
}
