using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

internal static class NativeRollingFireTests
{
    public static void Run()
    {
        uint seed = 1;
        int reads = 0;
        int Next()
        {
            reads++;
            seed = unchecked(seed * 214013 + 2531011);
            return (int)(seed >> 16) & 32767;
        }

        int tick = -1;
        Vector3 Point(int slot, int bone, Vector3 local)
        {
            Check(slot == 4 && bone == 2 && tick is >= 0 and < 58, "Rolling Fire sampled the wrong emitter transform.");
            return new Vector3(100, -800, 300) + local;
        }
        Ff7BattlePrimaryContext context = new(Point, _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), Next);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleRollingFire(new(), 4, 3, 7);
        int draws = 0;
        for (tick = 0; tick <= 81; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(7) == (tick < 81) && state.ImpactTargets == (tick == 50 ? 3 : 0), $"Rolling Fire changed contact or lifetime at {tick}.");
            bool sound = tick switch
            {
                0 => state.PositionedSounds is [{ Sound: 136, Actor: -1, FallbackPan: 64 }],
                78 => state.PositionedSounds is [{ Sound: 0, Actor: -1, FallbackPan: 64 }],
                _ => state.PositionedSounds.Count == 0
            };
            Check(sound, $"Rolling Fire changed its loop at {tick}.");
            if (tick == 49)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            Ff7BattlePrimaryFlameThrowerDraw[] flames = state.Draws.OfType<Ff7BattlePrimaryFlameThrowerDraw>().ToArray();
            draws += flames.Length;
            Check(flames.All(draw => draw is { Blue: false, Y: <= 0, Frame: >= 0 and < 10 }), "Rolling Fire changed its palette, height or frame.");
            if (tick == 0)
            {
                Check(flames.Length == 8 && flames[0] is { X: -183, Y: -666, Z: 250 } && flames[7] is { X: 397, Y: -656, Z: 312 }, "Rolling Fire changed the first four pairs.");
            }
            if (tick == 50)
            {
                Check(reads == 7171 && flames.Length == 133 && flames[0] is { X: -2359, Y: -66, Z: 2475 }, "Rolling Fire changed the restored particle slots.");
            }
            if (tick == 80)
            {
                Check(flames is [{ X: 525, Y: -72, Z: 2469 }], "Rolling Fire dropped the last particle after the stop command.");
            }
        }
        Check(draws == 7848 && reads == 9479 && seed == 0xF3E8CF1E && !state.HasCallbacks, "Rolling Fire changed random consumption or completion.");
        if (Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR") is { Length: > 0 } path)
        {
            NativeSceneEffectTests.CheckInstalled(Ff7Installation.Discover(path), 0x46, null, 50, Age, [(468, 0x1AA)], maxTicks: 1600, restoreWhen: battle => battle.PrimaryEffects is { } primary && Age(primary) == 49);
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryFlameThrowerStream>().SingleOrDefault()?.Age - 1;

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
