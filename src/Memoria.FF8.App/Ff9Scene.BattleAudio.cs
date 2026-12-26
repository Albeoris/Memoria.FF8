using Memoria.FF8.Media;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private Ff9BattleAudio? battleAudio;

    // Set up before the first tick, including when opening and command frames
    // are both processed in one presentation update.
    private void PrepareBattleAudio(Ff9Battle? battle)
    {
        if (!audioEnabled || ReferenceEquals(battleAudio?.Battle, battle))
        {
            return;
        }

        DisposeBattleAudio();
        if (battle != null)
        {
            battleAudio = new Ff9BattleAudio(battle, audio, mediaToolsDirectory, error => Notice($"Battle sound unavailable. {error.Message}"));
        }
    }

    public void UpdateBattleAudio(Ff9Battle? battle, TimeSpan elapsed, bool pause)
    {
        PrepareBattleAudio(battle);
        battleAudio?.Update(elapsed, pause);
    }

    private void DisposeBattleAudio()
    {
        battleAudio?.Dispose();
        battleAudio = null;
    }
}

internal sealed class Ff9BattleAudio : IDisposable
{
    private readonly Ff9FieldAudio voices;

    public Ff9Battle Battle { get; }

    public Ff9BattleAudio(Ff9Battle battle, PcmAudioOutput output, string tools, Action<Exception> report)
    {
        Battle = battle;
        voices = new Ff9FieldAudio(output, battle.Resources.Assets, tools, report);
        Battle.Sound += voices.Dispatch;
    }

    public void Update(TimeSpan elapsed, bool pause)
    {
        voices.Update(elapsed, pause);
    }

    public void Dispose()
    {
        Battle.Sound -= voices.Dispatch;
        voices.Dispose();
    }
}
