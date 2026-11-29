namespace Memoria.FF8.Runtime;

/// <summary>Source-owned repeat selection and equipped cost rules shared by battle hosts.</summary>
public static class NativeBattleMagicRepetition
{
    private const uint ExpendDouble = 0x20;
    private const uint ExpendTriple = 0x40;

    public static IReadOnlyList<int> NativeCounts(uint statuses, int available)
    {
        if (available <= 0)
        {
            return [];
        }
        List<int> counts = [1];
        if ((statuses & 0x20000) != 0)
        {
            counts.Add(2);
        }
        if ((statuses & 0x40000) != 0)
        {
            counts.Add(3);
        }
        return counts;
    }

    public static IReadOnlyList<int> PlayerCounts(uint statuses, int available, uint passives)
    {
        return NativeCounts(statuses, available).Select(count => AffordableCasts(count, available, passives)).Distinct().Order().ToArray();
    }

    public static IReadOnlyList<int> PlayerCounts(uint statuses, int available, uint passives, bool infiniteMagic, bool unlimitedMagic)
    {
        return PlayerCounts(statuses, available, passives);
    }

    internal static int AffordableCasts(int casts, int available, uint passives)
    {
        while (casts > 0 && Cost(casts, passives) > available)
        {
            casts--;
        }
        return casts;
    }

    public static int Cost(int casts, uint passives)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(casts);
        if (casts is 2 or 3)
        {
            if ((passives & ExpendTriple) != 0)
            {
                return 1;
            }
            if ((passives & ExpendDouble) != 0)
            {
                return casts - 1;
            }
        }
        return casts;
    }

    public static int Cost(int casts, uint passives, bool infiniteMagic, bool unlimitedMagic)
    {
        return Cost(casts, passives);
    }

    public static bool AdmitsRepeat(uint statuses, int ordinal)
    {
        return ordinal == 1 || ordinal == 2 && (statuses & 0x60000) != 0 || ordinal == 3 && (statuses & 0x40000) != 0;
    }
}
