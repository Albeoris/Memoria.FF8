using Memoria.Battle;
using Memoria.Battle.Profiles;
using Memoria.FF7.Runtime;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal static class CrossoverFf9Affinity
{
    internal static uint SevenStatuses(uint ix) => (uint)Ff7BattleProfile.Conditions.Write(Ff9BattleProfile.Conditions.Read(ix));

    internal static uint NineStatuses(uint vii) => (uint)Ff9BattleProfile.Conditions.Write(Ff7BattleProfile.Conditions.Read(vii));

    internal static ushort SevenElements(byte ix) => Ff7BattleProfile.Elements(Ff9BattleProfile.Elements(ix));

    internal static byte NineElements(ushort vii) => Ff9BattleProfile.Elements(Ff7BattleProfile.Elements(vii));

    internal static BattleCondition FromEight(ushort saved, uint battle)
    {
        CombatCondition conditions = Ff8BattleProfile.Conditions.Read(Ff8BattleProfile.Pack(saved, battle));
        return (BattleCondition)Ff9BattleProfile.Conditions.Write(conditions);
    }

    internal static ushort ToEight(BattleCondition statuses, ushort previous)
    {
        CombatCondition conditions = Ff9BattleProfile.Conditions.Read((uint)statuses);
        return (ushort)Ff8BattleProfile.Conditions.Merge(previous, conditions, Ff9BattleProfile.Conditions.Supported & Ff8BattleProfile.Conditions.Read(byte.MaxValue));
    }

    internal static ulong TacticStatuses(ulong statuses, ulong original = 0)
    {
        ulong packed = Ff8BattleProfile.Conditions.Merge(original, Ff9BattleProfile.Conditions.Read(statuses), Ff9BattleProfile.Conditions.Supported);
        return (packed & byte.MaxValue) | ((packed >> 8) << 16);
    }
}
