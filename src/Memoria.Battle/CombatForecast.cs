namespace Memoria.Battle;

/// <summary>Expected amounts for one contact. Condition masks are expressed in the provider's status bank.</summary>
public readonly record struct CombatForecast(double Damage, double Healing, double Revival, ulong Added, ulong Removed, bool BlocksElement);

/// <summary>The same sample population for initiative-independent decisions in visiting party commands.</summary>
public struct CombatForecastSamples
{
    public const int Phases = byte.MaxValue + 1;
    private long damage;
    private long healing;
    private long revival;
    private ulong added;
    private ulong removed;

    public void Add(long amount, long revivedHp, long maximumHp, ulong addedStatuses, ulong removedStatuses)
    {
        damage += amount;
        healing += Math.Max(0, -amount);
        if (revivedHp > 0)
        {
            revival += maximumHp + revivedHp;
        }
        added |= addedStatuses;
        removed |= removedStatuses;
    }

    public readonly CombatForecast Result(bool blocksElement)
    {
        return new((double)damage / Phases, (double)healing / Phases, (double)revival / Phases, added, removed, blocksElement);
    }
}
