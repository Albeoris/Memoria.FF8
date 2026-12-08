using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

/// <summary>Visual timing occupied by a Cure-family ring and its existing particle producers.</summary>
public sealed record NativeBattleCureRingTuning
{
    internal static NativeBattleCureRingTuning Stock { get; } = new();

    public int RingScale { get; init; } = 4096;
    public int RingRadiusNumerator { get; init; } = 2;
    public int RingRadiusMaximum { get; init; } = 1024;
    public int RingAngleStep { get; init; } = 128;
    public int RingClimbAbove { get; init; } = 256;
    public int RingClimbTicks { get; init; } = 20;
    public int? SecondaryRingTick { get; init; }
    public int RingEndTick { get; init; } = 20;
    public int GlowTicks { get; init; } = 20;
    public int GlowBrightness { get; init; } = 60;
    public int GlowFade { get; init; } = 3;
    public int SparkleFirstTick { get; init; } = 1;
    public int SparkleLastTick { get; init; } = 16;
    public int SparkleScale { get; init; } = 4096;
    public int SparkleFrames { get; init; } = 8;
    public int SparkleSpread { get; init; } = 16;
    public int SparkleRiseMinimum { get; init; } = 16;
    public int SparkleRiseMaximum { get; init; } = 31;
    public ImmutableArray<int> MoteTicks { get; init; } = [2, 7, 9, 11];
    public ImmutableArray<int> MoteCounts { get; init; } = [1, 2, 3, 2];
    public int MoteRadiusNumerator { get; init; } = 3;
    public int MoteRadiusDenominator { get; init; } = 2;
    public int MoteRadiusMaximum { get; init; } = 1024;
    public int MoteDropMinimum { get; init; }
    public int MoteDropMaximum { get; init; } = 31;
    public int MoteRiseMinimum { get; init; } = 8;
    public int MoteRiseMaximum { get; init; } = 23;
    public bool GlintsEnabled { get; init; } = true;
    public int GlintLastTick { get; init; } = 10;
    public ImmutableArray<int> GlintTicks { get; init; } = [4, 7, 9, 11];
    public ImmutableArray<int> GlintCounts { get; init; } = [2, 3, 4, 2];

    public void Validate()
    {
        if (RingScale is < 1 or > 8192 || RingEndTick is < 1 or > 60 || RingRadiusNumerator is < 0 or > 8 ||
            RingRadiusMaximum is < 0 or > 4096 || RingAngleStep is < 0 or > 4095 || RingClimbAbove is < 0 or > 4096 ||
            RingClimbTicks is < 1 or > 60 || SecondaryRingTick is < 1 or > 15 ||
            GlowTicks is < 0 or > 60 || GlowBrightness is < 0 or > 127 || GlowFade is < 0 or > 127 ||
            SparkleFirstTick is < 0 or > 60 || SparkleLastTick < SparkleFirstTick || SparkleLastTick > 60 ||
            SparkleScale is < 1 or > 8192 || SparkleFrames is < 1 or > 16 || SparkleSpread is < 1 or > 100 ||
            !ValidRange(SparkleRiseMinimum, SparkleRiseMaximum, 100) || !ValidBands(MoteTicks, MoteCounts) ||
            MoteRadiusNumerator is < 0 or > 8 || MoteRadiusDenominator is < 1 or > 8 || MoteRadiusMaximum is < 0 or > 4096 ||
            !ValidRange(MoteDropMinimum, MoteDropMaximum, 48) || !ValidRange(MoteRiseMinimum, MoteRiseMaximum, 100) ||
            GlintLastTick is < 0 or > 60 || !ValidBands(GlintTicks, GlintCounts))
        {
            throw new InvalidDataException("A recovery ring variant exceeds its visual timeline, motion or particle limits.");
        }

        static bool ValidRange(int minimum, int maximum, int bound) => minimum >= 0 && maximum >= minimum && maximum <= bound;

        static bool ValidBands(ImmutableArray<int> ticks, ImmutableArray<int> counts)
        {
            return !ticks.IsDefault && ticks.Length == 4 && ticks[0] >= 0 && ticks[3] <= 120 &&
                ticks[0] < ticks[1] && ticks[1] < ticks[2] && ticks[2] < ticks[3] &&
                !counts.IsDefault && counts.Length == 4 && counts.All(count => count is >= 0 and <= 8);
        }
    }

    internal static int SpawnCount(int tick, ImmutableArray<int> starts, ImmutableArray<int> counts)
    {
        for (int band = starts.Length - 1; band >= 0; band--)
        {
            if (tick >= starts[band])
            {
                return counts[band];
            }
        }
        return 0;
    }
}
