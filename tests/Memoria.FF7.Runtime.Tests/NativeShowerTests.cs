using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeShowerTests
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
                (4, 9) => new(100, -800, 300),
                (0, 0) => new(1900, -350, -2000),
                _ => throw new InvalidOperationException()
            }
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleShower(new(), 4, 1, 7);
        int[] counts = new int[6];
        for (int tick = 0; tick <= 111; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(7) == (tick < 111) && state.ImpactTargets == (tick == 90 ? 1 : 0), $"Shower changed contact or lifetime at {tick}.");
            bool sound = tick switch
            {
                0 => state.PositionedSounds is [{ Sound: 287, Actor: 4 }],
                32 => state.PositionedSounds is [{ Sound: 267, Actor: 0 }],
                _ => state.PositionedSounds.Count == 0
            };
            Check(sound, $"Shower changed its sound at {tick}.");
            if (tick == 56)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            foreach (Ff7BattlePrimaryShowerDraw draw in state.Draws.OfType<Ff7BattlePrimaryShowerDraw>())
            {
                counts[draw.Resource]++;
                if (counts[draw.Resource] == 1)
                {
                    bool first = draw.Resource switch
                    {
                        0 => tick == 48 && draw.Weight == 255 && draw.Scale == 2048,
                        1 => tick == 0 && draw.Position == new Ff7BattleParticlePoint(100, -800, 300),
                        2 => tick == 48 && draw.Position.Y == 0,
                        3 => tick == 0 && draw.Position == new Ff7BattleParticlePoint(419, -780, 300) && draw.Scale == 1600,
                        4 => tick == 41 && draw.Position == new Ff7BattleParticlePoint(1971, -512, -2231),
                        5 => tick == 41 && draw.Position == new Ff7BattleParticlePoint(2465, -916, -2000),
                        _ => false
                    };
                    Check(first, $"Shower changed the first use of layer {draw.Resource}.");
                }
            }
            if (tick == 10)
            {
                Check(state.Draws.OfType<Ff7BattlePrimaryShowerDraw>().First(draw => draw.Resource == 3).Position == new Ff7BattleParticlePoint(628, -1040, -650), "Shower changed the first orbit.");
            }
            if (tick == 111)
            {
                Check(state.Draws.OfType<Ff7BattlePrimaryShowerDraw>().Last() is { Resource: 2, Weight: 32, Scale: 1536, Position: { X: 3553, Y: -1508, Z: -2464 } }, "Shower lost the last droplet.");
            }
        }
        Check(counts is [60, 1024, 2100, 1024, 56, 84] && calls == 263 && !state.HasCallbacks, "Shower lost draws, random state or completion.");

        if (Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR") is { Length: > 0 } path)
        {
            Ff7Installation installation = Ff7Installation.Discover(path);
            NativeSceneEffectTests.CheckInstalled(installation, 0x50, null, 90, Age, [(53, 0x1AE), (61, 0x1AE), (62, 0x1AE), (63, 0x1AE)], checkResult: Sadness);
            NativeSceneEffectTests.CheckInstalled(installation, 0x50, null, 90, Age, [(54, 0x1AE)], sourceSlot: 5, checkResult: Sadness);
            NativeSceneEffectTests.CheckInstalled(installation, 0x50, null, 90, Age, [(55, 0x1AE)], sourceSlot: 7, checkResult: Sadness);
        }
    }

    private static bool Sadness(Ff7BattleSession battle) => (battle.Actors[0].Actor.Statuses & 0x10) != 0;
    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryShowerController>().SingleOrDefault()?.Age - 1;

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
