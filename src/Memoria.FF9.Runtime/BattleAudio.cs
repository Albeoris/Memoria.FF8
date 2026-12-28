using Memoria.FF9.Formats;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Battle
{
    public event Action<FieldSound>? Sound;

    public bool MusicFaded { get; private set; }

    public static FieldSound MuteMusic => new(0x8601, 0, 0, 0, 0);

    private void MenuSound(int id)
    {
        Sound?.Invoke(new FieldSound(0xd000, id, 0, 128, 127));
    }

    private void FadeMusic()
    {
        MusicFaded = true;
        Sound?.Invoke(MuteMusic with { Parameter = 30 });
    }

    // Sound requests are sampled along with the picture, then delivered once
    // at simulation time, independent of presentation speed and frame drops.
    private void TickSounds(BattlePerformance performance)
    {
        if (Sound == null)
        {
            return;
        }

        if (performance.Sequence != null && performance.Sequence.Sounds.TryGetValue(Frame - performance.Timing.Start, out BattleVisualStep sound))
        {
            Sound(new FieldSound(0xd000, sound.Value, 0, 128, sound.Y));
        }

        foreach (BattlePerformance.Playback effect in performance.Effects)
        {
            int index = Frame - effect.Start;
            if ((uint)index >= effect.Frames.Count)
            {
                continue;
            }

            foreach (BattleSoundCue cue in effect.Frames[index].Sounds)
            {
                int id = cue.Source switch
                {
                    BattleSoundSource.Attack => Resources.Assets.WeaponSound(cue.Index, false),
                    BattleSoundSource.Hit => Resources.Assets.WeaponSound(cue.Index, true),
                    BattleSoundSource.General => cue.Index,
                    BattleSoundSource.Chant => Resources.Assets.SpecialEffectSound(null, cue.Index),
                    BattleSoundSource.Effect => Resources.Assets.SpecialEffectSound(cue.Effect, cue.Index),
                    _ => throw new InvalidDataException("Invalid battle sound source.")
                };
                if (id < 0)
                {
                    continue;
                }

                Sound(new FieldSound(cue.Stop ? 0x5100 : 0xd000, id, 0, 128, 127));
                if (!cue.Stop && cue.Pitch != 0)
                {
                    Sound(new FieldSound(0x9203, id, 0, cue.Pitch, 0));
                }
            }
        }
    }
}
