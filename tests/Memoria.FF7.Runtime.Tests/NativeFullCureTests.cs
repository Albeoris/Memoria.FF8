using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeFullCureTests
{
    public static void Run()
    {
        CheckSequence();
        NativeSharedEffectTests.CheckMagic(0x33, (ushort?)null, 510, 35, Age, CheckFrame, finish: CheckHealing, setup: WoundTarget);
    }

    private static int? Age(Ff7BattlePrimaryState primary)
    {
        return primary.Slots.OfType<Ff7BattlePrimaryFullCureController>().SingleOrDefault()?.Age - 1;
    }

    private static void WoundTarget(Ff7BattleSnapshot initial, Ff7BattleCommand command, ushort argument, ushort targets)
    {
        int target = BitOperations.TrailingZeroCount(targets);
        Ff7BattleActorState actor = initial.Actors[target];
        initial.Actors[target] = actor with { Actor = actor.Actor with { HitPoints = 1 } };
    }

    private static void CheckFrame(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (age == 35)
        {
            Check(state.Draws.OfType<Ff7BattlePrimaryFullCureLightDraw>().Count() == 90 && state.Draws.OfType<Ff7BattlePrimaryFullCureModelDraw>().Any(draw => !draw.Ring && draw.Weight == 255), "Full Cure lost lights or the central model on contact.");
        }
    }

    private static void CheckHealing(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        int target = BitOperations.TrailingZeroCount(targets);
        Ff7BattleActorState actor = battle.Actors.Single(value => value.Actor.Slot == target);
        Check(initial.Actors[target].Actor.HitPoints == 1 && actor.Actor.HitPoints == actor.Actor.MaxHitPoints, "Full Cure did not restore the wounded target to maximum HP.");
    }

    private static void CheckSequence()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 490, random.NextCrt, JointPoint: (slot, selector) => slot == 4 && selector == 0 ? new Vector3(500, -300, 7400) : throw new InvalidOperationException());
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleFullCure(new(), 0x10, owner: 5);
        int rings = 0;
        int column = 0;
        int lights = 0;
        for (int tick = 0; tick <= 80; tick++)
        {
            Ff7BattlePrimaryState previous = primary;
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            Check(primary.HasCallbacks == (tick < 80), $"Full Cure left its pool active beyond the last stage callback at {tick}.");
            Check(primary.ImpactTargets == (tick == 35 ? 0x10 : 0), "Full Cure changed its contact timing.");
            Check(primary.Draws.All(draw => draw.Owner == 5), "Full Cure lost its draw owner.");
            rings += primary.Draws.OfType<Ff7BattlePrimaryFullCureModelDraw>().Count(draw => draw.Ring);
            column += primary.Draws.OfType<Ff7BattlePrimaryFullCureModelDraw>().Count(draw => !draw.Ring);
            lights += primary.Draws.OfType<Ff7BattlePrimaryFullCureLightDraw>().Count();
            if (tick == 10)
            {
                Check(primary.Slots.OfType<Ff7BattlePrimaryFullCurePool>().Single().Particles.Count == 3 && lights == 0, "Full Cure rendered lights on the emission pass.");
            }
            if (tick == 11)
            {
                Check(previous.Slots.OfType<Ff7BattlePrimaryFullCurePool>().Single().Particles[0].Age == 0, "Full Cure changed a published particle snapshot.");
                Ff7BattlePrimaryFullCureLightDraw first = primary.Draws.OfType<Ff7BattlePrimaryFullCureLightDraw>().First();
                Check(first is { X: 497, Y: 0, Z: 7359, Scale: 1924, Weight: 255 }, $"Full Cure changed its rising light. {first}");
            }
            if (tick == 16)
            {
                Ff7BattlePrimaryFullCureLightDraw falling = primary.Draws.OfType<Ff7BattlePrimaryFullCureLightDraw>().First(draw => draw.Weight == 0);
                Check(falling is { X: -608, Y: -3067, Z: 6490, Scale: 1405 }, $"Full Cure changed its rotating light. {falling}");
            }
            if (tick == 30)
            {
                Check(primary.Slots.OfType<Ff7BattlePrimaryFullCurePool>().Single().Particles.Count(particle => particle.Scale != 0) == 93, "Full Cure did not reuse the vacated slots in order.");
                primary = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(primary))!;
            }
            if (tick == 69)
            {
                Ff7BattlePrimaryFullCureLightDraw last = primary.Draws.OfType<Ff7BattlePrimaryFullCureLightDraw>().Last();
                Check(last is { X: 146, Y: -576, Z: 5658, Scale: 1691, Weight: 50 }, $"Full Cure changed its last particle. {last}");
            }
            if (tick == 74)
            {
                Check(primary.Draws.OfType<Ff7BattlePrimaryFullCureModelDraw>().Single() is { Ring: false, Scale: 103, Weight: 12 }, "Full Cure changed the closing column.");
            }
            if (tick is 10 or 75 or 79)
            {
                Check(primary.StageTransparency == (tick == 10 ? 2047 : tick == 75 ? 1637 : 0), "Full Cure changed the stage interpolation.");
            }
        }
        Check(rings == 90 && column == 50 && lights == 3000 && random.Capture().CrtSeed == 0x47400191, $"Full Cure changed its packet counts or random stream. Rings {rings}, columns {column}, lights {lights}.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
