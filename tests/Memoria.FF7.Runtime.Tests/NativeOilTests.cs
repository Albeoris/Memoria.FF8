using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

internal static class NativeOilTests
{
    public static void Run()
    {
        Ff7BattlePrimaryState first = CheckCast(new(), 0);
        Ff7BattlePrimaryState second = CheckCast(first, 1);
        Ff7BattlePrimaryState water = Ff7BattlePrimaryEffects.ScheduleWaterGun(second, 4, 1);
        Check(water.WaterGun is { Stretch: 1, Width: 8192 } && water.Oil is { Stretch: 9, Width: -8192 }, "Water Gun overwrote the oil stream dimensions.");
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(root))
        {
            Ff7Installation installation = Ff7Installation.Discover(root);
            NativeSceneEffectTests.CheckInstalled(installation, 0x0F, 213, 40, Age, [(773, 0x1A4), (774, 0x1A4)], sourcePan: true, restoreWhen: battle => battle.PrimaryEffects is { } primary && Age(primary) == 6);
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryWaterGunController>().SingleOrDefault()?.Age - 1;

    private static Ff7BattlePrimaryState CheckCast(Ff7BattlePrimaryState initial, int previous)
    {
        int calls = 0;
        int samples = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => ++samples * 97 & 32767)
        {
            JointPoint = (actor, selector) =>
            {
                calls++;
                return (actor, selector) switch
                {
                    (4, 0) => new(-1100, -680, 1100),
                    (0, 0) => new(425, -825, -721),
                    _ => throw new InvalidOperationException()
                };
            }
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleOil(initial, 4, 1, owner: 6);
        Ff7BattleSecondaryState secondary = new();
        int sparks = 0;
        for (int tick = 0; tick < 50; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(6) == (tick < 49) && state.ImpactTargets == (tick == 40 ? 1 : 0), $"Oil changed timing at {tick}.");
            Check(state.PositionedSounds.Count == (tick == 15 ? 1 : 0), $"Oil sound occurred at {tick}.");
            Check(state.SecondaryCallbacks.Count == (tick is >= 5 and <= 8 ? 3 : 0), $"Oil changed splash timing at {tick}.");
            secondary = Ff7BattleSecondaryEffects.ScheduleCallbacks(secondary, state.SecondaryCallbacks);
            secondary = Ff7BattleSecondaryEffects.Advance(secondary, (_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), context.NextCrt);
            Check(secondary.Billboards.All(draw => draw is { Bank: Ff7BattleBillboardBank.Oil, Resource: 11 }), "Oil submitted a hidden splash.");
            sparks += secondary.Billboards.Count;
            Check(state.Draws.Count == (tick is < 8 or >= 15 and < 35 ? 1 : 0), $"Oil mesh count changed at {tick}.");
            if (tick == 0)
            {
                Ff7BattleBraverPoint up = previous == 0 ? new(-557, 52, 665) : new(-2786, 264, 3328);
                Check(state.Draws[0] is Ff7BattlePrimaryWaterGunModelDraw { Oil: true, Resource: 0 } stream && stream.Basis.Up == up && stream.Basis.Right.X == (previous == 0 ? -6280 : 0), $"Oil changed the stream basis. {state.Draws[0]}");
            }
            if (tick == 5)
            {
                Check(secondary.Slots[0] is Ff7BattleTimedBillboard { Resource: 10, Position: { X: -78, Y: -1231, Z: -1030 } } && secondary.Billboards.Single().Position is { X: 204, Y: -949, Z: -748 }, "Oil lost secondary slots or scatter order.");
            }
            if (tick == 15)
            {
                Check(state.PositionedSounds.Single() is { Actor: 0, Sound: 10 }, "Oil omitted the target sound.");
            }
            if (tick is >= 15 and < 35)
            {
                int age = tick - 15;
                int alpha = 24 * (Math.Min(8, age) - Math.Max(0, age - 13) + previous);
                Check(state.Draws[0] is Ff7BattlePrimaryWaterGunModelDraw { Oil: true, Position: { X: 425, Y: 0, Z: -721 }, Basis.Up.Z: 10240 } draw && draw.Resource == age % 8 + 1 && draw.Alpha == alpha, $"Oil changed puddle geometry or fade at {tick}.");
            }
            if (tick == 22)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
        }
        Check(calls == 14 && samples == 36 && sparks == 20 && state.OilAlpha == previous + 1 && secondary.Slots.All(slot => slot is null), "Oil changed its final state or particle counts.");
        return state;
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
