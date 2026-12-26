using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

internal static class NativeBlasterTests
{
    public static void Run()
    {
        VerifyTimeline();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(root))
        {
            Ff7Installation installation = Ff7Installation.Discover(root);
            NativeSceneEffectTests.CheckInstalled(installation, 0x26, 120, 72, Age, [(712, 0x2B8), (713, 0x2B8), (715, 0x2B8), (800, 0x2B8), (803, 0x2B8)], sourcePan: true, restoreWhen: battle => battle.PrimaryEffects is { } primary && Age(primary) == 33);
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryBlasterController>().SingleOrDefault()?.Age - 1;

    private static void VerifyTimeline()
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
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleBlaster(new(), 4, 1, 3);
        int[] counts = new int[23];
        for (int tick = 0; tick <= 88; tick++)
        {
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            Check(primary.HasOwner(3) == (tick < 87) && primary.ImpactTargets == (tick == 72 ? 1 : 0), $"Blaster changed lifetime or contact at {tick}.");
            Check(primary.PositionedSounds.Count == (tick == 72 ? 1 : 0), $"Blaster changed sound timing at {tick}.");
            Check(primary.Draws.OfType<Ff7BattlePrimaryGeyserFlashDraw>().Count(draw => draw is { Red: 128, Green: 128, Blue: 128 }) == (tick is 30 or 70 ? 1 : 0), $"Blaster changed flash timing at {tick}.");
            foreach (Ff7BattlePrimaryBlasterDraw draw in primary.Draws.OfType<Ff7BattlePrimaryBlasterDraw>())
            {
                Check(draw.Owner == 3, "Blaster lost the effect owner.");
                counts[draw.Resource]++;
            }
            if (tick == 1)
            {
                Check(primary.Draws[2] is Ff7BattlePrimaryBlasterDraw { Resource: 3, Weight: 31, Basis.Up: { X: 135, Y: 461, Z: 135 } }, "Blaster changed the shell rotation or brightness.");
            }
            if (tick == 37)
            {
                Ff7BattlePrimaryBlasterDraw[] models = primary.Draws.OfType<Ff7BattlePrimaryBlasterDraw>().ToArray();
                Check(models[0] is { Resource: 9, Weight: 63, Basis.Right: { X: -7850, Y: 0, Z: -6572 } } && models[1] is { Resource: 9, Basis.Right.X: -3925 }, $"Blaster changed dual beam geometry. {models[0]}");
                Check(models[2] is { Resource: 4, Position: { X: 424, Y: -824, Z: -720 } } && models[^1] is { Resource: 11, Basis.Up.Y: 960 }, "Blaster changed orb endpoint or field animation.");
                primary = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(primary))!;
            }
            if (tick == 51)
            {
                Check(primary.StageRed == 32 && primary.StageTransparency == 4095 && primary.Draws.OfType<Ff7BattlePrimaryBlasterDraw>().First(draw => draw.Resource == 21) is { Frame: 0, Position: { X: 990, Y: -728, Z: -1287 } }, "Blaster changed the first rising particle.");
            }
            if (tick == 72)
            {
                Check(primary.PositionedSounds.Single() is { Sound: 250, Actor: 0 } && primary.Draws.OfType<Ff7BattlePrimaryBlasterDraw>().First(draw => draw.Resource == 22).Position is { X: 432, Y: -721, Z: -520 }, "Blaster changed hit sound or scatter.");
            }
        }
        Check(counts.SequenceEqual([60, 20, 30, 30, 10, 10, 10, 40, 40, 20, 5, 5, 5, 5, 5, 5, 5, 5, 1, 1, 0, 240, 64]), $"Blaster emitted {string.Join(',', counts)}.");
        Check(calls == 42 && primary.Blaster is { Beam: 2, Orb: 2, Charge: 2 } && !primary.HasCallbacks && primary.StageTransparency == 0, "Blaster changed its final random, stage or shared counters.");
        primary = Ff7BattlePrimaryEffects.Advance(Ff7BattlePrimaryEffects.ScheduleBlaster(primary, 4, 1), context);
        Check(primary.Draws[1] is Ff7BattlePrimaryBlasterDraw { Resource: 2, Weight: 63 }, "Blaster reset the shared charge between casts.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
