namespace Memoria.FF8.Runtime;

public static class NativeBattleDrawRules
{
    public static NativeCharacterVitals Resolve(NativeCharacterVitals vitals, int row, int spell, int quantity, bool cast, out MagicStockMutation? mutation)
    {
        if (spell is < 1 or > 56 || quantity is < 0 or > 9)
        {
            throw new ArgumentOutOfRangeException(nameof(spell));
        }
        mutation = null;
        if (cast)
        {
            return vitals;
        }
        NativeCharacterVitals next = vitals.ChangeMagicStock(row, spell, quantity, MagicOperationReason.DrawStock, out MagicStockMutation result);
        mutation = result;
        return next;
    }

    public static int Quantity(int actorLevel, int sourceLevel, int magic, int spellResistance, int slotResistance, int randomByte, BattleDrawQuantityRule? rule = null, bool hasAssignedGuardianForce = false)
    {
        rule ??= BattleDrawQuantityRule.Original;
        int numerator = ((actorLevel - sourceLevel + 10) >> 1) - spellResistance + (randomByte & 31) + 1 + magic;
        if (hasAssignedGuardianForce && rule.AssignedGuardianForce is not null)
        {
            numerator += rule.AssignedGuardianForceBonus;
        }
        long quantity = (long)numerator * rule.Numerator / rule.Divisor;
        if (rule.SubtractSlotResistance)
        {
            quantity -= slotResistance;
        }
        return (int)Math.Clamp(quantity, 0, rule.Maximum);
    }

    public static int ScaleCast(int damage, byte random, BattleDrawCastRule? rule = null)
    {
        rule ??= BattleDrawCastRule.Original;
        return checked((int)((long)damage * ((random & rule.RandomMask) + rule.RandomBias) / rule.Divisor));
    }
}
