namespace Memoria.FF9.Runtime;

/// <summary>A deterministic SplitMix64 stream. The saved state is shared by field scripts and battle commands.</summary>
public sealed class GameplayRandom
{
    public ulong State { get; set; }

    public int Byte() => (int)(Next() >> 24);

    public int Word() => (int)(Next() >> 16);

    public int Range(int maximum)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximum);
        return (int)(((ulong)Next() * (uint)maximum) >> 32);
    }

    private uint Next()
    {
        State = unchecked(State + 0x9E3779B97F4A7C15UL);
        return Sample(State);
    }

    internal static uint Sample(ulong value)
    {
        unchecked
        {
            value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9UL;
            value = (value ^ (value >> 27)) * 0x94D049BB133111EBUL;
            return (uint)((value ^ (value >> 31)) >> 32);
        }
    }
}
