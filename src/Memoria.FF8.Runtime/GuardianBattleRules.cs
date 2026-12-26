namespace Memoria.FF8.Runtime;

public static class GuardianBattleRules
{
    public static bool CanFinish(long hp, long maximumHp, int damage, int? threshold, int resistance)
    {
        return threshold is int percent && damage > 0 && damage < hp && resistance < 200 &&
            (hp - damage) * 100 <= maximumHp * percent;
    }

    public static bool BlocksStatus(bool chronoGuard, bool deathGuard, bool undead, uint mask, bool battle)
    {
        // Permanent and timed status masks have different origins in the battle records.
        return chronoGuard && battle && (mask & 0xE) != 0 ||
            deathGuard && !undead && (mask & (battle ? 0x400u : 0x41u)) != 0;
    }

    public static GuardianAutoSummon AutomaticKind(BattleNativeAction? action)
    {
        return action switch
        {
            { Command: 245, ActionId: 0 } => GuardianAutoSummon.Odin,
            { Command: 245, ActionId: 1 } => GuardianAutoSummon.Phoenix,
            { Command: 245, ActionId: >= 7 and <= 10 } => GuardianAutoSummon.Gilgamesh,
            _ => GuardianAutoSummon.None
        };
    }
}
