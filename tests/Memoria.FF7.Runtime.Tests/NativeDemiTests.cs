using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeDemiTests
{
    public static void Run()
    {
        Flight();
        NativeSharedEffectTests.CheckMagic(0x2A, 0x38, 80, 7, Age, CheckInstalled, step: 8, finish: CheckDamage, setup: PrepareHit, contactSound: 30, perTargetSound: true);
        NativeSharedEffectTests.CheckMagic(0x2A, (ushort?)null, 80, 7, Age, CheckInstalled, step: 8, finish: CheckMiss, contactSound: 30, perTargetSound: true);
    }

    private static void Flight()
    {
        int tick = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 999, () => throw new InvalidOperationException(), JointPoint: Joint)
        {
            ActorRoot = Root
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleDemi(new(), 1, 0x50, owner: 6);
        int sprites = 0;
        for (; tick <= 50; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            int impact = tick == 7 ? 0x10 : tick == 15 ? 0x40 : 0;
            Check(state.ImpactTargets == impact && state.HasOwner(6) == (tick < 50), $"Demi changed contact or retirement at tick {tick}.");
            if (tick is 0 or 7 or 8 or 15)
            {
                int slot = tick == 7 ? 4 : tick == 15 ? 6 : 1;
                Ff7BattlePrimaryPositionedSound sound = state.PositionedSounds.Single();
                Check(sound.Sound == (impact == 0 ? 80 : 30) && sound.Point?.Position == Root(slot), "Demi did not project the live actor root.");
            }
            else
            {
                Check(state.PositionedSounds.Count == 0, "Demi emitted an extra sound.");
            }
            Ff7BattlePrimaryDemiDraw[] draws = state.Draws.Cast<Ff7BattlePrimaryDemiDraw>().ToArray();
            sprites += draws.Length;
            if (tick == 0)
            {
                Check(draws.Select(draw => draw.Frame).SequenceEqual([2, 1, 0]), "Demi must start three staggered trail frames on its first pass.");
                Check(draws[0].Position == new Ff7BattleBraverPoint(100, -400, 200) && draws[2].Position == new Ff7BattleBraverPoint(72, -314, 156), "Demi lost the signed integer substeps.");
            }
            if (tick == 1)
            {
                Check(draws.Select(draw => draw.Frame).Order().SequenceEqual([0, 1, 2, 3, 4]), "Demi did not advance each stationary trail sprite by three frames.");
            }
            if (tick == 7)
            {
                Check(draws[^2].Layer == Ff7BattleDemiLayer.Lightning && draws[^1].Layer == Ff7BattleDemiLayer.Orb, "Demi must issue lightning before the orb.");
                Check(draws[^1].Position == new Ff7BattleBraverPoint(-236, 632, -328), "Demi lost the native integer remainder at contact.");
            }
            if (tick is >= 7 and <= 42)
            {
                Ff7BattlePrimaryDemiDraw firstOrb = draws.Single(draw => draw.Layer == Ff7BattleDemiLayer.Orb && draw.Position.X == -236);
                Ff7BattlePrimaryDemiDraw firstLightning = draws.Single(draw => draw.Layer == Ff7BattleDemiLayer.Lightning && draw.Position.X == -236);
                int age = tick - 7;
                Check(firstOrb.Frame == 1 && firstLightning.Frame == age % 12 && firstLightning.Scale == 4096, "Demi changed its impact animation.");
                if (age is 0 or 1 or 18 or 19 or 35)
                {
                    int scale = age switch
                    {
                        0 => 512,
                        1 => 1232,
                        35 => 1912,
                        _ => 7352
                    };
                    Check(firstOrb.Scale == scale, $"Incorrect Demi orb scale at age {age}.");
                }
            }
        }
        Check(sprites == 224, "Demi must emit forty trail sprites and seventy-two impact sprites per target.");

        Vector3 Root(int slot) => new(slot * 100 + tick, -20, 400 - tick);

        Vector3 Joint(int slot, int selector)
        {
            Check(selector == 0, "Demi sampled the wrong joint.");
            return (tick, slot) switch
            {
                (0, 1) => new(100, -400, 200),
                (0, 4) => new(-239, 651, -332),
                (8, 1) => new(200, -400, 200),
                (8, 6) => new(440, -400, 200),
                _ => throw new InvalidOperationException("Demi resampled a frozen joint.")
            };
        }
    }

    private static int? Age(Ff7BattlePrimaryState state)
    {
        int? orb = state.Slots.OfType<Ff7BattlePrimaryDemiParticle>().Where(particle => particle.Layer == Ff7BattleDemiLayer.Orb).Max(particle => (int?)particle.Age);
        return orb + 6 ?? state.Slots.OfType<Ff7BattlePrimaryDemiController>().SingleOrDefault()?.Age - 1;
    }

    private static void CheckInstalled(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (age == 0)
        {
            Check(state.Draws.OfType<Ff7BattlePrimaryDemiDraw>().Count(draw => draw.Layer == Ff7BattleDemiLayer.Trail) == 3, "Demi did not launch its three trail sprites.");
        }
        if (state.ImpactTargets != 0)
        {
            Check(state.Draws.OfType<Ff7BattlePrimaryDemiDraw>().Any(draw => draw.Layer == Ff7BattleDemiLayer.Orb && draw.Scale == 512), "Demi missed its impact orb.");
        }
    }

    private static void PrepareHit(Ff7BattleSnapshot initial, Ff7BattleCommand command, ushort argument, ushort targets)
    {
        int index = Array.FindIndex(initial.Actors, actor => (targets & 1 << actor.Actor.Slot) != 0);
        Ff7BattleActorState target = initial.Actors[index];
        initial.Actors[index] = target with { Actor = target.Actor with { HitPoints = 4000, MaxHitPoints = 10000, Statuses = Ff7NativeBattleStatuses.Paralysis } };
    }

    private static void CheckDamage(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        Ff7BattleAiActor target = battle.Actors.Single(actor => (targets & 1 << actor.Actor.Slot) != 0).Actor;
        Check(battle.LastHit is { Damage: { Missed: false, Damage: 1000 } } && target.HitPoints == 3000, $"Demi must remove one quarter of current HP once, remaining {target.HitPoints}.");
    }

    private static void CheckMiss(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        int index = Array.FindIndex(initial.Actors, actor => (targets & 1 << actor.Actor.Slot) != 0);
        Check(battle.LastHit is { Damage: { Missed: true, Damage: 0 } } && battle.Actors[index].Actor.HitPoints == initial.Actors[index].Actor.HitPoints, "A missed Demi must finish its animation without removing HP.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
