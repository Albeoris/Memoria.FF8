using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeRecoveryMagicTests
{
    private const uint Darkness = 0x04000000;
    private const uint Ailments = Darkness | Ff7NativeBattleStatuses.Sadness;

    public static void Run()
    {
        foreach (Ff7BattlePrimaryFamily family in new[] { Ff7BattlePrimaryFamily.Esuna, Ff7BattlePrimaryFamily.Resist, Ff7BattlePrimaryFamily.Remedy })
        {
            Particles(family, 0x10);
            Particles(family, 0x51);
            Particles(family, 0x251);
        }

        NativeSharedEffectTests.CheckMagic(0x05, 0x34, 139, 10, Age, CheckDraws, finish: CheckCure, setup: ApplyAilments);
        NativeSharedEffectTests.CheckMagic(0x06, 0x13, 128, 10, Age, CheckDraws, finish: CheckResist);
        NativeSharedEffectTests.CheckItem(0x0F, 139, 10, Age, CheckDraws, finish: CheckCure, setup: ApplyAilments, positioned: true);
    }

    private static void Particles(Ff7BattlePrimaryFamily family, ushort targets)
    {
        int calls = 0;
        int draws = 0;
        int count = BitOperations.PopCount(targets);
        int step = count > 3 ? 10 : 0;
        int burst = count == 1 ? 6 : 3;
        bool remedy = family == Ff7BattlePrimaryFamily.Remedy;
        bool resist = family == Ff7BattlePrimaryFamily.Resist;
        int baseScale = remedy ? 4096 : resist ? 256 : 2048;
        int secondScale = baseScale + (resist ? 133 : 389);
        int last = (count - 1) * step + (remedy ? 25 : 26);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleRecoveryMagic(new(), targets, family, owner: 7);
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 999, Random, JointPoint: (slot, joint) => joint == 0 ? new(slot * 25, -600, -200) : throw new InvalidOperationException());
        for (int tick = 0; tick <= last; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            ushort impact = 0;
            int starts = 0;
            int index = 0;
            for (int slot = 0; slot < 10; slot++)
            {
                if ((targets & 1 << slot) == 0)
                {
                    continue;
                }
                int age = tick - index++ * step;
                if (age == 10)
                {
                    impact |= (ushort)(1 << slot);
                }
                if (age == 0 && (remedy || step > 0))
                {
                    Ff7BattlePrimaryPositionedSound sound = state.PositionedSounds[starts++];
                    Check(sound.Sound == (resist ? 128 : 139) && sound.Point == new Ff7BattleBraverPoint((short)(slot * 25), 0, -200), "Recovery sound missed the grounded joint.");
                }
            }
            Check(state.PositionedSounds.Count == starts && state.ImpactTargets == impact && state.HasOwner(7) == (tick < last), $"{family} missed its target schedule at {tick}.");
            foreach (Ff7BattlePrimaryRecoveryDraw draw in state.Draws.Cast<Ff7BattlePrimaryRecoveryDraw>())
            {
                int brightness = remedy || draw.Frame <= 13 ? 255 : (17 - draw.Frame) * 64;
                Check(draw.Family == family && draw.Brightness == brightness && (draw.Scale == baseScale || draw.Scale == secondScale), "Recovery used incorrect material parameters.");
                draws++;
            }
            if (count == 1 && tick == 0)
            {
                Ff7BattlePrimaryRecoveryParticle[] particles = state.Slots.OfType<Ff7BattlePrimaryRecoveryParticle>().ToArray();
                Check(particles.Length == 6 && particles[^1].Rotation.Y == 3410, "Single-target recovery lost the six equal integer angle increments.");
                Check(particles[0].Scale == baseScale && particles[0].Position == new Ff7BattleBraverPoint(200, 0, -200) && particles[0].Speed == (resist ? 1300 : 1400), "Recovery particles did not move on the allocation pass.");
                Check(particles[1].Scale == secondScale && particles[1].Speed == (resist ? 1989 : 2142) && particles[1].Rotation.X == 49, "Recovery changed the order of the scale, speed and pitch draws.");
            }
            if (count == 1 && tick == 8)
            {
                Ff7BattlePrimaryRecoveryDraw first = (Ff7BattlePrimaryRecoveryDraw)state.Draws[0];
                Check(first.Frame == 8 && first.Position == (resist ? new Ff7BattleBraverPoint(438, -197, -143) : new Ff7BattleBraverPoint(445, -302, -109)), $"{family} particle motion diverged at {first.Position}.");
            }
        }
        Check(calls == count * 10 * (1 + 3 * burst) && draws == count * 10 * burst * 17, $"{family} consumed {calls} random values for {draws} draws.");

        int Random()
        {
            calls++;
            return calls switch
            {
                5 => 8581,
                6 => 853,
                7 => 199,
                _ => 0
            };
        }
    }

    private static int? Age(Ff7BattlePrimaryState state)
    {
        return state.Draws.OfType<Ff7BattlePrimaryRecoveryDraw>().Max(draw => (int?)draw.Frame);
    }

    private static void CheckDraws(Ff7BattleSession battle, Ff7BattlePrimaryState primary, int age)
    {
        if (age == 5)
        {
            Check(primary.Draws.OfType<Ff7BattlePrimaryRecoveryDraw>().Count() == 36, "Recovery did not issue six waves of six sprites.");
        }
    }

    private static void ApplyAilments(Ff7BattleSnapshot initial, Ff7BattleCommand command, ushort argument, ushort targets)
    {
        int index = Array.FindIndex(initial.Actors, actor => (targets & 1 << actor.Actor.Slot) != 0);
        Ff7BattleActorState previous = initial.Actors[index];
        initial.Actors[index] = previous with { Actor = previous.Actor with { Statuses = previous.Actor.Statuses | Ailments } };
    }

    private static void CheckCure(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        uint statuses = battle.Actors.Single(actor => (targets & 1 << actor.Actor.Slot) != 0).Actor.Statuses;
        bool eyeDrop = battle.Capture().Inventory.Any(item => item.ItemId == 0x34 && item.Quantity == 1);
        Check((statuses & Ailments) == (eyeDrop ? Ff7NativeBattleStatuses.Sadness : 0), $"Recovery applied the wrong status mask, remaining {statuses:X8}.");
    }

    private static void CheckResist(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        Check(battle.Actors.Where(actor => (targets & 1 << actor.Actor.Slot) != 0).All(actor => (actor.Actor.Statuses & Ff7NativeBattleStatuses.Resist) != 0), "Resist did not apply to the selected targets.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
