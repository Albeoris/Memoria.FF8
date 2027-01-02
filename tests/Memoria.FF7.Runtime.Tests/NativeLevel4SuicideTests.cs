using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeLevel4SuicideTests
{
    public static void Run()
    {
        CheckCallbacks(false);
        CheckCallbacks(true);
        NativeSharedEffectTests.CheckInstalled(1, null, 278, 22, state => state.Slots.OfType<Ff7BattlePrimaryLevel4SuicideController>().FirstOrDefault()?.Age - 1, CheckInstalled, finish: CheckResult, prepare: SetLevels, verifyPointSounds: true, contactMask: ContactMask);
    }

    private static void SetLevels(Ff7BattleSnapshot initial)
    {
        for (int i = 0; i < initial.Actors.Length; i++)
        {
            Ff7BattleActorState state = initial.Actors[i];
            if (state.Actor.Slot is 4 or 5)
            {
                initial.Actors[i] = state with { Actor = state.Actor with { Level = (ushort)(state.Actor.Slot + 4) } };
            }
        }
    }

    private static ushort ContactMask(Ff7BattlePrimaryState state)
    {
        ushort targets = 0;
        foreach (Ff7BattlePrimaryLevel4SuicideController controller in state.Slots.OfType<Ff7BattlePrimaryLevel4SuicideController>())
        {
            if (controller.Age == controller.Segments + 22)
            {
                targets |= (ushort)(1 << controller.Target);
            }
        }
        return targets;
    }

    private static void CheckInstalled(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (age == 11)
        {
            Check(state.Draws.OfType<Ff7BattlePrimaryLevel4SuicideDraw>().Any(draw => draw.Sparks.Length == 40), "L4 Suicide lost its first spark cone.");
        }
    }

    private static void CheckResult(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        Ff7BattleAiActor first = battle.Actors.Single(value => value.Actor.Slot == 4).Actor;
        Ff7BattleAiActor second = battle.Actors.Single(value => value.Actor.Slot == 5).Actor;
        Check(targets == 0x30 && first.Level == 8 && first.HitPoints == initial.Actors.Single(value => value.Actor.Slot == 4).Actor.HitPoints - 9999 && (first.Statuses & Ff7NativeBattleStatuses.Small) != 0, $"L4 Suicide left the level-eight actor with {first.HitPoints} HP and statuses {first.Statuses:X8}.");
        Check(second.Level == 9 && second.HitPoints == initial.Actors.Single(value => value.Actor.Slot == 5).Actor.HitPoints && (second.Statuses & Ff7NativeBattleStatuses.Small) == 0, "L4 Suicide changed the level-nine actor.");
    }

    private static void CheckCallbacks(bool group)
    {
        int tick = 0;
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => 999, random.NextCrt,
            JointPoint: (slot, joint) => (tick, slot, joint) switch
            {
                (0, 1, 0) => new(100, -800, 300),
                (0, 4, 0) => new(1900, -350, -2000),
                (1, 6, 0) => new(100, -400, 300),
                _ => throw new InvalidOperationException()
            }) { BaseCollisionRadius = _ => 510 };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleLevel4Suicide(new(), 1, group ? (ushort)0x50 : (ushort)0x10, 8);
        int rings = 0;
        int sparks = 0;
        int blasts = 0;
        for (; tick <= 42; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            int expected = tick == 34 ? 0x10 : group && tick == 23 ? 0x40 : 0;
            Check(state.HasOwner(8) == (tick < 42) && state.ImpactTargets == expected, $"L4 Suicide changed contact or retirement at {tick}.");
            Check(state.PositionedSounds.Count == (tick == 24 || group && tick == 13 ? 1 : 0), "L4 Suicide changed its arrival sound timing.");
            if (state.PositionedSounds.Count > 0)
            {
                Ff7BattleBraverPoint point = tick == 24 ? new(1900, -350, -2000) : new(100, -400, 300);
                Check(state.PositionedSounds.Single() is { Sound: 250 } cue && cue.Point == point, "L4 Suicide played its arrival sound at the wrong joint.");
            }
            foreach (Ff7BattlePrimaryLevel4SuicideDraw draw in state.Draws.Cast<Ff7BattlePrimaryLevel4SuicideDraw>())
            {
                Check(draw.Owner == 8, "L4 Suicide changed draw owner.");
                if (draw.Layer == Ff7BattleLevel4SuicideLayer.Path)
                {
                    if (tick == 0)
                    {
                        Check(draw.Path.Length == 14 && draw.Path[0] == new Ff7BattleLevel4SuicideNode(new(100, 0, 300), 2238, -3429, 4095), $"L4 Suicide changed its starting ring to {draw.Path[0]}.");
                        Check(draw.Path[1].Center == new Ff7BattleLevel4SuicidePoint(313, 0, 161) && draw.Path[^1] == new Ff7BattleLevel4SuicideNode(new(1871, 0, -2290), 3805, -1515, 4096), $"L4 Suicide changed its final ring to {draw.Path[^1]}.");
                    }
                    int age = draw.Path.Length == 14 ? tick : tick - 1;
                    Check(draw.Frame == Math.Max(0, age - 11) && draw.Brightness == Math.Min(8, age) * 6, "L4 Suicide changed its path shrink or color.");
                    rings += draw.Path.Length - draw.Frame;
                }
                else if (draw.Layer == Ff7BattleLevel4SuicideLayer.Sparks)
                {
                    if (!group && tick == 11)
                    {
                        Check(draw.Sparks[0] == new Ff7BattleLevel4SuicideSpark(new(174, -405, 35), new(149, 25, 275), 560), $"L4 Suicide changed its first triangle to {draw.Sparks[0]}.");
                    }
                    sparks += draw.Sparks.Length;
                }
                else
                {
                    if (!group && blasts == 0)
                    {
                        Check(tick == 25 && draw.Position == new Ff7BattleBraverPoint(1847, -669, -1745) && draw.Scale == 14801, "L4 Suicide changed its first blast.");
                    }
                    blasts++;
                }
            }
        }
        Check(rings == (group ? 282 : 258) && sparks == (group ? 560 : 520) && blasts == (group ? 192 : 96), "L4 Suicide changed its packet counts.");
        Check(random.Capture().CrtSeed == (group ? 0x24398383 : 0xE0FC6D00), "L4 Suicide changed random consumption.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
