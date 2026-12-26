using System.Numerics;
using Memoria.FF9.Formats;

namespace Memoria.FF9.Runtime;

internal sealed record BattleReflection(int Sources, int Direct, int Destinations, int[] Counts, int Effect)
{
    public int FirstTargets => Direct != 0 ? Direct : Destinations;
}

public sealed partial class Ff9Battle
{
    private BattleReflection? ReflectSpell(int targets, BattleAttack ability)
    {
        if ((ability.Category & 1) == 0)
        {
            return null;
        }

        int sources = 0;
        foreach (BattleUnit unit in Units)
        {
            if ((targets & unit.Mask) != 0 && unit.Has(BattleCondition.Reflect) && !unit.Has(BattleCondition.Petrify))
            {
                sources |= unit.Mask;
            }
        }
        if (sources == 0)
        {
            return null;
        }

        bool toParty = (targets & 240) != 0;
        BattleUnit[] choices = Units.Where(unit => unit.IsPlayer == toParty && unit.Active && unit.Alive && unit.Targetable && (targets & unit.Mask) == 0).ToArray();
        if (choices.Length == 0)
        {
            return null;
        }

        // Every reflector picks independently. Several reflections can land
        // on the same actor, with one damage roll for the combined hit.
        int[] counts = new int[8];
        int destinations = 0;
        int returns = BitOperations.PopCount((uint)sources);
        for (int i = 0; i < returns; i++)
        {
            BattleUnit destination = choices[_random.Byte() % choices.Length];
            destinations |= destination.Mask;
            counts[destination.Slot]++;
        }
        return new BattleReflection(sources, targets & ~sources, destinations, counts, ability.VisualId);
    }
}
