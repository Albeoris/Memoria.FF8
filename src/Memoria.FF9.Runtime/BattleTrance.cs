using Memoria.Battle;

namespace Memoria.FF9.Runtime;

internal static class BattleTrance
{
    public static bool Enabled(PartyMember member, byte[] globals)
    {
        return globals[16] != 0 && (member.Category & 16) == 0 && (member.Slot != 2 || globals[17] == 0);
    }

    public static bool CanEnter(BattleCondition statuses)
    {
        const BattleCondition blocked = BattleCondition.Petrify | BattleCondition.Venom | BattleCondition.Zombie | BattleCondition.Stop | BattleCondition.Trance | BattleCondition.Freeze | BattleCondition.Death;
        return (statuses & blocked) == 0;
    }

    public static bool CanCharge(int spirit, BattleCondition statuses) => spirit > 0 && CanEnter(statuses);

    public static int Charge(int current, int spirit, bool highTide, Func<int> randomWord)
    {
        return Math.Min(byte.MaxValue, current + (highTide ? spirit : randomWord() % spirit));
    }

    public static int Remaining(int current, int level, int spirit, bool doubleCast)
    {
        int cost = unchecked((byte)((300 - level) / Math.Max(1, spirit) * 10));
        return Math.Max(0, current - (doubleCast ? cost / 2 : cost));
    }

    public static byte Exit(int current, bool active) => active ? (byte)0 : checked((byte)current);

    public static int Boost(int strength) => strength + strength / 2;

    public static int Weapon(int? slot, int strength) => slot == 3 ? strength * 2 : strength;
}

public sealed partial class Ff9Session
{
    public CombatGaugeRules? Trance(PartyMember member)
    {
        if (!BattleTrance.Enabled(member, Machine.Globals))
        {
            return null;
        }
        int level = member.Level;
        int spirit = member.Spirit;
        bool highTide = member.HasSupport(SupportAbility.HighTide);
        bool clear = (Catalog.Statuses[8].Clear & (uint)BattleCondition.Trance) != 0;
        int slot = member.Slot;
        return new CombatGaugeRules(new CombatGauge(checked((byte)member.Trance), false), ReceiveHit, Spend, gauge => BattleTrance.Exit(gauge.Value, gauge.Active), gauge => clear ? gauge with { Active = false } : gauge)
        {
            ActiveCondition = CombatCondition.Trance,
            WeaponPower = (gauge, conditions, power) => gauge.Active
                ? BattleTrance.Weapon(slot, (conditions & (CombatCondition.Mini | CombatCondition.Berserk)) == 0 ? BattleTrance.Boost(power) : power)
                : power
        };

        CombatGauge ReceiveHit(CombatGauge gauge, CombatCondition conditions, int damage, int maximumHp, Func<int> randomWord)
        {
            if (gauge.Active || !BattleTrance.CanCharge(spirit, (BattleCondition)Ff9BattleProfile.Conditions.Write(conditions)))
            {
                return gauge;
            }
            int amount = BattleTrance.Charge(gauge.Value, spirit, highTide, randomWord);
            return new CombatGauge((byte)amount, amount == byte.MaxValue);
        }

        CombatGauge Spend(CombatGauge gauge, bool doubleCast)
        {
            if (!gauge.Active)
            {
                return gauge;
            }
            int amount = BattleTrance.Remaining(gauge.Value, level, spirit, doubleCast);
            return new CombatGauge((byte)amount, amount > 0);
        }
    }
}
