using Memoria.Battle;

namespace Memoria.FF8.Runtime;

public static class NativeBattleDrawRules
{
    public static BattleNativeAction StockAction(byte selection, bool failed = false)
    {
        return new(failed ? (byte)0 : (byte)6, failed ? (ushort)9 : selection, -1, -1) { Name = "Draw", MagicId = failed ? (ushort)0 : (ushort)15, AttackType = 0, Power = 0, HitCount = 1, TargetFlags = null, AttackFlags = 3, DamagePresentation = 0, Element = 0, ElementPercent = null, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, Hit = null, Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = [], SupplementalRecord = [] };
    }

    public static NativeCharacterVitals Resolve(NativeCharacterVitals vitals, int row, int spell, int quantity, bool cast, out MagicStockMutation? mutation)
    {
        if (!vitals.SupportsStockedSpell(spell) || quantity is < 0 or > 100)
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
        long slotAdjustedNumerator = rule.SubtractSlotResistanceBeforeDivision ? (long)numerator - slotResistance : numerator;
        long quantity = slotAdjustedNumerator * rule.Numerator / rule.Divisor;
        if (rule.SubtractSlotResistance && !rule.SubtractSlotResistanceBeforeDivision)
        {
            quantity -= slotResistance;
        }
        return (int)Math.Clamp(quantity, 0, rule.Maximum);
    }

    internal static int ScaleCast(int damage, Func<byte> draw, BattleDrawCastRule? rule)
    {
        return ScaleCast(damage, rule?.ConsumeRandom == false ? (byte)0 : draw(), rule);
    }

    public static int ScaleCast(int damage, byte random, BattleDrawCastRule? rule = null)
    {
        rule ??= BattleDrawCastRule.Original;
        return BattleDamageRandomScaling.Scale(damage, random, rule.RandomMask, rule.RandomBias, rule.Divisor);
    }

    public static int SourceScore(int capacity, bool cast, Func<int, int> previewQuantity)
    {
        int score = 0;
        for (int random = 0; random < 32; random++)
        {
            int quantity = previewQuantity(random);
            if (quantity > 0)
            {
                score += cast ? 1 : Math.Min(capacity, quantity);
            }
        }
        return score;
    }

    public static int MaximumQuantity(BattleDrawQuantityRule? rule, int bonus)
    {
        return Math.Min(100, (rule ?? BattleDrawQuantityRule.Original).Maximum + bonus);
    }
}
