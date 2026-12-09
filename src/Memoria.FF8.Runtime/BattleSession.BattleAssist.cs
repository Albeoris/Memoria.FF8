namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    private void RefillAssistedParty()
    {
        if (definition.BattleAssist != BattleAssistMode.Remastered || Outcome != BattleOutcome.Active || !NativeEntryReady)
        {
            return;
        }

        foreach (BattleCombatant actor in allies)
        {
            if (!actor.IsAlive || actor.IsEjected || actor.CurrentHp <= 0)
            {
                continue;
            }
            if (actor.CurrentHp < actor.MaximumHp)
            {
                actor.SetRecoveredHitPoints(actor.MaximumHp);
            }
            if (actor.Atb < AtbMaximum && !actor.IsBusy && actor.CanAct)
            {
                actor.Atb = AtbMaximum;
            }
        }
    }
}
