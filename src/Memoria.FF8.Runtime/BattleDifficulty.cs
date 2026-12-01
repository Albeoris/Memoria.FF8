namespace Memoria.FF8.Runtime;

public enum BattleDifficulty
{
    Normal,
    Hard,
    Hardcore
}

public static class BattleDifficultyRules
{
    public static bool ReducesEnemyMagicDamage(this BattleDifficulty difficulty) => difficulty == BattleDifficulty.Normal;

    public static bool SkipsRandomEnemyIdleTurns(this BattleDifficulty difficulty) => difficulty >= BattleDifficulty.Hard;

    public static bool PreservesOmegaTurnAfterPotion(this BattleDifficulty difficulty) => difficulty == BattleDifficulty.Hardcore;

    public static bool RequiresMemoriaSave(this BattleDifficulty difficulty) => difficulty != BattleDifficulty.Normal;
}
