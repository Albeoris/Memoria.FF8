using Memoria.FF8.Media;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    internal DecodedSampleCache<int, Ff9FieldAudio.Sample> SoundEffects { get; } = Ff9FieldAudio.CreateEffectCache();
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
            battleAudio = new Ff9BattleAudio(battle, audio, mediaToolsDirectory, error => Notice($"Battle sound unavailable. {error.Message}"), SoundEffects);
        }
    }

    public void UpdateAudio(Ff9Session session, Ff9FieldAudio? fieldAudio, TimeSpan elapsed, bool pause)
    {
        PrepareBattleAudio(session.Battle);
        if (session.Battle == null && !pause && !ShowingResult)
        {
            fieldAudio?.UpdateVoices(session.Field, session.State);
        }
        if (battleAudio is { MusicSelected: false } && battleEntry is not { MusicDue: false })
        {
            battleAudio.StartMusic(session.BattleMusic, fieldAudio);
        }
        fieldAudio?.Update(elapsed, pause || ShowingResult || battleAudio is { ReplacesMusic: true }, pauseEffects: battleAudio is { MusicSelected: true });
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
    private Ff9FieldAudio? continuingMusic;

    public Ff9Battle Battle { get; }
    public bool MusicSelected { get; private set; }
    public bool ReplacesMusic { get; private set; }

    public void StartMusic(int? track, Ff9FieldAudio? field)
    {
        MusicSelected = true;
        if (track.HasValue && track != field?.MusicId)
        {
            ReplacesMusic = true;
            voices.Dispatch(new FieldSound(0, track.Value, 0, 0, 0));
        }
        else
        {
            continuingMusic = field;
        }
        if (Battle.MusicFaded)
        {
            Dispatch(Ff9Battle.MuteMusic);
        }
    }

    private void Dispatch(FieldSound sound)
    {
        // A battle can keep the field track. A scripted fade must reach
        // its original channel without fading the paused field behind a new track.
        Ff9FieldAudio owner = sound.Command == 0x8601 && continuingMusic != null ? continuingMusic : voices;
        owner.Dispatch(sound);
    }

    public Ff9BattleAudio(Ff9Battle battle, PcmAudioOutput output, string tools, Action<Exception> report, DecodedSampleCache<int, Ff9FieldAudio.Sample>? effectsCache = null)
    {
        Battle = battle;
        voices = new Ff9FieldAudio(output, battle.Resources.Assets, tools, report, effectsCache);
        Battle.Sound += Dispatch;
        Battle.Voice += voices.PlayBattleVoice;
        Battle.VoicePriority = voices.VoicePriority;
    }

    public void Update(TimeSpan elapsed, bool pause)
    {
        voices.Update(elapsed, pause);
    }

    public void PlayEncounter()
    {
        for (int id = 636; id >= 634; id--)
        {
            voices.Dispatch(new FieldSound(0xd000, id, 0, 128, 127));
        }
    }

    public void Dispose()
    {
        Battle.Sound -= Dispatch;
        Battle.Voice -= voices.PlayBattleVoice;
        Battle.VoicePriority = null;
        voices.Dispose();
    }
}
