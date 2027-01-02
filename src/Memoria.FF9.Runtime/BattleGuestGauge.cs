using Memoria.Battle;

namespace Memoria.FF9.Runtime;

/// <summary>The encounter owns the current gauge. All transitions are supplied by the visiting participant.</summary>
public sealed class BattleGuestGauge(CombatGaugeRules rules)
{
    public CombatGauge Current { get; private set; } = rules.Initial;

    public void ReceiveHit(int damage, int maximumHp, uint statuses, Func<int> randomWord)
    {
        Current = rules.ReceiveHit(Current, Ff9BattleProfile.Conditions.Read(statuses), damage, maximumHp, randomWord);
    }

    public void KnockOut()
    {
        Current = rules.KnockOut(Current);
    }

    public bool TryConsume()
    {
        if (!Current.Active || rules.Consume == null)
        {
            return false;
        }
        Current = rules.Consume(Current);
        return true;
    }
}
