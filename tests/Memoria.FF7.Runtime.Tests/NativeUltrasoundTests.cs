using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeUltrasoundTests
{
    public static void Run()
    {
        VerifyTimeline();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(root))
        {
            Ff7Installation installation = Ff7Installation.Discover(root);
            NativeSceneEffectTests.CheckInstalled(installation, 0x0B, 280, 23, Age, [(161, 0x254)], sourcePan: true, checkResult: battle => (battle.Actors[0].Actor.Statuses & Ff7NativeBattleStatuses.Fury) != 0);
            NativeSceneEffectTests.CheckInstalled(installation, 0x0B, 280, 23, Age, [(708, 0x2B7)], sourcePan: true, checkResult: battle => battle.Actors[0].Actor.HitPoints < 9999 && (battle.Actors[0].Actor.Statuses & Ff7NativeBattleStatuses.Silence) != 0);
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryUltrasoundController>().FirstOrDefault()?.Age - 1 ?? (state.ImpactTargets == 1 ? 23 : null);

    private static void VerifyTimeline()
    {
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => throw new InvalidOperationException())
        {
            JointPoint = (actor, joint) => (actor, joint) switch
            {
                (4, 8) => new(-1100, -680, 1100),
                (0, 0) => new(425, -825, -721),
                (1, 0) => new(-320, -960, -1350),
                _ => throw new InvalidOperationException()
            }
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleUltrasound(new(), 4, 3, owner: 7);
        int rings = 0;
        int sparks = 0;
        for (int tick = 0; tick <= 32; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(7) == (tick < 32), $"Ultrasound changed its owner lifetime on pass {tick}.");
            int mask = tick == 23 ? 1 : tick == 27 ? 2 : 0;
            Check(state.ImpactTargets == mask, $"Ultrasound changed its contact order on pass {tick}.");
            Ff7BattlePrimaryUltrasoundDraw[] batch = state.Draws.Cast<Ff7BattlePrimaryUltrasoundDraw>().ToArray();
            rings += batch.Count(draw => draw.Resource == 0);
            sparks += batch.Count(draw => draw.Resource == 1);
            if (tick == 11)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 14)
            {
                Ff7BattlePrimaryUltrasoundDraw first = batch.Single(draw => draw.Resource == 0 && draw.Frame == 14);
                Check(first.Basis?.Right == new Ff7BattleBraverPoint(-5868, 0, -4901) && first.Position == new Ff7BattleBraverPoint(-36, -778, -174), $"Ultrasound changed its flight basis or motion {first}.");
            }
            if (tick == 16)
            {
                Check(batch.Single(draw => draw.Resource == 1).Position == new Ff7BattleBraverPoint(425, -1425, -721), "Ultrasound moved the first spark.");
            }
            if (tick == 28)
            {
                Check(batch.Any(draw => draw.Resource == 1 && draw.Frame == 5 && draw.Position == new Ff7BattleBraverPoint(-220, -1470, -721)), "Ultrasound moved the final spark of the first target.");
            }
        }
        Check(rings == 400 && sparks == 96, $"Ultrasound emitted {rings} rings and {sparks} sprites.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
