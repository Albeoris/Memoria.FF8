using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private Ff9FieldAudio? battleAudio;
    private Ff9Battle? soundingBattle;

    // Set up before the first tick, including when opening and command frames
    // are both processed in one presentation update.
    private void PrepareBattleAudio(Ff9Battle? battle)
    {
        if (!audioEnabled || ReferenceEquals(soundingBattle, battle))
        {
            return;
        }

        DisposeBattleAudio();
        if (battle != null)
        {
            battleAudio = new Ff9FieldAudio(audio, resources, mediaToolsDirectory, error => Notice($"Battle sound unavailable. {error.Message}"));
            soundingBattle = battle;
            battle.Sound += battleAudio.Dispatch;
        }
    }

    public void UpdateBattleAudio(Ff9Battle? battle, TimeSpan elapsed, bool pause)
    {
        PrepareBattleAudio(battle);
        battleAudio?.Update(elapsed, pause);
    }

    private void DisposeBattleAudio()
    {
        if (soundingBattle != null && battleAudio != null)
        {
            soundingBattle.Sound -= battleAudio.Dispatch;
            battleAudio.Dispose();
            battleAudio = null;
            soundingBattle = null;
        }
    }
}
