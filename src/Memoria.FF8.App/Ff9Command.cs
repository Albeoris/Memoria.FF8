using System.Globalization;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal static class Ff9Command
{
    internal static int Play(string[] args)
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        string language = "US";
        string? resume = null;
        string? output = null;
        long steps = long.MaxValue;
        for (int i = 0; i < args.Length; i++)
        {
            string key = args[i];
            if (++i == args.Length)
            {
                throw new ArgumentException($"Missing value for {key}.");
            }

            string value = args[i];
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
                case "--max-steps":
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

        using Ff9Resources resources = new(root, language);
        Ff9Session session = resume == null ? Ff9Session.NewGame(resources) : Ff9Session.Restore(resources, File.ReadAllBytes(resume));
        Ff9AutoPlayController controller = new(session);
        long start = session.Progress.Ticks;
        int previous = -1;
        bool hadControl = false;
        try
        {
            while (session.Progress.Ticks - start < steps)
            {
                if (previous != session.Field.Id || !hadControl && session.State.UserControl)
                {
                    Report(session);
                    if (output != null)
                    {
                        session.Save(output);
                    }
                }
                previous = session.Field.Id;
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
        if (output != null)
        {
            session.Save(output);
        }
        Report(session);
        return 0;
    }

    private static void Report(Ff9Session session)
    {
        Console.WriteLine($"FFIX tick={session.Progress.Ticks} map={session.Field.Id} field={session.Field.Name} frame={session.State.Frame} control={session.State.UserControl}");
    }
}
