using System.Collections.Immutable;
using Memoria.FF8.Audio;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed class ChocoboJourneyAudio(PcmAudioOutput output, Func<int, ImmutableArray<byte>> readWave) : IDisposable
{
    private const int EncounterWave = 117;
    private const int BattleStartWave = 115;
    private const int MissWave = 112;
    private const int HitWave = 114;
    private const int WinWave = 110;
    private const int LossWave = 113;
    private const int MogWave = 120;
    private const int FindWave = 121;
    private const int LevelUpWave = 111;

    private readonly Dictionary<int, DecodedWave?> effects = [];
    private PcmAudioOutput.Buffer? playing;
    private bool unavailable;

    internal static int? Cue(ChocoboWorldPlayState before, ChocoboWorldPlayState after)
    {
        if (after.Level > before.Level)
        {
            return LevelUpWave;
        }
        if (before.Phase == ChocoboWorldPhase.Event && before.EventKind == 6 && !after.ClassCounts.AsSpan().SequenceEqual(before.ClassCounts.AsSpan()))
        {
            return FindWave;
        }
        if (after.Phase == ChocoboWorldPhase.Battle)
        {
            ChocoboJourneyBattleCue current = ChocoboJourneyCues.Battle(after);
            if (before.Phase != ChocoboWorldPhase.Battle)
            {
                return BattleStartWave;
            }
            if (ChocoboJourneyCues.Battle(before) != current)
            {
                return current switch
                {
                    ChocoboJourneyBattleCue.BokoHit or ChocoboJourneyBattleCue.EnemyHit => ChocoboJourneyCues.Damage(after) == 0 ? MissWave : HitWave,
                    ChocoboJourneyBattleCue.Win => WinWave,
                    ChocoboJourneyBattleCue.Loss => LossWave,
                    ChocoboJourneyBattleCue.MogAssists => MogWave,
                    _ => null
                };
            }
        }
        if (after.Phase == ChocoboWorldPhase.Event && before.Phase != ChocoboWorldPhase.Event)
        {
            return EncounterWave;
        }
        return null;
    }

    internal void Update(int percent)
    {
        if (playing is null)
        {
            return;
        }
        if (percent == 0 || !playing.IsPlaying)
        {
            Stop();
            return;
        }
        int gain = FieldAudioPresentation.OutputGain(0, percent);
        if (playing.GainValue != gain)
        {
            playing.Volume(gain);
        }
    }

    internal void Play(int id, int percent)
    {
        if (unavailable || percent == 0)
        {
            return;
        }
        try
        {
            if (!effects.TryGetValue(id, out DecodedWave? effect))
            {
                ImmutableArray<byte> content = readWave(id);
                effect = content.IsDefaultOrEmpty ? null : WaveFileDecoder.Read(content.ToArray());
                effects.Add(id, effect);
            }
            if (effect is not null)
            {
                Stop();
                playing = output.Create(effect.Pcm, effect.SampleRate, effect.Channels, output.Effects);
                playing.Volume(FieldAudioPresentation.OutputGain(0, percent));
                playing.Play(loop: false);
            }
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or InvalidOperationException or NotSupportedException or DllNotFoundException)
        {
            Stop();
            unavailable = true;
            Console.Error.WriteLine(exception.Message);
        }
    }

    internal void Stop()
    {
        playing?.Dispose();
        playing = null;
    }

    public void Dispose()
    {
        Stop();
        effects.Clear();
    }
}
