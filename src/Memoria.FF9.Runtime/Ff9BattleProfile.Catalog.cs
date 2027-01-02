using Memoria.Battle;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public static partial class Ff9BattleProfile
{
    public static CombatContact? DescribeContact(PartyCatalog catalog, int id)
    {
        if ((uint)id >= catalog.Abilities.Length)
        {
            return null;
        }
        BattleAttack action = catalog.Abilities[id];
        uint mask = action.AddedStatus < catalog.AddedStatuses.Length ? catalog.AddedStatuses[action.AddedStatus] : 0;
        return DescribeContact(action, mask);
    }
}
