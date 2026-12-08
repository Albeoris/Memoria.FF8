using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record BattleEnemyVariantRandom([property: JsonRequired] ImmutableArray<uint> State, [property: JsonRequired] int NextIndex)
{
    private const int WordCount = 624;
    private const int Shift = 397;

    public static BattleEnemyVariantRandom Seed(uint seed)
    {
        uint[] words = new uint[WordCount];
        words[0] = seed;
        for (int index = 1; index < words.Length; index++)
        {
            uint previous = words[index - 1];
            words[index] = unchecked(1812433253u * (previous ^ previous >> 30) + (uint)index);
        }
        return new(words.ToImmutableArray(), WordCount);
    }

    public void Validate()
    {
        if (State.IsDefault || State.Length != WordCount || State.All(word => word == 0) || NextIndex is < 0 or > WordCount || (NextIndex & 1) != 0)
        {
            throw new InvalidDataException("Enemy variant chance requires its complete retained Mersenne Twister state.");
        }
    }

    public BattleEnemyVariantRandom DrawPercent(out double sample)
    {
        BattleEnemyVariantRandom cursor = NextIndex == WordCount ? Twist() : this;
        uint low = Temper(cursor.State[cursor.NextIndex]);
        uint high = Temper(cursor.State[cursor.NextIndex + 1]);
        ulong bits = ((ulong)high << 21) | (low >> 11);
        sample = bits * (100.0 / 9007199254740992.0);
        return cursor with { NextIndex = cursor.NextIndex + 2 };
    }

    private BattleEnemyVariantRandom Twist()
    {
        uint[] words = State.ToArray();
        for (int index = 0; index < WordCount; index++)
        {
            uint combined = (words[index] & 0x80000000u) | (words[(index + 1) % WordCount] & 0x7fffffffu);
            words[index] = words[(index + Shift) % WordCount] ^ (combined >> 1) ^ ((combined & 1) == 0 ? 0u : 0x9908b0dfu);
        }
        return new(words.ToImmutableArray(), 0);
    }

    private static uint Temper(uint value)
    {
        value ^= value >> 11;
        value ^= (value << 7) & 0x9d2c5680u;
        value ^= (value << 15) & 0xefc60000u;
        return value ^ (value >> 18);
    }
}
