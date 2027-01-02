using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal enum Ff7OpeningStage
{
    Complete,
    PublisherMovie,
    SquareMovie,
    Credits,
    ExplosionMovie,
    Logo
}

/// <summary>Owns the cold-start presentation, outside the playable session and its save state.</summary>
internal sealed class Ff7OpeningSequence
{
    public Ff7OpeningStage Stage { get; private set; } = Ff7OpeningStage.PublisherMovie;
    public TimeSpan Elapsed { get; private set; }
    public int Milliseconds => (int)Elapsed.TotalMilliseconds;

    public static bool ShouldPlay(LaunchOptions options)
    {
        return !options.Ff7StartNewGame && options.CrossoverStatePath is null && StartupSequence.ShouldPlay(options);
    }

    public string? MovieName => Stage switch
    {
        Ff7OpeningStage.PublisherMovie => "eidoslogo",
        Ff7OpeningStage.SquareMovie => "sqlogo",
        Ff7OpeningStage.ExplosionMovie => "explode",
        _ => null
    };

    public bool HandleInput(InputFrame input)
    {
        if (Stage == Ff7OpeningStage.Complete || !input.Confirm && !input.Cancel)
        {
            return false;
        }
        if (!input.Cancel && Stage is Ff7OpeningStage.PublisherMovie or Ff7OpeningStage.SquareMovie)
        {
            Next();
        }
        else
        {
            Stage = Ff7OpeningStage.Complete;
        }
        return true;
    }

    public void Advance(TimeSpan elapsed, int durationMilliseconds)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(elapsed, TimeSpan.Zero);
        Elapsed += elapsed;
        if (Elapsed.TotalMilliseconds >= durationMilliseconds)
        {
            Next();
        }
    }

    public void Next()
    {
        Stage = Stage switch
        {
            Ff7OpeningStage.PublisherMovie => Ff7OpeningStage.SquareMovie,
            Ff7OpeningStage.SquareMovie => Ff7OpeningStage.Credits,
            Ff7OpeningStage.Credits => Ff7OpeningStage.ExplosionMovie,
            Ff7OpeningStage.ExplosionMovie => Ff7OpeningStage.Logo,
            Ff7OpeningStage.Logo => Ff7OpeningStage.SquareMovie,
            _ => Ff7OpeningStage.Complete
        };
        Elapsed = TimeSpan.Zero;
    }
}
