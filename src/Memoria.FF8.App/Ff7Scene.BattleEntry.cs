using Memoria.FF7.Events;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private bool battleEntryObserved;
    private Ff7BattleSwirl? battleEntry;

    internal bool IsBattleEntryTransitionActive => battleEntry is not null;

    private void ObserveBattleEntry()
    {
        if (Session?.Battle is null)
        {
            DiscardOpeningBattle();
            battleEntryObserved = false;
            ResetBattleEntry();
        }
        else if (!battleEntryObserved)
        {
            battleEntryObserved = true;
            battleEntry = new();
        }
    }

    private bool UpdateBattleEntry(TimeSpan elapsed)
    {
        if (battleEntry is not { } entry)
        {
            return false;
        }
        Session!.AdvanceClock(elapsed);
        bool playSound = entry.Advance(elapsed);
        if (playSound)
        {
            Session!.Host.SubmitNativeAudio(new FieldAudioCommand(0xF1));
            if (audioEnabled)
            {
                PlayCachedBattleSound(43, 64);
            }
        }
        if (entry.Complete)
        {
            ResetBattleEntry();
            tickRemainder = 0;
            sharedInput.SuppressHeldUiInput();
        }
        UpdateAudio();
        return true;
    }

    private void ResetBattleEntry()
    {
        battleEntry?.Dispose();
        battleEntry = null;
    }
}
