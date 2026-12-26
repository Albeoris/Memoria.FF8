using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

internal static class NativeAbnormalBreathTests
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
            JointPoint = (actor, joint) => (actor, joint) == (0, 0) ? new(1900, -350, -2000) : throw new InvalidOperationException()
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleAbnormalBreath(new(), 1, new(100, -800, 300), new(1900, -350, -2000), 7);
        int[] counts = new int[4];
        for (int tick = 0; tick < 110; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(7) == (tick < 109) && state.ImpactTargets == (tick == 80 ? 1 : 0), $"Abnormal Breath changed contact or lifetime at {tick}.");
            Check(tick == 48 ? state.PositionedSounds is [{ Sound: 411, Actor: -1 }] : state.PositionedSounds.Count == 0, "Abnormal Breath lost the fixed sound at the target lights.");
            if (tick is 15 or 57)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            Ff7BattlePrimaryGeyserFlashDraw flash = state.Draws.OfType<Ff7BattlePrimaryGeyserFlashDraw>().Single();
            Check(flash.Red == flash.Blue && flash.Green == 0 && flash.Red == (tick < 16 ? tick * 4 : tick <= 95 ? 64 : 64 - (tick - 95) * 4), "Abnormal Breath lost its magenta screen pulse.");
            foreach (Ff7BattlePrimaryAbnormalBreathDraw draw in state.Draws.OfType<Ff7BattlePrimaryAbnormalBreathDraw>())
            {
                counts[draw.Resource] += draw.Resource switch
                {
                    2 => draw.Bubbles.Length,
                    3 => draw.Sparks.Length,
                    _ => 1
                };
                if (tick == 2 && draw.Resource == 0)
                {
                    Check(draw.Basis?.Right == new Ff7BattleBraverPoint(-2161, 6629, -1692), "Abnormal Breath wind scale changed.");
                }
                if (tick == 16 && draw.Resource == 2)
                {
                    Check(draw.Bubbles.Length == 60 && draw.BubblePosition(draw.Bubbles[0]) == new Ff7BattleParticlePoint(1413, -788, -1454), "Abnormal Breath changed its spiral.");
                }
                if (tick == 54 && draw.Resource == 1)
                {
                    Check(draw.Basis?.Right.X == 3488 && draw.Position == new Ff7BattleBraverPoint(1900, -350, -2000), "Abnormal Breath changed the target light.");
                }
                if (tick == 58 && draw.Resource == 3)
                {
                    Check(draw.Sparks.Length == 10 && draw.Sparks[0] is { Heart: true, Age: 9, Position: { X: 1936, Y: -1101, Z: -2540 } }, "Abnormal Breath lost the first restored heart.");
                }
            }
        }
        Check(counts is [45, 40, 2304, 600] && calls == 272 && !state.HasCallbacks, "Abnormal Breath lost draws, random state or completion.");

        if (Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR") is { Length: > 0 } path)
        {
            NativeSceneEffectTests.CheckInstalled(Ff7Installation.Discover(path), 0x70, 287, 80, Age, [(802, 0x30B)], checkResult: battle => battle.Actors[0].Actor is { HitPoints: 9999, Statuses: 0x40 }, sourcePan: true);
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryAbnormalBreathController>().SingleOrDefault()?.Age - 1;

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
