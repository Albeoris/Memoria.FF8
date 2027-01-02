using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

internal static class NativeHellBomberTests
{
    public static void Run()
    {
        CheckSequence();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(root))
        {
            Ff7Installation installation = Ff7Installation.Discover(root);
            NativeSceneEffectTests.CheckInstalled(installation, 0x3F, 130, 50, Age, [(380, 0x13D), (382, 0x13D)], sourcePan: true, restoreWhen: battle => battle.PrimaryEffects is { } primary && Age(primary) == 33);
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryNapalmController>().SingleOrDefault()?.Age - 1;

    private static void CheckSequence()
    {
        int calls = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => ++calls * 97 & 32767)
        {
            JointPoint = (actor, selector) => (actor, selector) switch
            {
                (4, 9) => new(-1100, -680, 1100),
                (0, 0) => new(425, -825, -721),
                _ => throw new InvalidOperationException()
            }
        };
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleNapalm(new(), 4, 1, 3, hellBomber: true);
        Ff7BattleSecondaryState secondary = new();
        int[] counts = new int[13];
        for (int tick = 0; tick <= 68; tick++)
        {
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            Check(primary.HasOwner(3) == (tick < 59) && primary.ImpactTargets == (tick == 50 ? 1 : 0), $"Hell Bomber changed owner or contact at {tick}.");
            Check(primary.CameraFocusYDelta == (tick is >= 30 and < 60 ? ((tick & 1) << 4) - 8 : 0), $"Hell Bomber changed focus motion at {tick}.");
            Check(primary.PositionedSounds.Count == (tick == 30 ? 1 : 0), $"Hell Bomber changed sound timing at {tick}.");
            foreach (Ff7BattlePrimaryDraw draw in primary.Draws)
            {
                Check(draw.Owner == 3, "Hell Bomber lost its owner.");
                counts[draw switch
                {
                    Ff7BattlePrimaryNapalmSpriteDraw { HellBomber: true } sprite => sprite.Resource,
                    Ff7BattlePrimaryNapalmMeshDraw { HellBomber: true } mesh => mesh.Model,
                    _ => throw new InvalidOperationException("Hell Bomber selected another resource bank.")
                }]++;
            }
            secondary = Ff7BattleSecondaryEffects.ScheduleCallbacks(secondary, primary.SecondaryCallbacks);
            secondary = Ff7BattleSecondaryEffects.Advance(secondary, (_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), context.NextCrt);
            Check(secondary.Billboards.All(draw => draw is { Bank: Ff7BattleBillboardBank.HellBomber, Resource: 9 }), "Hell Bomber lost the radial smoke.");
            counts[9] += secondary.Billboards.Count;
            if (tick == 5)
            {
                Check(primary.Draws.OfType<Ff7BattlePrimaryNapalmSpriteDraw>().First(draw => draw.Resource == 8).Position is { X: -963, Y: -1033, Z: 1039 }, "Hell Bomber changed the first trail.");
            }
            if (tick == 10)
            {
                Ff7BattlePrimaryNapalmMeshDraw missile = primary.Draws.OfType<Ff7BattlePrimaryNapalmMeshDraw>().Single();
                Check(missile is { Model: 0, Basis.Right: { X: -3143, Y: 0, Z: -2626 }, Basis.Up: { X: -965, Y: 3809, Z: 1155 } }, $"Hell Bomber changed launch orientation. {missile}");
            }
            if (tick == 14)
            {
                Check(primary.Draws.OfType<Ff7BattlePrimaryNapalmMeshDraw>().Single().Position is { X: -796, Y: -1700, Z: 736 }, "Hell Bomber changed its trajectory.");
                primary = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(primary))!;
            }
            if (tick == 30)
            {
                Check(calls == 166 && primary.PositionedSounds.Single() is { Sound: 374, Actor: 0 } && primary.StageRed == 32 && primary.StageTransparency == 409, "Hell Bomber changed the explosion order, sound or ramp.");
            }
            if (tick == 32)
            {
                Check(secondary.Billboards[10].Position is { X: 556, Y: -150, Z: -630 }, "Hell Bomber changed the radial distribution.");
            }
            if (tick == 39)
            {
                Check(primary.StageTransparency == 4095, "Hell Bomber lost the ten-step fade.");
            }
        }
        Check(counts.SequenceEqual([20, 0, 30, 30, 30, 15, 20, 640, 320, 704, 120, 460, 140]), $"Hell Bomber emitted {string.Join(',', counts)}.");
        Check(calls == 250 && !primary.HasCallbacks && primary.StageTransparency == 0, "Hell Bomber left a stage fade or changed its random draw count.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
