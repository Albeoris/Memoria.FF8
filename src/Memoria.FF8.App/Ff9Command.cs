using System.Globalization;
using Memoria.FF8.Runtime;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal static class Ff9Command
{
    internal static int Play(string[] args, bool headless)
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        string? language = null;
        string? resume = null;
        string? output = null;
        bool autoPlay = headless;
        long steps = long.MaxValue;
        LaunchOptions options = new();
        for (int i = 0; i < args.Length; i++)
        {
            string key = args[i];
            if (!headless && key == "--auto-play")
            {
                autoPlay = true;
                continue;
            }
            string Value()
            {
                if (++i == args.Length)
                {
                    throw new ArgumentException($"Missing value for {key}.");
                }
                return args[i];
            }
            if (!headless && options.WithPresentationArgument(key, Value) is { } presentation)
            {
                options = presentation;
                continue;
            }
            string value = Value();
            switch (key)
            {
                case "--game-dir":
                    root = value;
                    break;
                case "--language":
                    language = value;
                    break;
                case "--resume":
                    resume = Path.GetFullPath(value);
                    break;
                case "--output":
                    output = Path.GetFullPath(value);
                    break;
                case "--max-steps" when headless:
                    steps = long.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture);
                    ArgumentOutOfRangeException.ThrowIfLessThan(steps, 1);
                    break;
                default:
                    throw new ArgumentException($"Unknown FFIX option {key}.");
            }
        }

        if (string.IsNullOrWhiteSpace(root))
        {
            throw new ArgumentException("Select the FFIX installation with --game-dir or MEMORIA_FF9_GAME_DIR.");
        }
        if (resume != null && string.Equals(resume, output, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Choose a separate output file to preserve the input save.");
        }

        GraphicsHostReadiness.RequireBackend(options.RequestedGraphicsBackend);
        byte[]? saved = resume == null ? null : File.ReadAllBytes(resume);
        if (saved != null && language == null)
        {
            using MemoryStream stream = new(saved, writable: false);
            language = Ff9Session.ReadSaveLanguage(stream);
        }
        using Ff9Resources resources = new(root, language ?? "US");
        Ff9Session session = saved == null
            ? Ff9Session.NewGame(resources, retainEffectGraphics: !headless)
            : Ff9Session.Restore(resources, saved, retainEffectGraphics: !headless);
        if (!headless)
        {
            using Ff9Game game = new(resources, session, MediaToolsInstallation.ResolveDirectory(options.MediaToolsDirectory), output, autoPlay, options);
            game.Run();
            return 0;
        }

        Ff9AutoPlayController controller = new(session);
        long start = session.Progress.Ticks;
        int previous = -1;
        EndingPhase? previousEnding = null;
        bool hadControl = false;
        bool wasInBattle = false;
        try
        {
            while (!session.Finished && session.Progress.Ticks - start < steps)
            {
                bool inBattle = session.Battle != null;
                if (previous != session.Field.Id || previousEnding != session.State.Ending?.Phase || !hadControl && session.State.UserControl || wasInBattle != inBattle)
                {
                    Report(session);
                    if (output != null && !inBattle)
                    {
                        session.Save(output);
                    }
                }
                previous = session.Field.Id;
                previousEnding = session.State.Ending?.Phase;
                wasInBattle = inBattle;
                hadControl = session.State.UserControl;
                session.Tick(controller.NextInput());
            }
        }
        catch (Exception error) when (error is NotSupportedException or InvalidDataException)
        {
            Report(session);
            Console.Error.WriteLine(error.Message);
            return 2;
        }
        if (session.GameOver)
        {
            Report(session);
            Console.Error.WriteLine("Game over.");
            return 3;
        }
        if (output != null)
        {
            session.Save(output);
        }
        Report(session);
        return 0;
    }

    private static void Report(Ff9Session session)
    {
        string ending = session.State.Ending is { } state ? $" ending={state.Phase}" : "";
        Console.WriteLine($"FFIX tick={session.Progress.Ticks} map={session.Field.Id} field={session.Field.Name} frame={session.State.Frame} control={session.State.UserControl} battle={session.Battle?.Resources.Id} result={session.Progress.BattleResult}{ending}");
    }
}
