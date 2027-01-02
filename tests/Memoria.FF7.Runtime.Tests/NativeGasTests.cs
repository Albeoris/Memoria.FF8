using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeGasTests
{
    public static void Run()
    {
        CheckSequence(0x10, 45, 0x542236E1);
        CheckSequence(0x30, 49, 0x3A2D7DC1);
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(path);
        NativeSceneEffectTests.CheckInstalled(installation, 0x6C, null, 15, state => state.Slots.OfType<Ff7BattlePrimaryFireballController>().SingleOrDefault()?.Age - 1, [(765, 0x388), (790, 0x28C), (976, 0x28C), (980, 0x3D2), (980, 0x3D4)]);
    }

    private static void CheckSequence(ushort mask, int duration, uint seed)
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 126, random.NextCrt, JointPoint: (slot, selector) =>
        {
            Check(selector == (slot == 0 ? 8 : 0), "Gas selected the wrong source or target joint.");
            return new(125 + slot * 250, -700, 900);
        });
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleGas(new(), 0, mask);
        Ff7BattleSecondaryState secondary = new();
        int packets = 0;
        int billboards = 0;
        int targets = mask == 0x30 ? 2 : 1;
        for (int tick = 0; tick < duration; tick++)
        {
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            Check(primary.HasCallbacks == (tick < duration - 1), "Gas changed controller lifetime.");
            Check(primary.ImpactTargets == (tick == 15 ? 0x10 : targets == 2 && tick == 19 ? 0x20 : 0), "Gas changed contact spacing.");
            if (tick == 0 || targets == 2 && tick == 4)
            {
                Check(primary.PositionedSounds.Single() is { Actor: 0, Sound: 355 }, "Gas lost its per-target launch sound.");
            }
            if (tick == 8)
            {
                Check(primary.PositionedSounds.Single() is { Actor: 4, Sound: 250 }, "Gas lost its detonation sound.");
                Check(primary.Slots.OfType<Ff7BattlePrimaryFireballFragment>().First() is { Position: { X: 1097, Y: -287, Z: 1123 }, Frame: 2 }, "Gas changed debris velocity.");
            }
            if (tick == 12)
            {
                Check(primary.SecondaryCallbacks.Single() is Ff7BattleTimedBillboard { Resource: 10, Position.X: var x } && x == (targets == 2 ? 918 : 1475), "Gas disturbed the shared random stream.");
            }
            packets += primary.Draws.Count;
            secondary = Ff7BattleSecondaryEffects.ScheduleCallbacks(secondary, primary.SecondaryCallbacks);
            secondary = Ff7BattleSecondaryEffects.Advance(secondary, (_, _, _) => default, _ => default, random.NextCrt);
            Check(secondary.Billboards.All(draw => draw.Bank == Ff7BattleBillboardBank.Gas), "Gas used another resource bank.");
            billboards += secondary.Billboards.Count;
        }
        Check(random.Capture().CrtSeed == seed && packets == targets * 256 && billboards == targets * 128 && secondary.IsIdle, "Gas changed CRT, packet counts or retirement.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidDataException(message);
        }
    }
}
