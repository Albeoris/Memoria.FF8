namespace Memoria.FF9.Runtime;

internal enum BattleSoundSource
{
    Effect,
    Chant,
    Attack,
    Hit,
    General
}

internal readonly record struct BattleSoundCue(BattleSoundSource Source, int Effect, int Index, bool Stop = false, int Pitch = 0);

internal sealed partial class Ff9BattleEffectNative
{
    private readonly List<BattleSoundCue> sounds = [];
    private readonly List<(int Attribute, BattleSoundCue Sound)> channels = [];
    private int chant;
    private int soundRate;

    private BattleSoundCue[] TakeSounds()
    {
        if (sounds.Count == 0)
        {
            return [];
        }

        BattleSoundCue[] result = sounds.ToArray();
        sounds.Clear();
        return result;
    }

    private void SoundCommand(int operation, int index, int attribute)
    {
        switch (operation)
        {
            case 0:
                Queue(new BattleSoundCue(BattleSoundSource.Effect, cue.Id, index, Pitch: soundRate == 3 ? -32 : 0));
                break;
            case 1:
                Queue(new BattleSoundCue(BattleSoundSource.Chant, cue.Id, (index & 0xFFFFFF) * 3 + chant++));
                break;
            case 2:
                for (int i = channels.Count - 1; i >= 0; i--)
                {
                    if (channels[i].Attribute == attribute)
                    {
                        sounds.Add(channels[i].Sound with { Stop = true });
                        channels.RemoveAt(i);
                    }
                }
                break;
        }

        void Queue(BattleSoundCue sound)
        {
            channels.Add((attribute, sound));
            sounds.Add(sound);
        }
    }
}
