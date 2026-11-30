using System.Diagnostics;
using System.Text.Json;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class AutoPlayPreStepCheckpointTests
{
    internal static void Run(bool measureOnly)
    {
        string directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR") ?? throw new InvalidOperationException("Select the original FFVII installation.");
        string fixture = Environment.GetEnvironmentVariable("MEMORIA_FF7_AUTOPLAY_FIELD_CHECKPOINT") ?? throw new InvalidOperationException("Select a standalone controllable FFVII field fixture.");
        using FileStream input = File.OpenRead(fixture);
        using Ff7Session session = Ff7Session.Restore(Ff7Installation.Discover(directory), CombinedSessionCodec.Read(input).Ff7!);
        List<Ff7SessionSave> saves = [];
        bool planning = true;
        Ff7AutoPlayController controller = new(session, driver =>
        {
            if (planning)
            {
                driver.DeferPlanning();
            }
            return default;
        }, checkpoint: saves.Add, advanceTick: () =>
        {
            session.AdvanceTick(advanceClock: false);
            throw new InvalidOperationException("Injected failure after the native field callback.");
        });
        controller.Start();
        long tick = session.Machine.Tick;
        for (int attempt = 0; attempt < 160; attempt++)
        {
            controller.Advance(1);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread();
        long started = Stopwatch.GetTimestamp();
        for (int attempt = 0; attempt < 256; attempt++)
        {
            controller.Advance(1);
        }
        double elapsed = Stopwatch.GetElapsedTime(started).TotalMicroseconds / 256;
        Console.WriteLine($"Warm planning-only attempts = 256, bytes per attempt = {(GC.GetAllocatedBytesForCurrentThread() - allocated) / 256d:F1}, us per attempt = {elapsed:F2}.");
        Check(controller.Failure is null && controller.Steps == 0 && session.Machine.Tick == tick && saves.Count == 1, "Deferred planning advanced the native field or wrote a checkpoint.");
        if (measureOnly)
        {
            return;
        }

        session.AdvanceClock(TimeSpan.FromMilliseconds(500));
        Ff7SessionSave expected = session.Capture();
        planning = false;
        controller.Advance(1);
        Check(controller is { Running: false, Completed: false, Steps: 0, Failure.Message: "Injected failure after the native field callback." } && session.Machine.Tick == tick + 1, "A partial host failure lost native step accounting.");
        Check(saves.Count == 2 && JsonSerializer.Serialize(expected) == JsonSerializer.Serialize(saves[1]), "Fault recovery did not retain the fresh pre-input/pre-step native field boundary.");
        Console.WriteLine("Repeated planning did not advance native state. Fault recovery retained the complete pre-step boundary, including the updated clock.");
    }

    private static void Check(bool success, string reason)
    {
        if (!success)
        {
            throw new InvalidOperationException(reason);
        }
    }
}
