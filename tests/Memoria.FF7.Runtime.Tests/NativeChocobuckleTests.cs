using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeChocobuckleTests
{
    public static void Run()
    {
        Flight(0x10, 2000, 62);
        Flight(0x10, 8400, 102);
        Flight(1, 0, 62);
        NativeSharedEffectTests.CheckInstalled(0x12, null, null, 5, state => state.Slots.OfType<Ff7BattlePrimaryChocobuckleController>().SingleOrDefault()?.ReboundAge, CheckInstalled, finish: CheckResult);
    }

    private static void CheckInstalled(Ff7BattleSession battle, Ff7BattlePrimaryState state, int reboundAge)
    {
        if (reboundAge == 5)
        {
            Check(state.Draws.OfType<Ff7BattlePrimaryChocobuckleDraw>().Count(draw => draw.Kind == Ff7ChocobucklePart.Spark) == 24, "Chocobuckle lost its impact particles.");
        }
    }

    private static void CheckResult(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        Ff7BattleHit hit = battle.LastHit ?? throw new InvalidOperationException("Chocobuckle did not resolve.");
        Ff7BattleAiActor actor = battle.Actors.Single(value => value.Actor.Slot == hit.Target).Actor;
        uint before = initial.Actors.Single(value => value.Actor.Slot == hit.Target).Actor.HitPoints;
        Check(targets == 1 << hit.Target && before - actor.HitPoints == hit.Damage.Damage, "Chocobuckle changed the recipient or repeated damage.");
    }

    private static void Flight(ushort targets, int targetX, int impact)
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        int sourceSamples = 0;
        System.Numerics.Vector3 SourceJoint()
        {
            sourceSamples++;
            return new(200, -700, 300);
        }
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), slot => slot == 0 ? new(0, 512, 0) : throw new InvalidOperationException(), _ => 999, random.NextCrt,
            JointPoint: (slot, joint) => (slot, joint) switch
            {
                (0, 0) => new(100, -800, 300),
                (0, 10) => SourceJoint(),
                (4, 10) => new(targetX, -400, -2000),
                _ => throw new InvalidOperationException()
            });
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleChocobuckle(new(), 0, targets, 8);
        int smoke = 0;
        int sparks = 0;
        bool distant = targetX == 8400;
        for (int tick = 0; tick <= impact + 18; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(8) == (tick < impact + 18), "Chocobuckle lost release timing.");
            Check(state.ImpactTargets == (tick == impact ? targets : 0), "Chocobuckle must contact the first recipient just after its final leap.");
            int sound = tick switch
            {
                0 => 417,
                17 => 415,
                33 or 43 or 53 or 63 when distant => 153,
                _ when tick == impact - 29 => 425,
                _ => 0
            };
            Check(sound == 0 ? state.PositionedSounds.Count == 0 : state.PositionedSounds.Single().Sound == sound, $"Chocobuckle changed sound timing at tick {tick}.");
            Ff7BattlePrimaryChocobuckleDraw[] draws = state.Draws.OfType<Ff7BattlePrimaryChocobuckleDraw>().ToArray();
            Ff7BattlePrimaryChocobuckleDraw? actor = draws.SingleOrDefault(draw => draw.Kind == Ff7ChocobucklePart.Actor);
            Check((actor is not null) == (tick >= 1 && tick != impact + 1 && tick <= impact + 16), "Chocobuckle lost its actor events.");
            if (actor is not null)
            {
                Check(actor.Frame == tick - 1 && actor.Yaw == 512 && actor.FadeOut == (tick >= impact + 2 ? tick - impact - 2 : -1), "Chocobuckle changed the exit fade or script frame.");
            }
            if (targets == 0x10 && !distant && tick == 33)
            {
                Check(actor is { Position: { X: 955, Y: -1800, Z: -750 } } && draws.First(draw => draw.Kind == Ff7ChocobucklePart.Smoke) is { Position.Y: -60, Scale: 5978 }, "Chocobuckle lost its jump or landing smoke.");
            }
            if (tick == impact)
            {
                bool matches = targets == 1
                    ? actor is { Position: { X: 979, Y: -2201, Z: 994 }, Pitch: -822, Roll: -312 }
                    : distant
                        ? actor is { Position: { X: 9372, Y: -1866, Z: -2268 }, Pitch: -1050, Roll: -336 }
                        : actor is { Position: { X: 2671, Y: -1901, Z: -2826 }, Pitch: 822, Roll: -312 };
                Check(matches, $"Chocobuckle changed impact rotation or position, {actor}.");
            }
            smoke += draws.Count(draw => draw.Kind == Ff7ChocobucklePart.Smoke);
            sparks += draws.Count(draw => draw.Kind == Ff7ChocobucklePart.Spark);
        }
        Check(sourceSamples == (targets == 1 ? 3 : 1), "Chocobuckle sampled the source joints at the wrong time.");
        Check(smoke == (distant ? 1320 : 264) && sparks == 504 && random.Capture().CrtSeed == (distant ? 0x8603B28D : 0x2A3832BB), "Chocobuckle changed its particle counts or CRT order.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
