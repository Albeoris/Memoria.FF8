using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private BattleAudioPresentation? battleAudio;
    private BattleSession? diagnosticSoundPreparationBattle;
    private Task<Action>? diagnosticSoundPreparation;

    private void BeginDiagnosticBattleSoundPreparation(BattleSession battle)
    {
        if (fieldAudio is null || world?.IsDiagnosticBattle != true || !ReferenceEquals(world.Battle, battle) || ReferenceEquals(diagnosticSoundPreparationBattle, battle))
        {
            return;
        }
        IReadOnlyCollection<uint> effects = battle.ReadInitialAttackSoundEffects();
        if (effects.Count != 0)
        {
            Func<IReadOnlyCollection<uint>, Action> prepare = fieldAudio.CaptureBattleSoundPreparation();
            diagnosticSoundPreparationBattle = battle;
            diagnosticSoundPreparation = Task.Run(() => prepare(effects));
        }
    }

    private void SynchronizeBattleAudio()
    {
        SynchronizeBattleAudio(ActiveBattle);
    }

    private void SynchronizeBattleAudio(BattleSession? active)
    {
        if (fieldAudio is null)
        {
            return;
        }
        if (!ReferenceEquals(diagnosticSoundPreparationBattle, active))
        {
            diagnosticSoundPreparationBattle = null;
            diagnosticSoundPreparation = null;
        }
        else if (diagnosticSoundPreparation is { IsCompleted: true } prepared)
        {
            diagnosticSoundPreparation = null;
            if (prepared.IsCompletedSuccessfully)
            {
                prepared.Result();
            }
            else
            {
                _ = prepared.Exception;
            }
        }
        battleAudio ??= new BattleAudioPresentation(fieldAudio.PlayBattleModuleSound, fieldAudio.StopSounds, fieldAudio.PlayBattleMusicCommand, cue => fieldAudio.PlayUiSound((GameUi.MenuSound)cue), fieldAudio.StopBattleSoundVoice);
        battleAudio.Update(active);
    }
}
