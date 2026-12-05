namespace Memoria.FF8.Runtime;

public static class NativeBattleMonsterActionRules
{
    public static bool RollCard(uint hp, uint maximumHp, int rateMultiplier, Func<byte> nextRandomByte)
    {
        ulong chance = (256UL - 255UL * hp / maximumHp) * (uint)rateMultiplier;
        byte roll = nextRandomByte();
        return chance != 0 && chance >= roll;
    }

    public static bool RollDevour(uint targetHp, int eaterHp, Func<byte> nextRandomByte)
    {
        if (eaterHp <= 0 || targetHp > eaterHp)
        {
            return false;
        }
        long threshold = 255L * (eaterHp - targetHp) / eaterHp;
        byte roll = nextRandomByte();
        return threshold != 0 && threshold >= roll;
    }

    public static int DevourHp(int currentHp, NativeDevourHpRule? rule, byte recipeByte, byte? savedFirstWeapon, int actorModelId)
    {
        if (rule is null)
        {
            return currentHp;
        }
        int multiplier = rule.BaseMultiplier;
        if (recipeByte == 0 && savedFirstWeapon == rule.SavedFirstWeapon)
        {
            multiplier = rule.EmptyRecipeByteMultiplier;
        }
        else if (recipeByte != 0 && actorModelId == rule.NativeCharacter)
        {
            multiplier = rule.NonemptyRecipeByteMultiplier;
        }
        return unchecked(currentHp * multiplier);
    }

    public static BattleNativeCharacterGrowth ApplyDevourGrowth(BattleNativeCharacterGrowth growth, BattleNativeDevourEffect effect, int permanentStatIncrement, bool levelBasedStatBonuses)
    {
        int[] gains = Enumerable.Range(0, 6).Select(index => (effect.StatFlags & (1 << index)) != 0 ? permanentStatIncrement : 0).ToArray();
        return growth.Add(NativeStatBonusSources.Devour, effect.HitPointBonus, gains, levelBasedStatBonuses);
    }
}
