using Memoria.Battle;

namespace Memoria.FF9.Runtime;

/// <summary>Source selection runs on admission and again before each authored follow-up.</summary>
public readonly record struct BattleGuestSelection(BattleUnit Actor, IReadOnlyList<BattleUnit> Units, int Requested, Func<int> RandomByte)
{
    internal Ff9Battle? Host { get; init; }

    public CombatForecast Forecast(BattleGuestCommand command, BattleUnit recipient, int targets)
    {
        return (Host ?? throw new InvalidOperationException("Command previews require a battle owner.")).ForecastGuestMagic(Actor, command, recipient, targets);
    }

    internal static int RandomIndex(int roll, int count) => roll * count >> 8;

    public static double RandomShare(int index, int count)
    {
        int hits = 0;
        for (int roll = 0; roll <= byte.MaxValue; roll++)
        {
            if (RandomIndex(roll, count) == index)
            {
                hits++;
            }
        }
        return hits / 256.0;
    }

    public int Targets(BattleGuestCommand step)
    {
        CombatTargeting targeting = Ff9BattleProfile.Targets(step.Attack);
        int candidates = 0;
        foreach (BattleUnit unit in Units)
        {
            if (!unit.Active || !unit.Targetable || unit.Hidden || !unit.Alive && !targeting.Revive || step.CanTarget?.Invoke(unit) == false)
            {
                continue;
            }
            if (targeting.Scope == TargetScope.Self ? unit == Actor : targeting.Scope == TargetScope.Everyone || unit.IsPlayer == targeting.Allies)
            {
                candidates |= unit.Mask;
            }
        }
        if (step.RandomTarget || targeting.Scope is TargetScope.Group or TargetScope.Everyone)
        {
            return candidates;
        }
        if (candidates != 0 && step.PickSingle != null && targeting.Scope != TargetScope.Self)
        {
            BattleUnit choice = step.PickSingle(Units.Where(unit => (candidates & unit.Mask) != 0).ToArray());
            return candidates & choice.Mask;
        }
        int targets = (candidates & Requested) != 0 ? candidates & Requested : candidates;
        return targets & -targets;
    }
}
