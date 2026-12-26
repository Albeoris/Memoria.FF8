namespace Memoria.FF7.Runtime;

public readonly record struct Ff7CoverCandidate(int Slot, int ChancePercent, uint Statuses);

/// <summary>Resolves native Cover rolls for available residents in the same battle group.</summary>
public static class Ff7NativeCover
{
    public static bool CanIntercept(uint statuses) => (statuses & 0x86805C45) == 0;

    public static int SelectTarget(int source, int target, ReadOnlySpan<Ff7CoverCandidate> candidates, Ff7BattleRng random)
    {
        ArgumentNullException.ThrowIfNull(random);
        Span<int> successful = stackalloc int[3];
        int count = 0;
        foreach (Ff7CoverCandidate candidate in candidates)
        {
            if (candidate.Slot == source || candidate.Slot == target || candidate.ChancePercent == 0 || !CanIntercept(candidate.Statuses))
            {
                continue;
            }
            if ((random.NextByte() * 100 >> 8) < candidate.ChancePercent)
            {
                successful[count++] = candidate.Slot;
            }
        }
        return count == 0 ? target : successful[random.NextByte() * count >> 8];
    }
}
