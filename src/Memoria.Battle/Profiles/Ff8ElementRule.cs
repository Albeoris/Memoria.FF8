using System.Numerics;

namespace Memoria.Battle.Profiles;

/// <summary>Element selection and defense operate in the junction table's bit order, before host affinity scaling.</summary>
public readonly record struct Ff8ElementRule(bool Average, byte ZombieMagicMask = 0, int ZombieMagicDefense = 0)
{
    public byte Select(byte mask) => Average ? mask : (byte)(mask & -mask);

    public int Defense(ReadOnlySpan<int> values, byte mask, bool zombie, bool magic)
    {
        uint elements = Select(mask);
        ArgumentOutOfRangeException.ThrowIfZero(elements, nameof(mask));
        int count = BitOperations.PopCount(elements);
        int total = 0;
        while (elements != 0)
        {
            int index = BitOperations.TrailingZeroCount(elements);
            total += zombie && magic && (ZombieMagicMask & (1 << index)) != 0
                ? ZombieMagicDefense
                : zombie && index == 7 ? 700 : values[index];
            elements &= elements - 1;
        }
        return total / count;
    }
}
