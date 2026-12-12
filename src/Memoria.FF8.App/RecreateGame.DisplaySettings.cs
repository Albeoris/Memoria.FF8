using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private readonly PresentationTiming presentationTiming = new();
    private bool battlePresentationUpdated;
    private BattleSession? acceleratedBattleTimingOwner;
    private TimeSpan acceleratedBattleOverflow;
    private bool CanAdvanceBattleRenderPhase => fieldEditor?.Paused != true && !focusPaused && !discardFocusElapsed && !updateSave.Paused && !userPaused && !dialogContext.IsBusy && !dialogInputBlocked && pendingCapture is null && battleEntryTransition is null && !capturingControls && !fieldFaulted && !KnownScanReviewOwnsInput && autoPlay?.Paused != true;

    private bool HostMenuOpen => saveMenu.IsOpen || crossoverSetup is not null;
    private bool UsesFf8MenuFrameLimit => HostMenuOpen || playerMenuTransition is not null || startup.Active || session.State.Scene == SceneKind.Title || gameMenus?.IsOpen == true || battleDebug is not null || world?.ActiveTripleTriad is not null;

    private void ApplyDisplaySettings()
    {
        int frameLimit = InFf7 ? ff7Scene!.GetPresentationFrameLimit(uiPreferences, HostMenuOpen) : PresentationTiming.FrameLimit(uiPreferences, UsesFf8MenuFrameLimit, ActiveBattle is not null, session.State.Scene == SceneKind.WorldMap);
        ApplyPresentationSettings(uiPreferences, frameLimit, InvalidateSceneTargets);
    }

    private void InvalidateSceneTargets()
    {
        fieldGpu?.InvalidatePresentation();
        battleGpu?.InvalidatePresentation();
        ff7Scene?.InvalidateGraphicsPresentation();
    }

    private void UpdateDisplayFrame(GameTime gameTime)
    {
        BattleSession? battle = ActiveBattle;
        bool acceleratedBattle = RenderedAutoPlayBattleSpeed is > 1;
        if (!ReferenceEquals(acceleratedBattleTimingOwner, battle))
        {
            acceleratedBattleTimingOwner = acceleratedBattle ? battle : null;
            acceleratedBattleOverflow = TimeSpan.Zero;
        }
        TimeSpan workBudget = PresentationTiming.UpdateWorkBudget(appliedFrameLimit, acceleratedBattle);
        TimeSpan overflowBefore = presentationTiming.OverflowElapsed;
        presentationTiming.Accumulate(gameTime.ElapsedGameTime);
        if (acceleratedBattle)
        {
            acceleratedBattleOverflow += presentationTiming.OverflowElapsed - overflowBefore;
        }
        if (pendingCapture is not null)
        {
            presentationTiming.FreezePresentationFrame();
            return;
        }
        bool updated = false;
        battlePresentationUpdated = false;
        presentationTiming.RunUpdates(workBudget, () =>
        {
            gameplayClock.Configure(uiPreferences.FastForwardMultiplier, uiPreferences.BattleSpeedPercent);
            bool battleActive = ActiveBattle is not null;
            double nativeCallbackRate = battleActive ? BattlePresentationTiming.CallbacksPerSecond * gameplayClock.EffectiveSpeed(session.State.Scene, battle: true, battleMultiplier: RenderedAutoPlayBattleSpeed) : 0;
            return InFf7 ? PresentationTiming.UpdateStep(nativeCallbackRate) : PresentationTiming.Ff8UpdateStep(uiPreferences, session.State.Scene, UsesFf8MenuFrameLimit, battleActive, nativeCallbackRate);
        }, step =>
        {
            updated = true;
            UpdateGameFrame(new GameTime(presentationTiming.SimulationTotal, step, gameTime.IsRunningSlowly));
            return pendingBattleNative is null && battleEntryTransition is null && pendingCapture is null && playerMenuTransition is null && !playerLoadTransition.Active && !chocoboJourneyActive;
        });
        if (pendingBattleNative is null && ((updated && !battlePresentationUpdated) || !CanAdvanceBattleRenderPhase))
        {
            presentationTiming.FreezePresentationFrame();
        }
    }

    private double? ReadAcceleratedBattleClockOverflow(BattleSession? battle)
    {
        return battle is not null && ReferenceEquals(acceleratedBattleTimingOwner, battle)
            ? acceleratedBattleOverflow.TotalMilliseconds
            : null;
    }
}
