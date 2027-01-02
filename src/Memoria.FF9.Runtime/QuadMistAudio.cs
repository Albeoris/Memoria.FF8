namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Session
{
    private const int QuadMistSong = 66;

    private void StartQuadMistAudio()
    {
        if (Progress.Music.Current is { } track)
        {
            Sound?.Invoke(new FieldSound(0x0800, track.Id, 0, 0, 0));
        }
        Sound?.Invoke(new FieldSound(0x1880, 0, 0, 0, 0));
        Sound?.Invoke(new FieldSound(0x18c0, 1, 0, 0, 0));
        Sound?.Invoke(new FieldSound(0x2100, -1, 0, 0, 0));
        Sound?.Invoke(new FieldSound(0, QuadMistSong, 0, 0, 0));
    }

    private void StopQuadMistAudio()
    {
        Sound?.Invoke(new FieldSound(0x0100, QuadMistSong, 0, 0, 0));
        if (Progress.Music.Suspended != null)
        {
            Sound?.Invoke(new FieldSound(0x0900, -1, 0, 0, 0));
        }
        Sound?.Invoke(new FieldSound(0x1980, 0, 0, 0, 0));
        Sound?.Invoke(new FieldSound(0x19c0, 1, 0, 0, 0));
    }
}

public sealed partial class QuadMistMatch
{
    private const int CoinDelay = 30;
    private const int CoinLandingDelay = CoinDelay - (40 / TicksPerStep + 1);

    private enum Cue
    {
        Deselect = 101,
        Select = 1047,
        Perfect = 1852,
        Cursor = 1853,
        Warning = 1854,
        Cancel = 1855,
        CardGet = 1856,
        CardMove = 1857,
        Coin = 1858,
        Wall = 1859,
        Flash = 1861,
        Combo = 1862,
        Impact = 1863,
        Win = 2331,
        Loss = 2332,
        Draw = 2333
    }

    private static void Play(Action<FieldSound>? sound, Cue cue)
    {
        int attributes = cue is Cue.Select or Cue.Deselect ? 0x800000 : 0;
        sound?.Invoke(new FieldSound(0xd000, (int)cue, attributes, 128, 127));
    }

    private void PlayAnimationSounds(Action<FieldSound>? sound, int previousTick, bool skip)
    {
        if (Phase is QuadMistPhase.Blocks or QuadMistPhase.Coin && DealTick is >= 15 and <= 39 && (DealTick - 15) % 6 == 0)
        {
            Play(sound, Cue.CardMove);
        }
        if (Phase == QuadMistPhase.Blocks && DealTick > 0 && Delay % BlockSteps == 0)
        {
            Play(sound, Cue.Wall);
        }
        if (Phase == QuadMistPhase.Opponent && SelectionTick >= 0 && SelectionTick / 8 * 4 < FakeSelections && SelectionTick % 8 < TicksPerStep)
        {
            Play(sound, Cue.CardMove);
        }
        if (Phase == QuadMistPhase.Score && (Delay == 0 || skip))
        {
            Play(sound, ResultSound);
        }
        if (Phase == QuadMistPhase.Coin && (Delay == CoinLandingDelay || skip && Delay > CoinLandingDelay))
        {
            sound?.Invoke(new FieldSound(0x5100, (int)Cue.Coin, 0, 0, 0));
        }
        if (Phase != QuadMistPhase.Battle || Defender < 0)
        {
            return;
        }

        // The animation clock advances several ticks at once. Only play cues crossed
        // by this step, including the first step after restoring a game.
        bool Crossed(int tick) => previousTick < tick && DuelTick >= tick;
        if (Crossed(ImpactTick))
        {
            Play(sound, Cue.Impact);
        }
        if (Crossed(FlashTick) || DirectFlips != 0 && Crossed(DirectTick))
        {
            Play(sound, Cue.Flash);
        }
        if (Combo != 0 && Crossed(ComboTick))
        {
            Play(sound, Cue.Combo);
        }
    }

    private void PlayPlacement(Action<FieldSound>? sound)
    {
        Play(sound, Cue.CardMove);
        if (Phase == QuadMistPhase.Battle && Defender < 0 && Flipped != 0)
        {
            Play(sound, Cue.Flash);
        }
    }

    private Cue ResultSound => Result switch
    {
        QuadMistResult.Win => Perfect ? Cue.Perfect : Cue.Win,
        QuadMistResult.Loss => Cue.Loss,
        _ => Cue.Draw
    };
}
