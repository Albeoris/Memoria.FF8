using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeBreakTests
{
    public static void Run()
    {
        VerifyLayers();
        NativeSharedEffectTests.CheckMagic(0x30, (ushort?)null, 85, 20, Age, CheckFrame, finish: CheckDamage);
        NativeSharedEffectTests.CheckItem(0x2B, 85, 20, Age, CheckFrame, finish: CheckPetrification);
    }

    private static void VerifyLayers()
    {
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => throw new InvalidOperationException())
        {
            BaseCollisionRadius = _ => 313,
            ActorScale = _ => 3671,
            JointPoint = (target, joint) => joint == 0 ? new(target == 4 ? 425 : -380, -825, -721) : throw new InvalidOperationException()
        };
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleBreak(new(), 0x10, 7);
        int[] counts = new int[3];
        for (int tick = 0; tick <= 45; tick++)
        {
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            Check(primary.HasCallbacks == (tick < 45), $"Break retired at the wrong tick {tick}.");
            Check(primary.ImpactTargets == (tick == 20 ? 0x10 : 0), $"Wrong Break contact at {tick}.");
            foreach (Ff7BattlePrimaryBreakDraw draw in primary.Draws)
            {
                Check(draw.Position is { X: 425, Y: 0, Z: -721 } && draw.Owner == 7, "Break did not retain the selected joint's ground position.");
                Check(draw.Frame == counts[(int)draw.Layer]++, "Break skipped an authored draw.");
                switch (draw.Layer)
                {
                    case Ff7BattleBreakLayer.Wind:
                        Check(tick == draw.Frame && draw.Yaw == -192 * tick, "Break lost the shared wind rotation.");
                        if (tick == 0)
                        {
                            Check(draw is { Scale: 140, Height: 0, Weight: 255 }, "Wrong Break wind start.");
                        }
                        if (tick == 24)
                        {
                            Check(draw is { Scale: 586, Height: 471, Weight: 26 }, "Wrong Break wind fade.");
                        }
                        break;
                    case Ff7BattleBreakLayer.Rock:
                        Check(tick == draw.Frame + 15 && draw.Scale == 420 && draw.Height == 420, "Wrong Break rock size or start tick.");
                        Check(draw.Solid == (tick is >= 20 and < 35), "Break used the wrong rock material.");
                        if (tick is 15 or 16 or 19 or 20 or 35 or 44)
                        {
                            int weight = tick switch { 15 => 0, 16 => 51, 19 => 204, 44 => 25, _ => 255 };
                            Check(draw.Weight == weight, $"Wrong Break rock intensity at {tick}.");
                        }
                        break;
                    case Ff7BattleBreakLayer.Ring:
                        Check(tick == draw.Frame + 20 && draw.Height == 4096, "Wrong Break ring timing.");
                        if (tick == 39)
                        {
                            Check(draw is { Scale: 2825, Weight: 12 }, "Wrong Break ring fade.");
                        }
                        break;
                }
            }
            if (tick == 17)
            {
                primary = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(primary))!;
            }
        }
        Check(counts.SequenceEqual([25, 30, 20]) && primary.BreakYaw == -4800, "Break did not drain all three layers.");
        primary = Ff7BattlePrimaryEffects.ScheduleBreak(primary, 0x30);
        primary = Ff7BattlePrimaryEffects.Advance(primary, context);
        Check(primary.Draws is [Ff7BattlePrimaryBreakDraw { Position.X: 425, Yaw: -4800 }, Ff7BattlePrimaryBreakDraw { Position.X: -380, Yaw: -4992 }], "Break did not process simultaneous targets in primary slot order.");
        for (int tick = 1; tick <= 20; tick++)
        {
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
        }
        Check(primary.ImpactTargets == 0x30, "Break staggered a group strike.");
    }

    private static int? Age(Ff7BattlePrimaryState primary) => primary.Draws.OfType<Ff7BattlePrimaryBreakDraw>().FirstOrDefault(draw => draw.Layer == Ff7BattleBreakLayer.Wind)?.Frame;

    private static void CheckFrame(Ff7BattleSession battle, Ff7BattlePrimaryState primary, int age)
    {
        if (age == 20)
        {
            Check(primary.Draws.OfType<Ff7BattlePrimaryBreakDraw>().Select(draw => draw.Layer).SequenceEqual([Ff7BattleBreakLayer.Wind, Ff7BattleBreakLayer.Rock, Ff7BattleBreakLayer.Ring]), "Break did not overlap its layers at impact.");
        }
    }

    private static void CheckDamage(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        Ff7BattleActorState actor = battle.Actors.Single(value => (targets & 1 << value.Actor.Slot) != 0);
        Ff7BattleActorState before = initial.Actors.Single(value => value.Actor.Slot == actor.Actor.Slot);
        Check(actor.Actor.HitPoints < before.Actor.HitPoints, "Break failed to deal damage.");
    }

    private static void CheckPetrification(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        Ff7BattleActorState actor = battle.Actors.Single(value => (targets & 1 << value.Actor.Slot) != 0);
        Ff7BattleActorState before = initial.Actors.Single(value => value.Actor.Slot == actor.Actor.Slot);
        Check((before.Actor.Statuses & 0x4000) == 0 && (actor.Actor.Statuses & 0x4000) != 0, "Break's item alias failed to petrify its target.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
