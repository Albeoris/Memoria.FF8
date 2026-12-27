using Memoria.FF7.Runtime;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal static class CrossoverFf9Affinity
{
    private static readonly (BattleCondition Nine, uint Seven)[] Conditions =
    [
        (BattleCondition.Death, Ff7NativeBattleActionResolver.Death),
        (BattleCondition.Sleep, Ff7NativeBattleActionResolver.Sleep),
        (BattleCondition.Poison, Ff7NativeBattleActionResolver.Poison),
        (BattleCondition.Confuse, Ff7NativeBattleStatuses.Confusion),
        (BattleCondition.Silence, Ff7NativeBattleStatuses.Silence),
        (BattleCondition.Haste, Ff7NativeBattleStatuses.Haste),
        (BattleCondition.Slow, Ff7NativeBattleActionResolver.Slow),
        (BattleCondition.Stop, Ff7NativeBattleStatuses.Stop),
        (BattleCondition.Mini, Ff7NativeBattleStatuses.Small),
        (BattleCondition.GradualPetrify, Ff7NativeBattleStatuses.SlowNumb),
        (BattleCondition.Petrify, Ff7NativeBattleStatuses.Petrify),
        (BattleCondition.Regen, Ff7NativeBattleStatuses.Regen),
        (BattleCondition.Protect, Ff7NativeBattleStatuses.Barrier),
        (BattleCondition.Shell, Ff7NativeBattleStatuses.MagicBarrier),
        (BattleCondition.Reflect, Ff7NativeBattleStatuses.Reflect),
        (BattleCondition.Doom, Ff7NativeBattleStatuses.DeathSentence),
        (BattleCondition.Berserk, Ff7NativeBattleStatuses.Berserk),
        (BattleCondition.Blind, Ff7NativeBattleActionResolver.Darkness)
    ];

    internal static uint SevenStatuses(uint ix)
    {
        uint result = 0;
        foreach ((BattleCondition nine, uint seven) in Conditions)
        {
            if ((ix & (uint)nine) != 0)
            {
                result |= seven;
            }
        }
        return result;
    }

    internal static uint NineStatuses(uint vii)
    {
        uint result = 0;
        foreach ((BattleCondition nine, uint seven) in Conditions)
        {
            if ((vii & seven) != 0)
            {
                result |= (uint)nine;
            }
        }
        return result;
    }

    // Fire, Ice, Lightning and Earth occupy the same bits. VII places Poison
    // and Gravity before Water, Wind and Holy. Shadow has no VII element.
    internal static ushort SevenElements(byte ix) => (ushort)((ix & 15) | (ix & 0x70) << 2);
    internal static byte NineElements(ushort vii) => vii == ushort.MaxValue ? (byte)0 : (byte)((vii & 15) | (vii & 0x1C0) >> 2);

    internal static BattleCondition FromEight(ushort saved, uint battle)
    {
        BattleCondition result = (BattleCondition)NineStatuses(Ff7GuestBattleStatuses.ToHostStatuses(saved, battle));
        if ((saved & Ff7OriginSavedStatusRules.Zombie) != 0)
        {
            result |= BattleCondition.Zombie;
        }
        if ((battle & Ff7GuestBattleStatuses.OriginFloat) != 0)
        {
            result |= BattleCondition.Float;
        }
        return result;
    }

    internal static ushort ToEight(BattleCondition statuses, ushort previous)
    {
        ushort saved = Ff7GuestBattleStatuses.ToOrigin(SevenStatuses((uint)statuses), previous);
        return (ushort)((saved & ~Ff7OriginSavedStatusRules.Zombie) | ((statuses & BattleCondition.Zombie) != 0 ? Ff7OriginSavedStatusRules.Zombie : 0));
    }
}
