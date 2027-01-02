using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

internal static class NativeVacuumTests
{
    public static void Run()
    {
        VerifyTimeline();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(root))
        {
            Ff7Installation installation = Ff7Installation.Discover(root);
            NativeSceneEffectTests.CheckInstalled(installation, 0x1B, 97, 20, Age, [(496, 0x1E3)], sourcePan: true);
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryVacuumController>().FirstOrDefault()?.Age - 1;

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
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleVacuum(new(), 4, 1, owner: 7);
        int[] counts = new int[3];
        for (int tick = 0; tick <= 50; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(7) == (tick < 41) && (state.Vacuum is not null) == (tick < 41), $"Vacuum changed owner lifetime on pass {tick}.");
            Check(state.CameraFocusYDelta == (tick >= 36 ? 0 : (tick & 1) == 0 ? -32 : 32), $"Vacuum changed camera offset on pass {tick}.");
            Check(state.ImpactTargets == (tick == 20 ? 1 : 0), $"Vacuum changed target contact on pass {tick}.");
            Check(tick == 20 ? state.Hitmarks is [{ Target: 0, Style: 49, Scale: 16384 }] : state.Hitmarks.Count == 0, $"Vacuum changed the hitmark on pass {tick}.");
            foreach (Ff7BattlePrimaryVacuumDraw draw in state.Draws)
            {
                counts[draw.Resource] += draw.Resource == 2 ? draw.Segments.Count(row => row.Remaining != 0) : 1;
            }
            if (tick == 1)
            {
                Check(state.Draws[0] is Ff7BattlePrimaryVacuumDraw { Resource: 0, Position: { X: 442, Y: -680, Z: -738 }, Weight: 36, Basis.Right: { X: 21966, Y: 0, Z: 18424 } }, $"Vacuum changed the mesh transform {state.Draws[0]}.");
                Check(state.Draws[1] is Ff7BattlePrimaryVacuumDraw { Resource: 1, Position: { X: -84, Y: 199, Z: -4572 } }, $"Vacuum changed the first sprite {state.Draws[1]}.");
            }
            if (tick == 2)
            {
                Ff7BattleRibbonSegment row = ((Ff7BattlePrimaryVacuumDraw)state.Draws[0]).Segments.Single();
                Check(row == new Ff7BattleRibbonSegment(new(-160, -236, -4636), new(215, -347, -3930), 8), $"Vacuum changed the first ribbon {row}.");
            }
            if (tick == 18)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
        }
        Check(random == 69 && counts is [36, 460, 1840], $"Vacuum consumed {random} draws, with layers {string.Join(',', counts)}.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
