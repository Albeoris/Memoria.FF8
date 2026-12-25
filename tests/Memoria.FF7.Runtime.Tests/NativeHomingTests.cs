using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeHomingTests
{
    public static void Run()
    {
        VerifyTimeline(true);
        VerifyTimeline(false);
        NativeSharedEffectTests.CheckInstalled(0x09, null, 98, 36, Age, CheckFrame, finish: CheckDamage, contactMask: ContactMask);
        NativeSharedEffectTests.CheckInstalled(0x0A, null, 130, 30, Age, CheckFrame, finish: CheckDamage, contactMask: ContactMask);
    }

    private static void VerifyTimeline(bool laser)
    {
        int random = 0;
        int explosions = 0;
        int sounds = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => ++random * 97 & 32767)
        {
            BaseCollisionRadius = _ => 313,
            JointPoint = (target, joint) => target == 0 ? new(-1040, -600, 1240) : new(425, -825, -721)
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleHoming(new(), 0, 0x50, laser, owner: 7);
        int impact = laser ? 36 : 30;
        int release = laser ? 42 : 43;
        for (int tick = 0; tick <= release; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(7) == (tick < release) && state.ImpactTargets == (tick == impact ? laser ? 0x10 : 0x50 : 0), $"Homing changed its impact or release on pass {tick}, laser {laser}.");
            foreach (Ff7BattlePrimaryPositionedSound sound in state.PositionedSounds)
            {
                Check(sound.Sound == 250 && sound.Channel == 2 && !sound.PlayCached, "Homing used the wrong blast channel.");
                sounds++;
            }
            if (tick == (laser ? 1 : 0))
            {
                Ff7BattlePrimaryHomingFlight flight = state.Slots.OfType<Ff7BattlePrimaryHomingFlight>().First();
                Ff7BattleHomingVector expected = laser ? new(-1128, -505, 1574) : new(-1130, -537, 1544);
                Check(flight.Trail[0] == expected, $"Unexpected first homing point {flight.Trail[0]} for laser {laser}.");
            }
            if (tick == (laser ? 9 : 12))
            {
                Ff7BattlePrimaryHomingFlight flight = state.Slots.OfType<Ff7BattlePrimaryHomingFlight>().First();
                Ff7BattleHomingVector expected = laser ? new(-238, -522, 1014) : new(109, -549, 1143);
                Check(flight.Trail[^1] == expected, $"Unexpected first guided point {flight.Trail[^1]} for laser {laser}, lateral {flight.Lateral}, width {flight.Width}.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            foreach (Ff7BattlePrimaryHomingDraw draw in state.Draws.Cast<Ff7BattlePrimaryHomingDraw>())
            {
                Check(draw.Owner == 7 && draw.Laser == laser, "Homing lost its original owner.");
                if (draw.Part == Ff7BattleHomingPart.Explosion && draw.Frame == 0 && explosions++ == 0)
                {
                    Ff7BattleHomingVector expected = laser ? new(679, -827, -173) : new(813, -923, -702);
                    Check(tick == (laser ? 13 : 16) && draw.Position == expected && draw.Scale == (laser ? 6594 : 6184), $"Unexpected first homing blast {draw.Position} for laser {laser} at {tick}.");
                }
            }
        }
        Check(random == (laser ? 120 : 136) && explosions == (laser ? 12 : 16) && sounds == 4, $"Homing lost an emission for laser {laser}, random {random}, blasts {explosions}, sounds {sounds}.");
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryHomingController>().SingleOrDefault()?.Age - 1;

    private static ushort ContactMask(Ff7BattlePrimaryState state)
    {
        Ff7BattlePrimaryHomingController? shot = state.Slots.OfType<Ff7BattlePrimaryHomingController>().SingleOrDefault();
        return shot is { ContactClock: 16 } ? shot.Targets : (ushort)0;
    }

    private static void CheckFrame(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (age == 8)
        {
            Ff7BattlePrimaryHomingController shot = state.Slots.OfType<Ff7BattlePrimaryHomingController>().Single();
            Check(state.Draws.OfType<Ff7BattlePrimaryHomingDraw>().Count(draw => draw.Part == Ff7BattleHomingPart.Trail) == 8, "Homing lost a trail.");
            Check(state.Draws.OfType<Ff7BattlePrimaryHomingDraw>().Any(draw => draw.Part == Ff7BattleHomingPart.Missile) != shot.Laser, "Homing changed its missile selection.");
        }
    }

    private static void CheckDamage(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        foreach (Ff7BattleActorState previous in initial.Actors)
        {
            if ((targets & 1 << previous.Actor.Slot) != 0)
            {
                Ff7BattleActorState current = battle.Actors.Single(actor => actor.Actor.Slot == previous.Actor.Slot);
                Check(current.Actor.HitPoints < previous.Actor.HitPoints, "Homing missed a selected enemy.");
            }
        }
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
