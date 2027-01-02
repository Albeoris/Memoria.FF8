using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

internal static class NativeFallingRocksTests
{
    public static void Run()
    {
        VerifyTimeline(true);
        VerifyTimeline(false);
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(root))
        {
            Ff7Installation installation = Ff7Installation.Discover(root);
            NativeSceneEffectTests.CheckInstalled(installation, 0x24, 214, 5, Age, [(644, 0x279)], sourcePan: true, restoreWhen: battle => battle.PrimaryEffects is { } primary && Age(primary) == 13);
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryFallingRocksController>().FirstOrDefault()?.Age - 1;

    private static void VerifyTimeline(bool visible)
    {
        int random = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => ++random * 97 & 32767)
        {
            JointPoint = (actor, index) => (actor, index) switch
            {
                (4, 5) => new(-1100, -680, 1100),
                (0, 0) => new(425, -825, -721),
                _ => throw new InvalidOperationException()
            },
            CurrentCamera = () => new(new(0, -600, visible ? -6500 : 6500), new(0, -600, visible ? 0 : 7000))
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleFallingRocks(new(), 4, 1, owner: 7);
        int[] counts = new int[14];
        for (int tick = 0; tick < 50; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(7) == (tick < 49), $"Falling Rocks changed callback lifetime on pass {tick}.");
            Check(state.ImpactTargets == (tick == 5 ? 1 : 0), $"Falling Rocks changed contact on pass {tick}.");
            int shake = tick < 20 ? tick - 5 : tick - 20;
            int delta = shake is >= 0 and < 6 ? (6 - shake) * ((shake & 1) == 0 ? 5 : -5) : 0;
            Check(state.CameraFocusYDelta == delta, $"Falling Rocks changed camera shake on pass {tick}.");
            foreach (Ff7BattlePrimaryFallingRocksDraw draw in state.Draws)
            {
                counts[draw.Resource]++;
            }
            if (tick == 4)
            {
                Check(state.Draws[0] is Ff7BattlePrimaryFallingRocksDraw { Resource: 0, Position.Y: -1300 } && state.Draws[1] is Ff7BattlePrimaryFallingRocksDraw { Resource: 11, Position: { X: 122, Y: -1431, Z: -830 } }, "Falling Rocks lost the final descent and first spark.");
                Check(state.Draws[6] is Ff7BattlePrimaryFallingRocksDraw { Resource: 1, Position.Y: -1050 }, "Falling Rocks changed the first split.");
            }
            if (tick == 13)
            {
                Check(state.FallingRocksAlternate == visible && state.Draws.Any(draw => draw is Ff7BattlePrimaryFallingRocksDraw { Resource: 3, Position: { X: 925, Y: -1900, Z: -201 }, Basis.Right: { X: 225, Y: 6139, Z: 0 } }), "Falling Rocks changed the second split or the shadow depth test.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 32)
            {
                Check(state.Draws[0] is Ff7BattlePrimaryFallingRocksDraw { Position: { X: 2635, Y: -100, Z: -353 }, Weight: 32 }, "Falling Rocks changed the final bounce.");
            }
        }
        Check(random == 75 && counts[0] == 5 && counts[1] == 10 && counts[2] == 10 && counts[11] == 40 && counts[12] == (visible ? 80 : 0) && counts[13] == 270, $"Falling Rocks consumed {random} draws, with layers {string.Join(',', counts)}.");
        for (int i = 3; i <= 6; i++)
        {
            Check(counts[i] == (visible ? 1 : 20) && counts[i + 4] == (visible ? 19 : 0), $"Falling Rocks changed descriptor switch for piece {i}.");
        }
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
