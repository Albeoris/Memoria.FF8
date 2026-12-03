using Memoria.FF7.Runtime;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private double battleResultsExitTicks;

    internal int BattleResultsExitAlpha => Math.Min(255, (int)battleResultsExitTicks * 6);

    private void ConfirmPresentedBattleResult(Ff7Session session, Ff7BattleSession battle)
    {
        if (battle.Outcome == Ff7BattleOutcome.Victory)
        {
            battleResultsExitTicks = 1;
            return;
        }
        SettlePresentedBattle(session, battle);
    }

    private bool AdvanceBattleResultsExit(GameTime gameTime, Ff7Session session, Ff7BattleSession battle)
    {
        if (battleResultsExitTicks == 0)
        {
            return false;
        }
        battleResultsExitTicks += Math.Min(gameTime.ElapsedGameTime.TotalSeconds, 0.25) * 60;
        if (battleResultsExitTicks >= 45)
        {
            SettlePresentedBattle(session, battle);
        }
        else
        {
            UpdateAudio();
        }
        return true;
    }

    private void SettlePresentedBattle(Ff7Session session, Ff7BattleSession battle)
    {
        bool continueAutoPlay = AutoPlayRunning && !AutoPlayPaused;
        if (!TrySettleMixedBattle(battle))
        {
            if (battle.Outcome == Ff7BattleOutcome.Victory)
            {
                session.ConfirmBattleVictory();
            }
            else if (battle.Outcome == Ff7BattleOutcome.Escaped)
            {
                session.ConfirmBattleEscape();
            }
            else if (battle.ReturnsAfterDefeat)
            {
                session.ConfirmBattleDefeat();
            }
            else
            {
                StopAudio();
                autoPlay = null;
                Session = null;
                session.Dispose();
                titleSelection = 1;
            }
        }
        tickRemainder = 0;
        restoredNativeBattle = null;
        ResetBattlePresentation();
        sharedInput.SuppressHeldUiInput();
        if (continueAutoPlay)
        {
            if (Session is not null && autoPlay is null)
            {
                ApplyAutoPlayCommand("start", continueAttempt: true);
            }
            autoPlay?.ResetIdleDeadline();
        }
    }
}
