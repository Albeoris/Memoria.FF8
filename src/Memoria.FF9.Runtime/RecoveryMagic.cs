using Memoria.FF9.Formats;

namespace Memoria.FF9.Runtime;

/// <summary>Shared spell math. Battles and field menus apply their own targeting and status rules.</summary>
internal static class RecoveryMagic
{
    internal static int Cost(BattleAttack spell, bool highCost)
    {
        return highCost && (spell.Type & 4) != 0 ? spell.MpCost * 4 : spell.MpCost;
    }

    internal static int Roll(int magic, int level, GameplayRandom random)
    {
        return magic + random.Word() % (1 + ((level + magic) >> 3));
    }

    internal static int Heal(int power, int multiplier, bool concentrate, bool split, bool mini = false)
    {
        if (concentrate)
        {
            multiplier += multiplier / 2;
        }
        if (mini)
        {
            multiplier /= 2;
        }
        if (split)
        {
            multiplier /= 2;
        }
        return Math.Min(9999, power * multiplier);
    }

    internal static int Revive(int maximum, int spirit, int power, bool concentrate)
    {
        return Math.Min(9999, maximum * (spirit + power) / (concentrate ? 50 : 100));
    }
}
