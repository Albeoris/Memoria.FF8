using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeGreaterDemiTests
{
    public static void Run()
    {
        VerifyTimeline(false);
        VerifyTimeline(true);
        VerifyArea();
        NativeSharedEffectTests.CheckMagic(0x2B, 0x39, 80, 8, Age, CheckFrame, step: 8, finish: CheckHalf, setup: PrepareHit, contactSound: 75, perTargetSound: true);
        NativeSharedEffectTests.CheckMagic(0x2C, (ushort?)null, 80, 19, Age, CheckFrame, finish: CheckThreeQuarters, setup: PrepareHit, perTargetSound: true, verifyPointSounds: true);
        NativeSharedEffectTests.CheckAll(0x2C, 147, 69, AreaAge, CheckAreaFrame, finish: CheckAreaDamage);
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
        Check(state.StageTransparency == (third ? 1024 : 0), "Only area Demi3 schedules a return ramp.");

        static Vector3 Joint(int slot, int frame) => slot == 1 ? new(108 + frame, -421, 304) : new(-242 + frame, 635, -329);
    }

    private static void VerifyArea()
    {
        int random = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => ++random * 97 & 32767);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleAreaDemi(new(), 0x50, mask => mask == 0x50 ? new(355, 0, 5900) : throw new InvalidOperationException(), owner: 6);
        int[] totals = new int[7];
        for (int tick = 0; tick <= 86; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.ImpactTargets == (tick == 69 ? 0x50 : 0), $"Area Demi3 moved contact at {tick}.");
            Check(state.HasCallbacks == (tick < 86), $"Area Demi3 changed its retirement at {tick}.");
            foreach (Ff7BattlePrimaryAreaDemiDraw draw in state.Draws.Cast<Ff7BattlePrimaryAreaDemiDraw>())
            {
                totals[(int)draw.Layer]++;
                if (draw is { Layer: Ff7BattleAreaDemiLayer.Core, Frame: 16 })
                {
                    Check(draw.Position == new Ff7BattleBraverPoint(355, -1000, 5900), "Area Demi3 did not capture its lifted mask center.");
                    Ff7BattleSearchScopeBasis basis = draw.CameraBasis(355, -1000, 5900);
                    Check(basis.Right == new Ff7BattleBraverPoint(2087, 1368, 106) && basis.Up == new Ff7BattleBraverPoint(968, -2732, 16124) && basis.Forward == new Ff7BattleBraverPoint(1365, -2048, -427), $"Area Demi3 changed its camera basis {basis}.");
                }
            }
            if (tick == 54)
            {
                Check(random == 128, $"Area Demi3 consumed {random} draws by the shatter pass.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick is 4 or 53 or 54 or 55)
            {
                (Ff7BattleAreaDemiLayer layer, Ff7BattleBraverPoint expected) = tick switch
                {
                    4 => (Ff7BattleAreaDemiLayer.Inward, new Ff7BattleBraverPoint(3016, -851, 5084)),
                    53 => (Ff7BattleAreaDemiLayer.Ring, new Ff7BattleBraverPoint(-601, -1290, 5900)),
                    54 => (Ff7BattleAreaDemiLayer.Burst, new Ff7BattleBraverPoint(-885, -1401, 6145)),
                    _ => (Ff7BattleAreaDemiLayer.Burst, new Ff7BattleBraverPoint(-1191, -1500, 6205))
                };
                Ff7BattlePrimaryAreaDemiDraw sample = state.Draws.Cast<Ff7BattlePrimaryAreaDemiDraw>().First(draw => draw.Layer == layer);
                Check(sample.Position == expected, $"Area Demi3 moved its first {layer} to {sample.Position} at {tick}.");
            }
        }
        Check(state.StageTransparency == 0 && random == 134, "Area Demi3 did not restore its stage or CRT cursor.");
        Check(totals.SequenceEqual([300, 900, 540, 55, 65, 65, 64]), $"Area Demi3 changed layer counts {string.Join(',', totals)}.");
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(root))
        {
            Ff7BattleAreaDemiResources shapes = Ff7PcExecutableData.LoadBattleAreaDemi(Ff7Installation.Discover(root));
            Check(shapes.Sphere.Faces.Length == 48 && shapes.Sphere.Faces.Count(face => face.Quad) == 24 && shapes.Wave.Faces.Length == 48 && shapes.Wave.Faces.All(face => face.Quad), "Area Demi3 lost its original face banks.");
        }
    }

    private static int? AreaAge(Ff7BattlePrimaryState state)
    {
        return state.Slots.OfType<Ff7BattlePrimaryAreaDemiController>().FirstOrDefault(controller => controller.Phase == Ff7BattleAreaDemiPhase.Strike)?.Age - 1
            ?? state.Draws.OfType<Ff7BattlePrimaryAreaDemiDraw>().Where(draw => draw.Layer == Ff7BattleAreaDemiLayer.Wave).Max(draw => (int?)draw.Frame) + 54;
    }

    private static void CheckAreaFrame(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (state.ImpactTargets != 0)
        {
            Check(state.Draws.OfType<Ff7BattlePrimaryAreaDemiDraw>().Count(draw => draw.Layer == Ff7BattleAreaDemiLayer.Wave) == 4, "Area Demi3 missed its four waves at contact.");
        }
    }

    private static void CheckAreaDamage(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        foreach (Ff7BattleActorState actor in battle.Actors.Where(actor => (targets & 1 << actor.Actor.Slot) != 0))
        {
            Check(actor.Actor.HitPoints is 50000 or 200000, $"Unexpected area Demi3 HP {actor.Actor.HitPoints}.");
        }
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
