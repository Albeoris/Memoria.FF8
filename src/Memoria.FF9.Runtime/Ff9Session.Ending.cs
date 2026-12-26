using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public enum EndingPhase
{
    Movie,
    Captions,
    Credits,
    FinalImage,
    Complete
}

public sealed class EndingState
{
    public EndingPhase Phase { get; set; }
    public int Ticks { get; set; }

    internal static int CreditsTick(EndingHud hud) => (int)MathF.Ceiling(hud.CreditsStart * Ff9Session.FieldTicksPerSecond);
    internal static int CompletionTick(EndingHud hud) => (int)MathF.Ceiling(hud.LastFade.Duration * Ff9Session.FieldTicksPerSecond);

    public float CaptionTime(EndingHud hud, MovieState? movie)
    {
        int elapsed = Phase == EndingPhase.Credits ? CreditsTick(hud) + (movie?.Ticks ?? 0) : Ticks;
        return elapsed / (float)Ff9Session.FieldTicksPerSecond;
    }
}

public sealed partial class Ff9Session
{
    public bool GameCompleted => State.Ending?.Phase == EndingPhase.Complete;
    public bool Finished => GameCompleted || GameOver;

    private void StartEnding()
    {
        Sound?.Invoke(new FieldSound(0x0109, -1, 0, 0, 0));
        State.UserControl = false;
        State.Vibration = null;
        State.Ending = new EndingState();
        State.Movie = PrepareMovie(resources.Catalog.Ending.FirstMovie, 0, playing: true);
    }

    private void AdvanceEnding(EndingState ending)
    {
        EndingSequence sequence = resources.Catalog.Ending;
        switch (ending.Phase)
        {
            case EndingPhase.Movie:
            case EndingPhase.Credits:
                MovieState movie = State.Movie ?? throw new InvalidDataException("Missing active ending movie.");
                if (!movie.Ended)
                {
                    movie.Ticks++;
                }
                if (movie.Ended)
                {
                    State.Movie = null;
                    ending.Phase = ending.Phase == EndingPhase.Movie ? EndingPhase.Captions : EndingPhase.FinalImage;
                }
                break;
            case EndingPhase.Captions:
                if (++ending.Ticks >= EndingState.CreditsTick(resources.EndingHud))
                {
                    ending.Phase = EndingPhase.Credits;
                    ending.Ticks = 0;
                    State.Movie = PrepareMovie(sequence.SecondMovie, 0, playing: true);
                }
                break;
            case EndingPhase.FinalImage:
                if (++ending.Ticks >= EndingState.CompletionTick(resources.EndingHud))
                {
                    ending.Phase = EndingPhase.Complete;
                    Sound?.Invoke(new FieldSound(0, sequence.Song, 0, 0, 0));
                    Sound?.Invoke(new FieldSound(0xc401, sequence.Song, sequence.SongFade, 0, 127));
                }
                break;
            default:
                throw new InvalidDataException("Invalid ending state.");
        }
    }

    private void ValidateEnding(EndingState ending)
    {
        bool valid = ending.Phase switch
        {
            EndingPhase.Movie => MatchMovie(resources.Catalog.Ending.FirstMovie),
            EndingPhase.Credits => MatchMovie(resources.Catalog.Ending.SecondMovie),
            EndingPhase.Captions => State.Movie == null && ending.Ticks < EndingState.CreditsTick(resources.EndingHud),
            EndingPhase.FinalImage => State.Movie == null && ending.Ticks < EndingState.CompletionTick(resources.EndingHud),
            EndingPhase.Complete => State.Movie == null && ending.Ticks == EndingState.CompletionTick(resources.EndingHud),
            _ => false
        };
        if (!valid || ending.Ticks < 0 || GameOver || Battle != null || State.MenuOpen || World != null)
        {
            throw new InvalidDataException("Invalid saved ending.");
        }

        bool MatchMovie(int id)
        {
            if (ending.Ticks != 0 || State.Movie is not { Playing: true, Ticks: >= 0 } movie || id != movie.Id)
            {
                return false;
            }
            MovieTiming timing = ReadMovieTiming(id);
            return timing == movie.Timing && movie.Ticks <= movie.TotalTicks;
        }
    }
}
