using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

internal static class NativeFourLaserTests
{
    public static void Run()
    {
        int calls = 0;
        uint seed = 1;
        int Next()
        {
            calls++;
            seed = unchecked(seed * 214013 + 2531011);
            return (int)(seed >> 16) & 32767;
        }
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), Next)
        {
            JointPoint = (actor, joint) => (actor, joint) switch
            {
                (4, 8) => new(100, -800, 300),
                (0, 0) => new(1900, -350, -2000),
                _ => throw new InvalidOperationException()
            }
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleLightShell(new(), 4, 1, 7, fourLaser: true);
        int[] counts = new int[19];
        for (int tick = 0; tick < 50; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(7) == (tick < 49) && state.ImpactTargets == (tick == 20 ? 1 : 0), $"Four Laser changed contact or lifetime at {tick}.");
            Check(tick == 25 ? state.PositionedSounds is [{ Actor: 0, Sound: 393 }] : state.PositionedSounds.Count == 0, "Four Laser changed its delayed impact sound.");
            Ff7BattlePrimaryLightShellDraw[] batch = state.Draws.OfType<Ff7BattlePrimaryLightShellDraw>().ToArray();
            foreach (Ff7BattlePrimaryLightShellDraw draw in batch)
            {
                Check(draw.FourLaser, "Four Laser used the Light Shell bank.");
                counts[draw.Resource]++;
            }
            if (tick == 6)
            {
                Check(batch.Length == 39 && batch[0].Position == new Ff7BattleBraverPoint(820, -620, -618), "Four Laser lost one of its three launches.");
            }
            if (tick == 19)
            {
                Check(batch[0] is { Resource: 17, Frame: 0, Position: { X: 1141, Y: -283, Z: -1266 } } && batch[16] is { Resource: 15, Frame: 2, Weight: 0, Position: { X: 1127, Y: -514, Z: -2409 } }, "Four Laser changed spark allocation or random order.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 20)
            {
                Check(batch[0] is { Resource: 17, Frame: 1, Position: { X: 1114, Y: -392, Z: -1310 } } && batch[16] is { Resource: 15, Frame: 2, Scale: 8576, Weight: 30, Position: { X: 1179, Y: -501, Z: -2434 } }, "Four Laser changed restored velocities or pulse.");
            }
        }
        Check(counts[0] == 15 && counts.Skip(1).Take(13).All(count => count == 45) && counts[14..] is [0, 432, 90, 102, 150] && calls == 531 && !state.HasCallbacks, "Four Laser lost draws, random state or completion.");
        if (Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR") is { Length: > 0 } path)
        {
            NativeSceneEffectTests.CheckInstalled(Ff7Installation.Discover(path), 0x39, 392, 20, Age, [(145, 0x22E), (146, 0x22E), (731, 0x311)], sourcePan: true);
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryLightShellController>().SingleOrDefault()?.Age - 1;

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
