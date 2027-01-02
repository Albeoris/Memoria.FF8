using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

public static class EndingTests
{
    public static void Run(string? gameRoot)
    {
        if (gameRoot == null)
        {
            return;
        }

        foreach (string language in new[] { "US", "UK", "FR", "GR", "IT", "ES", "JP" })
        {
            using Ff9Resources resources = new(gameRoot, language);
            EndingSequence sequence = resources.Catalog.Ending;
            Require(sequence == new EndingSequence(16000, 1042, 1043, 156, 90), "installed ending transition");
            Require(resources.MovieAudio(1042) == resources.FindAudio(Ff9SoundBank.Movie, 39), "first movie audio");
            Require(resources.MovieAudio(1043) == resources.FindAudio(Ff9SoundBank.Movie, language == "JP" ? 40 : 41), "localized credit audio");
            Require(resources.MovieAudio(269) == resources.FindAudio(Ff9SoundBank.Movie, 45), "map movie stream");
            EndingHud hud = resources.EndingHud;
            var slides = resources.ReadUiAtlas(hud.Atlas);
            var labels = resources.ReadUiAtlas("General Atlas");
            Require(hud.Slides.Count == 8 && hud.Slides.All(slide => slides.Sprites.ContainsKey(slide.Image.Sprite)), "localized captions");
            Require(hud.Labels.Count == 2 && hud.Labels.All(label => labels.Sprites.ContainsKey(label.Sprite)), "final labels");
            Require(hud.Slides[0].Opacity(1) == 0.75f && hud.Slides[0].Opacity(7) == 0, "fade curve");
            Require(hud.Slides.Count(slide => slide.Opacity(hud.CreditsStart) > 0) >= 2, "overlap across the movie transition");
            if (language == "US")
            {
                TestCompletion(resources);
            }
        }
    }

    private static void TestCompletion(Ff9Resources resources)
    {
        Ff9Session session = Ff9Session.NewGame(resources);
        session.ChangeField(3011);
        Ff9AutoPlayController controller = new(session);
        while (session.State.Ending == null && session.Progress.Ticks < 4000)
        {
            session.Tick(controller.NextInput());
        }
        Require(session.State.Ending?.Phase == EndingPhase.Movie && session.State.Movie?.Id == 1042, "last field event enters the ending");
        long start = session.Progress.Ticks;
        int frame = session.State.Frame;
        byte[] entry = session.Capture();
        Step(800, EndingPhase.Movie);
        Step(2796, EndingPhase.Captions);
        Step(630, EndingPhase.Captions);
        Step(1, EndingPhase.Credits);
        Require(session.State.Movie?.Id == 1043, "credits start during the last captions");
        Step(13551, EndingPhase.Credits);
        Step(1, EndingPhase.FinalImage);
        Step(59, EndingPhase.FinalImage);
        Require(!session.Finished, "the last frame must still fade in");
        List<FieldSound> sounds = [];
        session = Ff9Session.Restore(resources, session.Capture());
        session.Sound += sounds.Add;
        Require(new Ff9AutoPlayController(session).Advance(500) == 1, "stop on exact completion");
        Require(session.GameCompleted && !session.GameOver && session.Progress.Ticks == start + 17839, "complete after movies and fades");
        Require(sounds is [{ Command: 0, Id: 156 }, { Command: 0xc401, Parameter: 90, Balance: 127 }], "ending music starts once");
        byte[] final = session.Capture();
        session = Ff9Session.Restore(resources, final);
        Require(new Ff9AutoPlayController(session).Advance(60) == 0 && final.AsSpan().SequenceEqual(session.Capture()), "completed save is stable");

        session = Ff9Session.Restore(resources, entry);
        session.SkipMovie();
        Step(1, EndingPhase.Captions);
        Step(631, EndingPhase.Credits);
        session.SkipMovie();
        Step(1, EndingPhase.FinalImage);
        Step(60, EndingPhase.Complete);
        Require(session.GameCompleted, "skipping either movie still reaches the final image");

        void Step(int ticks, EndingPhase phase)
        {
            session = Ff9Session.Restore(resources, session.Capture());
            Ff9AutoPlayController resumed = new(session);
            while (ticks > 0)
            {
                int advanced = resumed.Advance(ticks);
                Require(advanced > 0, "ending continued before its final frame");
                ticks -= advanced;
            }
            Require(session.State.Ending?.Phase == phase && session.State.Frame == frame, $"ending phase {phase} suspends the field");
        }
    }

    private static void Require(bool condition, string description)
    {
        if (!condition)
        {
            throw new InvalidDataException($"FFIX ending check failed for {description}.");
        }
    }
}
