using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal static class AutoPlayCommand
{
    public static int Run(string[] args)
    {
        string? output = null;
        string? resume = null;
        long? maxSteps = null;
        bool? battlePolicy = null;
        bool stopBeforeBattle = false;
        bool playMovies = false;
        bool fleeRandomEncounters = false;
        bool strategicCombat = false;
        int captureBudgetMiB = AutoPlayController.DefaultCaptureBudgetMiB;
        List<string> launch = [];
        for (int index = 0; index < args.Length; index++)
        {
            string argument = args[index];
            if (argument == "--auto-victory")
            {
                battlePolicy = false;
                continue;
            }
            if (argument == "--stop-before-battle")
            {
                stopBeforeBattle = true;
                continue;
            }
            if (argument == "--play-movies")
            {
                playMovies = true;
                continue;
            }
            if (argument == "--flee-random-encounters")
            {
                fleeRandomEncounters = true;
                continue;
            }
            if (argument == "--strategic-combat")
            {
                strategicCombat = true;
                continue;
            }
            if (argument is "--output" or "--resume" or "--max-steps" or "--capture-budget-mib")
            {
                if (++index >= args.Length)
                {
                    throw new ArgumentException($"Missing value for {argument}.");
                }
                switch (argument)
                {
                    case "--output":
                        output = Path.GetFullPath(args[index]);
                        break;
                    case "--resume":
                        resume = Path.GetFullPath(args[index]);
                        break;
                    case "--max-steps":
                        maxSteps = long.Parse(args[index]);
                        if (maxSteps < 1)
                        {
                            throw new ArgumentOutOfRangeException(nameof(args), "Maximum steps must be positive.");
                        }
                        break;
                    case "--capture-budget-mib":
                        if (!int.TryParse(args[index], out captureBudgetMiB) || captureBudgetMiB < 1)
                        {
                            throw new ArgumentOutOfRangeException(nameof(args), "The capture budget in MiB must be a positive integer.");
                        }
                        break;
                }
            }
            else
            {
                launch.Add(argument);
            }
        }
        LaunchOptions options = PlayerStateLoader.Parse(launch.ToArray());
        if (options.StatePath is not null && resume is not null)
        {
            throw new ArgumentException("Choose --state for fresh exploration coverage or --resume for an existing exploration run.");
        }
        if (stopBeforeBattle && battlePolicy == false)
        {
            throw new ArgumentException("Stopping before a battle requires full battle playthrough.");
        }
        if (strategicCombat && (battlePolicy == false || fleeRandomEncounters))
        {
            throw new ArgumentException("Strategic combat requires playing all battles through their native outcomes.");
        }
        output ??= resume is null ? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(options.SavePath))!, "autoplay") : Directory.GetParent(Path.GetDirectoryName(resume)!)!.FullName;
        GameSession session = options.StatePath is null ? GameWorld.CreateColdProcess(options.GameDirectory) : new(options.InitialState);
        using GameResourceHost resources = new(options.GameDirectory, watch: false, modsDirectory: options.ModsDirectory, resourceLanguage: options.ResourceLanguage, modelSourceDirectory: options.ModelSourceDirectory, modLocations: options.ModLocations, connectEncounterMods: true);
        GameWorld? world = null;
        GameWorld GetWorld()
        {
            if (world is null)
            {
                resources.PrepareStartupGameplayDifficulty(session.State.GameplayPreferences.Difficulty);
                world = new(session, options.GameDirectory, new MovieClock(session, options.GameDirectory, options.MediaToolsDirectory, resources.ResolveGameFile), resources.Resources, validateWorldPresentation: false, resolveGameFile: resources.ResolveGameFile, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods) { AutoPlayFastMovement = true };
            }
            return world;
        }
        void Restore(GameState state)
        {
            world?.Dispose();
            world = null;
            session.Restore(state);
        }
        using AutoPlayController controller = new(session, GetWorld, Restore, output, createColdProcess: () => GameWorld.CreateColdProcess(options.GameDirectory), fullBattlePlaythroughOverride: battlePolicy)
        {
            StopBeforeBattle = stopBeforeBattle,
            PlayMovies = playMovies,
            FleeRandomEncounters = fleeRandomEncounters,
            StrategicCombat = strategicCombat,
            CaptureBudgetMiB = captureBudgetMiB
        };
        try
        {
            if (resume is not null)
            {
                controller.ResumeFrom(resume);
            }
            else if (options.StatePath is not null)
            {
                controller.StartFromCurrentState();
            }
            else
            {
                controller.Start();
            }
            long lastReport = Environment.TickCount64;
            while (controller.Running)
            {
                try
                {
                    resources.Pump(boundaryReason: world?.Battle is not null || world?.HasPendingBattle == true ? GameResourceHost.BattlePublicationBoundary : null);
                    world?.SynchronizeGameplayTuning();
                }
                catch (Exception exception)
                {
                    controller.ReportHostFailure(exception);
                    break;
                }
                long remaining = maxSteps is long ceiling ? ceiling - controller.State.Steps : 4096;
                if (remaining > 0)
                {
                    controller.Advance((int)Math.Min(4096, remaining));
                }
                if (controller.Running && maxSteps is long limit && controller.State.Steps >= limit)
                {
                    controller.SaveAndStop(AutoPlayStopBoundary.Immediately);
                }
                if (Environment.TickCount64 - lastReport >= 1000)
                {
                    Console.WriteLine(controller.Status);
                    lastReport = Environment.TickCount64;
                }
            }
            Console.WriteLine(controller.Status);
            if (controller.Error is not null)
            {
                Console.Error.WriteLine(controller.Error);
            }
            if (controller.DiagnosticFailurePath is string diagnostic)
            {
                Console.WriteLine($"Exact failure diagnostic: {diagnostic}");
            }
            if (controller.ResumeCommand is not null)
            {
                Console.WriteLine(controller.ResumeCommand);
            }
            controller.WritePerformanceProfile();
            return controller.Error is null ? 0 : 1;
        }
        finally
        {
            world?.Dispose();
        }
    }
}
