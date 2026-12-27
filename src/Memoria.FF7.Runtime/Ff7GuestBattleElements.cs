using Memoria.Battle.Profiles;

namespace Memoria.FF7.Runtime;

/// <summary>Translates shared elemental identities at the boundary of a mixed hit.</summary>
public static class Ff7GuestBattleElements
{
    public static ushort ToHost(byte elements) => Ff7BattleProfile.Elements(Ff8BattleProfile.Elements(elements));

    public static byte ToOrigin(ushort elements) => Ff8BattleProfile.Elements(Ff7BattleProfile.Elements(elements));

    internal static int DefenseAdjustment(ushort elements, IReadOnlyList<int> originDefenses)
    {
        byte origin = ToOrigin(elements);
        if (origin == 0)
        {
            return 0;
        }
        // The FFVIII attack consumer uses the lowest elemental bit when more than one is set.
        int index = System.Numerics.BitOperations.TrailingZeroCount((uint)origin);
        return 800 - originDefenses[index];
    }
}
