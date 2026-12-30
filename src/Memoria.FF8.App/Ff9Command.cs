using System.Globalization;
using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed record Ff9Command(string Root, string? Language, string? Resume, string? Output, bool AutoPlay, bool ShowTitle, long Steps, LaunchOptions Options)
{
    internal static Ff9Command Parse(string[] args, bool headless)
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        string? language = null;
        string? resume = null;
        string? output = null;
        bool autoPlay = headless;
        bool title = false;
        bool newGame = false;
        bool continueQuickSave = false;
        long steps = long.MaxValue;
        LaunchOptions options = new();
        for (int i = 0; i < args.Length; i++)
        {
            string key = args[i];
            if (key == "--achievements-local-only")
            {
                options = options with { AchievementsLocalOnly = true };
                continue;
            }
            if (!headless && key == "--continue")
            {
                continueQuickSave = true;
                continue;
            }
            if (!headless && key == "--auto-play")
            {
                autoPlay = true;
                continue;
            }
            if (!headless && key == "--title")
            {
                title = true;
                continue;
            }
            if (!headless && key == "--new-game")
            {
                newGame = true;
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
            if (options.WithModArgument(key, Value) is { } mods)
            {
                options = mods;
                continue;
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
                case "--ff8-game-dir":
                    options = options with { GameDirectory = Path.GetFullPath(value) };
                    break;
                case "--ff7-game-dir":
                    options = options with { Ff7GameDirectory = Path.GetFullPath(value) };
                    break;
                case "--ff7-resource-language":
                    options = options with { Ff7ResourceLanguage = value };
                    break;
                case "--resource-language":
                    options = options with { ResourceLanguage = value };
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
        if (continueQuickSave && resume != null)
        {
            throw new ArgumentException("Choose either --continue or --resume.");
        }
        options = options.WithIsolatedModLocations() with { Ff9GameDirectory = Path.GetFullPath(root), Ff9Language = language, Ff9ResumePath = resume, Ff9SavePath = output ?? options.Ff9SavePath };
        if (!headless || output != null)
        {
            ValidateSavePath(options);
        }
        if (continueQuickSave)
        {
            // Continue reopens the writable quick slot, just like the title-screen action.
            resume = options.Ff9SavePath;
        }

        if (title && (newGame || resume != null || autoPlay) || newGame && resume != null)
        {
            throw new ArgumentException("Choose one FFIX start mode. --title cannot be combined with --auto-play.");
        }
        bool interactive = !autoPlay && options.CaptureFramePath == null && options.ExitAfterFrames == null && options.ExitAfterSeconds == null;
        bool showTitle = title || interactive && !newGame && resume == null;
        return new Ff9Command(root, language, resume, output, autoPlay, showTitle, steps, options);
    }

    private static void ValidateSavePath(LaunchOptions options)
    {
        if (options.Ff9ResumePath is string source && string.Equals(Path.GetFullPath(source), Path.GetFullPath(options.Ff9SavePath), StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Choose a separate --output file to preserve the input save.");
        }
    }

    internal static Ff9GameStart CreateStart(LaunchOptions options)
    {
        ValidateSavePath(options);
        return CreateStartCore(options);
    }

    private static Ff9GameStart CreateStartCore(LaunchOptions options)
    {
        return new Ff9GameStart(options.Ff9GameDirectory ?? throw new InvalidOperationException("Select FFIX in the launcher."), options.Ff9Language, options.Ff9SavePath, options.ModsDirectory, options.IsolatedMods ? options.ModLocations : null);
    }

    internal static int PlayTransferred(LaunchOptions options, CombinedSessionSave envelope)
    {
        using Ff9GameStart start = CreateStart(options);
        Ff9Session session = start.RestoreCombined(envelope, false);
        using Ff9Game game = new(start, session, MediaToolsInstallation.ResolveDirectory(options.MediaToolsDirectory), false, options);
        game.Run();
        return 0;
    }

    internal static int Play(string[] args, bool headless)
    {
        Ff9Command command = Parse(args, headless);
        GraphicsHostReadiness.RequireBackend(command.Options.RequestedGraphicsBackend);
        using Ff9GameStart start = CreateStartCore(command.Options);
        if (headless)
        {
            Ff9Session session = start.Open(command.Resume, headless: true);
            using CrossoverAppearance? appearance = start.Envelope == null ? null : CrossoverAppearance.Create(start.Envelope, command.Options);
            CrossoverFf9Host? guests = start.Envelope == null ? null : CrossoverFf9Host.Attach(session, start.Envelope, command.Options, appearance);
            return PlayHeadless(session, command.Output, command.Steps, guests);
        }

        Ff9Session? initial = command.ShowTitle ? null : start.Open(command.Resume, headless: false);
        using Ff9Game game = new(start, initial, MediaToolsInstallation.ResolveDirectory(command.Options.MediaToolsDirectory), command.AutoPlay, command.Options);
        game.Run();
        return 0;
    }

    private static int PlayHeadless(Ff9Session session, string? output, long steps, CrossoverFf9Host? guests)
    {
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
                        CrossWorldSession.WriteFf9(output, session, guests);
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
        if (output != null && session.Battle?.HasGuests != true)
        {
            CrossWorldSession.WriteFf9(output, session, guests);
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
