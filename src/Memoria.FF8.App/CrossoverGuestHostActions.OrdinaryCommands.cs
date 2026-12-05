using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverGuestHostActions : IFf7BattleGuestOrdinaryCommands
{
    public bool UsesWeaponAttack(ushort ability) => ability == CrossoverGuestAbilityCatalog.Key(28, 0);

    public bool PreservesOriginDefend(ushort ability) => (ability >> 8) == 254;

    public int ProjectTargetLevel(int currentLevel, byte power, int maximumLevel) => NativeBattleOrdinaryCommandRules.ProjectLevel(currentLevel, power, maximumLevel);

    public Ff7BattleGuestCompletionCost CompletionCost(ushort ability, int currentHp, int maximumHp)
    {
        return (ability >> 8) switch
        {
            28 => new(NativeBattleOrdinaryCommandRules.DarksideCost(maximumHp)),
            31 => new(currentHp, Eject: true),
            _ => default
        };
    }
}
