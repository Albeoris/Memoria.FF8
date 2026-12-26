using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

internal static class NativeWaterballTests
{
    public static void Run()
    {
        VerifyTimeline();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(root))
        {
            Ff7Installation installation = Ff7Installation.Discover(root);
            NativeSceneEffectTests.CheckInstalled(installation, 0x4A, null, 55, Age, [(480, 0x1D2), (480, 0x1D3), (480, 0x1D4)], checkResult: battle => battle.Actors[0].Actor.HitPoints == 9999);
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryWaterballController>().FirstOrDefault()?.Age - 1;

    private static void VerifyTimeline()
    {
        int random = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => ++random * 97 & 32767)
        {
            JointPoint = (actor, index) => (actor, index) switch
            {
                (4, 8) => new(-1100, -680, 1100),
                (0, 0) => new(425, -825, -721),
                _ => throw new InvalidOperationException()
            }
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleWaterball(new(), 4, 1, owner: 7);
        int[] counts = new int[10];
        for (int tick = 0; tick <= 78; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(7) == (tick < 70), $"Waterball changed owner lifetime on pass {tick}.");
            Check(state.ImpactTargets == (tick == 55 ? 1 : 0), $"Waterball changed target contact on pass {tick}.");
            Check((state.Waterball is not null) == (tick < 69), $"Waterball changed the field lifetime on pass {tick}.");
            bool sound = tick switch
            {
                0 => state.PositionedSounds is [{ Sound: 235, Actor: 4 }],
                15 => state.PositionedSounds is [{ Sound: 446, Actor: 0 }],
                _ => state.PositionedSounds.Count == 0
            };
            Check(sound, $"Waterball changed the sound timeline on pass {tick}.");
            foreach (Ff7BattlePrimaryWaterballDraw draw in state.Draws)
            {
                counts[draw.Resource]++;
            }
            if (tick == 0)
            {
                Check(state.Waterball is { Flight: 2 } && state.Slots.OfType<Ff7BattlePrimaryWaterballController>().Single().Step == new Ff7BattleBraverPoint(640, -61, -766), "Waterball changed the stream direction.");
                Check(counts[2] == 8 && state.Draws[1] is Ff7BattlePrimaryWaterballDraw { Resource: 2, Position: { X: -540, Y: -733, Z: 430 }, Scale: 12096 }, "Waterball changed the first stream volley.");
            }
            if (tick == 2)
            {
                Check(state.Draws.Any(draw => draw is Ff7BattlePrimaryWaterballDraw { Resource: 4, Position: { X: 706, Y: -447, Z: -1046 } }), "Waterball changed the first landing point.");
            }
            if (tick == 10)
            {
                Check(state.Draws.Any(draw => draw is Ff7BattlePrimaryWaterballDraw { Resource: 5, Position: { X: 425, Y: -1425, Z: -721 } }), "Waterball changed the first ring point.");
            }
            if (tick == 24)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 27)
            {
                Check(state.Draws.Any(draw => draw is Ff7BattlePrimaryWaterballDraw { Resource: 0, Position: { X: 425, Y: 400, Z: -721 }, Basis.Right: { X: 7835, Y: 0, Z: -18920 }, Weight: 192 }), "Waterball changed the mesh transform or intensity.");
            }
        }
        Check(random == 357 && counts is [45, 8, 120, 1184, 60, 64, 0, 0, 0, 2072], $"Waterball consumed {random} draws, with layers {string.Join(',', counts)}.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
