using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeRemoveTests
{
    public static void Run()
    {
        CheckCallbacks();
        NativeSharedEffectTests.CheckMagic(0x1A, (ushort?)null, 79, 56, state => state.Slots.OfType<Ff7BattlePrimaryRemoveFloor>().SingleOrDefault()?.Age - 1, CheckInstalled, finish: CheckResult, fixedPan: 64, requiresContact: false);
    }

    private static void CheckInstalled(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        foreach (Ff7BattleActorModelWrite write in state.ActorWrites.Where(value => value.ActorScale.HasValue))
        {
            int target = write.Target;
            Vector3 position = new(write.WorldX!.Value, write.WorldY!.Value, write.WorldZ!.Value);
            Check(battle.VisualPlacement(target).Position == position && battle.GetActorScale(target) == write.ActorScale, "Remove did not update live position and size together.");
        }
        if (age == 34)
        {
            Check(state.ActorWrites.Count > 0, "Remove did not animate a single recipient.");
            foreach (Ff7BattleActorModelWrite write in state.ActorWrites)
            {
                short rendered = battle.ActorModelOutput(write.Target).NativeScale;
                Check(rendered == 4096 - 4096 * 13 / 30, $"Remove published unexpected rendered scale {rendered}.");
            }
        }
        if (age == 51)
        {
            foreach (Ff7BattleActorState actor in battle.Actors.Where(actor => actor.Actor.Slot >= 4))
            {
                int target = actor.Actor.Slot;
                bool removed = (battle.Capture().WithdrawnMask.GetValueOrDefault() & 1 << target) != 0;
                Check(battle.ActorModelOutput(target).Visible != removed && battle.GetActorScale(target) == 4096, "Remove did not hide the correct recipients and restore their scale.");
            }
        }
    }

    private static void CheckResult(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        ushort withdrawn = battle.Capture().WithdrawnMask.GetValueOrDefault();
        Check(withdrawn != 0 && (withdrawn & targets) == withdrawn, "Remove did not withdraw a valid recipient.");
    }

    private static void CheckCallbacks()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), random.NextCrt,
            ActorModel: slot => slot == 4 ? new(ScaleOverride: true) : throw new InvalidOperationException())
        {
            ActorRoot = slot => slot == 4 ? new(1900, -350, -2000) : throw new InvalidOperationException(),
            ActorScale = slot => slot == 4 ? 4096 : throw new InvalidOperationException()
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleRemove(new(), 0x50, 0x30, new(100, -600, 300), 8);
        int particles = 0;
        for (int tick = 0; tick <= 70; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(8) == (tick < 70) && state.ImpactTargets == 0, $"Remove changed contact or retirement at {tick}.");
            Check(state.ActorWrites.Count == (tick is >= 20 and <= 50 ? 1 : 0), "Remove changed the shrink interval or moved a missed target.");
            if (tick is >= 20 and <= 50)
            {
                Ff7BattleActorModelWrite write = state.ActorWrites.Single();
                int step = tick < 50 ? tick - 19 : 0;
                int scale = tick < 50 ? 4096 - 4096 * (tick - 20) / 30 : 4096;
                Check(write.Target == 4 && write.WorldX == 1900 - step * 60 && write.WorldY == -350 - step * 8 && write.WorldZ == -2000 + step * 76 && write.ActorScale == scale, "Remove changed signed translation or scale.");
                if (tick == 50)
                {
                    Check(write.Modifiers is { Visible: false, ScaleOverride: false }, "Remove failed to hide the original model.");
                }
            }

            Ff7BattlePrimaryRemoveDraw[] draws = state.Draws.Cast<Ff7BattlePrimaryRemoveDraw>().ToArray();
            if (tick == 70)
            {
                Check(draws.Length == 0, "Remove redrew the ground on its retiring pass.");
                continue;
            }
            Check(draws[0] is { Layer: Ff7BattleRemoveLayer.Floor, Position.Y: 0 } && draws[0].Frame == tick % 14 && draws[1].Layer == Ff7BattleRemoveLayer.Glow, "Remove changed its ground layering or palette cycle.");
            int ground = tick < 20 ? tick * 9472 / 20 : tick <= 60 ? 9472 : 9472 - (tick - 60) * 9472 / 10;
            Check(draws[0].Scale == ground && draws[1].Scale == ground, "Remove changed the ground envelope.");
            Ff7BattlePrimaryRemoveDraw? vortex = draws.SingleOrDefault(value => value.Layer == Ff7BattleRemoveLayer.Vortex);
            Check((vortex is not null) == (tick is >= 2 and <= 61), "Remove changed the mesh lifetime.");
            if (tick == 23)
            {
                Check(vortex?.Basis?.Right == new Ff7BattleBraverPoint(6315, 0, -10539), $"Remove changed vortex orientation to {vortex?.Basis?.Right}.");
            }
            if (tick == 61)
            {
                Check(vortex?.Weight == 26, "Remove lost its last mesh fade step.");
            }
            foreach (Ff7BattlePrimaryRemoveDraw draw in draws.Where(value => value.Layer == Ff7BattleRemoveLayer.Particle))
            {
                Check(draw.Owner == 8, "Remove lost particle ownership.");
                if (particles == 0)
                {
                    Check(draw.Position == new Ff7BattleBraverPoint(-4859, -3467, 1634) && draw.Scale == 4484 && draw.Weight == 0, "Remove lost its first random particle.");
                }
                if (tick == 26 && draw == draws[2])
                {
                    Check(draw.Position == new Ff7BattleBraverPoint(-101, -255, 360) && draw.Weight == 255, "Remove lost the last position on the initial arc.");
                }
                particles++;
            }
        }
        Check(particles == 2430 && random.Capture().CrtSeed == 0x8871F849, "Remove changed particle draws or random consumption.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
