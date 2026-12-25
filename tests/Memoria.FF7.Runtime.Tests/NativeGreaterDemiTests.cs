using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeGreaterDemiTests
{
    public static void Run()
    {
        VerifyTimeline(false);
        VerifyTimeline(true);
        NativeSharedEffectTests.CheckMagic(0x2B, 0x39, 80, 8, Age, CheckFrame, step: 8, finish: CheckHalf, setup: PrepareHit, contactSound: 75, perTargetSound: true);
        NativeSharedEffectTests.CheckMagic(0x2C, (ushort?)null, 80, 19, Age, CheckFrame, finish: CheckThreeQuarters, setup: PrepareHit, perTargetSound: true, verifyPointSounds: true);
    }

    private static void VerifyTimeline(bool third)
    {
        int tick = 0;
        int random = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => random++ % 3 == 2 ? 0 : 7)
        {
            BaseCollisionRadius = _ => 257,
            JointPoint = (slot, joint) => joint == 0 ? Joint(slot, tick) : throw new InvalidOperationException()
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleGreaterDemi(new(), 1, 0x10, third, owner: 7);
        int[] counts = new int[5];
        int launch = third ? 4 : 0;
        int impact = third ? 19 : 8;
        int end = third ? 62 : 53;
        for (; tick <= end; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(7) == (tick < end) && state.ImpactTargets == (tick == impact ? 0x10 : 0), $"Demi changed retirement or contact at {tick}.");
            Ff7BattlePrimaryGravityDraw[] draws = state.Draws.OfType<Ff7BattlePrimaryGravityDraw>().ToArray();
            foreach (Ff7BattlePrimaryGravityDraw draw in draws)
            {
                counts[(int)draw.Layer]++;
            }
            if (tick == launch)
            {
                Ff7BattlePrimaryGravityDraw trail = draws.Single();
                Vector3 start = Joint(1, launch);
                Vector3 delta = (Joint(4, 0) - start) / 8;
                Vector3 expected = start + new Vector3((int)delta.X, (int)delta.Y, (int)delta.Z);
                Check(trail.Layer == Ff7BattleGravityLayer.Trail && trail.Position.Position == expected && trail.Frame == 0 && trail.Scale == (third ? 4608 : 3328), "Gravity projectile lost its signed first step.");
                Check(state.PositionedSounds.Single() is { Sound: 80, Point: { } source } && source.Position == start, "Gravity launch sound missed its source joint.");
            }
            else if (tick == launch + 8)
            {
                Ff7BattlePrimaryGravityDraw orb = draws.Single(draw => draw.Layer == Ff7BattleGravityLayer.Orb);
                Check(orb.Position.Position == Joint(4, third ? 0 : 8) && orb.Radius == 257 && orb.Scale == (third ? 256 : 12288), "Gravity orb lost its sampled joint, scale or base radius.");
                Check(state.PositionedSounds.Single() is { } sound && sound.Sound == (third ? 74 : 75) && sound.Point == orb.Position, "Gravity orb sound missed its joint.");
                if (third)
                {
                    Check(draws.Where(draw => draw.Layer == Ff7BattleGravityLayer.Lightning).Select(draw => draw.Frame).SequenceEqual([0, 2, 4]), "Demi3 lost its lightning phases.");
                    Ff7BattleGravityStreak ray = draws.Single(draw => draw.Layer == Ff7BattleGravityLayer.Streak).Streaks![0];
                    Check(ray == new Ff7BattleGravityStreak(0, 1514, 0, 507, -1, 0, 0, 0, 0), "Demi3 changed its normalized streak normal.");
                }
            }
            else
            {
                Check(state.PositionedSounds.Count == 0, "Unexpected gravity sound.");
            }
            if (tick == (third ? 16 : 8))
            {
                Ff7BattlePrimaryGravityDraw ring = draws.First(draw => draw.Layer == Ff7BattleGravityLayer.Ring);
                Check(ring.RingPoint(ring.RingBasis(), 0).Position == ring.Position.Position + new Vector3(0, third ? 750 : 500, 0), "Gravity ring radius changed.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
        }
        Check(counts.SequenceEqual(third ? new[] { 40, 50, 80, 150, 43 } : new[] { 40, 40, 50, 45, 0 }), $"Gravity layer counts changed to {string.Join(',', counts)}.");
        Check(random == (third ? 480 : 0), "Gravity consumed an unexpected number of CRT values.");

        static Vector3 Joint(int slot, int frame) => slot == 1 ? new(108 + frame, -421, 304) : new(-242 + frame, 635, -329);
    }

    private static int? Age(Ff7BattlePrimaryState state)
    {
        Ff7BattlePrimaryGravityParticle? orb = state.Slots.OfType<Ff7BattlePrimaryGravityParticle>().FirstOrDefault(particle => particle.Layer == Ff7BattleGravityLayer.Orb);
        return orb is null ? state.Slots.OfType<Ff7BattlePrimaryGravityController>().FirstOrDefault()?.Age - 1 : orb.Age + (orb.Third ? 11 : 7);
    }

    private static void CheckFrame(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (state.ImpactTargets != 0)
        {
            Ff7BattlePrimaryGravityDraw orb = state.Draws.OfType<Ff7BattlePrimaryGravityDraw>().Single(draw => draw.Layer == Ff7BattleGravityLayer.Orb);
            Check(orb.Frame == (orb.Third ? 7 : 0), "Gravity contact changed relative to its orb.");
        }
    }

    private static void PrepareHit(Ff7BattleSnapshot initial, Ff7BattleCommand command, ushort argument, ushort targets)
    {
        int index = Array.FindIndex(initial.Actors, actor => (targets & 1 << actor.Actor.Slot) != 0);
        Ff7BattleActorState target = initial.Actors[index];
        initial.Actors[index] = target with { Actor = target.Actor with { HitPoints = 4000, MaxHitPoints = 10000, Statuses = Ff7NativeBattleStatuses.Paralysis } };
    }

    private static void CheckHalf(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        CheckDamage(battle, targets, 2000);
    }

    private static void CheckThreeQuarters(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        CheckDamage(battle, targets, 3000);
    }

    private static void CheckDamage(Ff7BattleSession battle, ushort targets, int expected)
    {
        Ff7BattleAiActor target = battle.Actors.Single(actor => (targets & 1 << actor.Actor.Slot) != 0).Actor;
        Check(battle.LastHit is { Damage.Missed: false } hit && hit.Damage.Damage == expected && target.HitPoints == 4000 - expected, $"Gravity must remove {expected} HP once, remaining {target.HitPoints}.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
