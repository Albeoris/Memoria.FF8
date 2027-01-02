using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeLevel5DeathTests
{
    public static void Run()
    {
        CheckCallbacks();
        NativeSharedEffectTests.CheckInstalled(0x13, null, null, 35, state => state.Slots.OfType<Ff7BattlePrimaryLevel5DeathStage>().SingleOrDefault()?.Age - 1, CheckInstalled, step: 2, finish: CheckResult, prepare: SetLevels);
    }

    private static void SetLevels(Ff7BattleSnapshot initial)
    {
        for (int i = 0; i < initial.Actors.Length; i++)
        {
            Ff7BattleActorState state = initial.Actors[i];
            if (state.Actor.Slot is 4 or 5)
            {
                initial.Actors[i] = state with { Actor = state.Actor with { Level = (ushort)(state.Actor.Slot + 6) } };
            }
        }
    }

    private static void CheckInstalled(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (age == 17)
        {
            Check(state.StageTransparency == 2560 && state.Draws.OfType<Ff7BattlePrimaryLevel5DeathDraw>().Count(draw => draw is { Model: true, Weight: 127 }) == 2, "L5 Death must light both actors before resolving their level check.");
        }
    }

    private static void CheckResult(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        Ff7BattleAiActor first = battle.Actors.Single(value => value.Actor.Slot == 4).Actor;
        Ff7BattleAiActor second = battle.Actors.Single(value => value.Actor.Slot == 5).Actor;
        Check(targets == 0x30 && first is { Level: 10, HitPoints: 0 } && (first.Statuses & Ff7NativeBattleActionResolver.Death) != 0, "L5 Death did not knock out the level-ten recipient.");
        Check(second.Level == 11 && second.HitPoints == initial.Actors.Single(value => value.Actor.Slot == 5).Actor.HitPoints && battle.LastHit is { Target: 5, Damage.Missed: true }, "L5 Death changed the level-eleven recipient.");
    }

    private static void CheckCallbacks()
    {
        int tick = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => throw new InvalidOperationException(),
            JointPoint: (slot, joint) => joint == 0 ? new(100 * slot, -300, 400 + tick) : throw new InvalidOperationException());
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleLevel5Death(new(), 0x50, 8);
        int draws = 0;
        for (; tick <= 54; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            int hit = tick switch { 35 => 0x10, 37 => 0x40, _ => 0 };
            Check(state.HasOwner(8) == (tick < 54) && state.ImpactTargets == hit, "L5 Death changed group contact or retirement.");
            int transparency = tick switch { < 8 => tick * 320, <= 48 => 2560, < 53 => (56 - tick) * 320, _ => 0 };
            Check(state.StageTransparency == transparency, "L5 Death released the stage at the wrong time.");
            if (tick is 0 or 2)
            {
                Ff7BattlePrimaryPositionedSound cue = state.PositionedSounds.Single();
                Check(cue.Sound == 170 && cue.Point == new Ff7BattleBraverPoint((short)(400 + tick * 100), -300, (short)(400 + tick)), "L5 Death did not sound at the delayed joint sample.");
            }
            else
            {
                Check(state.PositionedSounds.Count == 0, "L5 Death repeated its entry sound.");
            }
            foreach (Ff7BattlePrimaryLevel5DeathDraw draw in state.Draws.Cast<Ff7BattlePrimaryLevel5DeathDraw>())
            {
                int age = tick - (draw.Position.X == 400 ? 0 : 2);
                Check(draw.Owner == 8 && draw.Position.Z == 400 + tick - age && age is >= 0 and <= 45, "L5 Death did not freeze each layer at its own joint.");
                Check(draw.Model == (draws % 2 == 1) && draw.Scale == (draw.Model ? 5084 : 7372), "L5 Death changed the draw order or scales.");
                Check(draw.Frame == (draw.Model ? 0 : age % 8), "L5 Death lost the eight-frame sprite loop.");
                if (age is 0 or 45)
                {
                    Check(draw.Weight == 0, "L5 Death must begin and end at zero intensity.");
                }
                draws++;
            }
        }
        Check(draws == 184, "L5 Death lost a layer or changed its lifetime.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
