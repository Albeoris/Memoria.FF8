using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeThrownItemTests
{
    public static void Run()
    {
        CheckFlight();
        CheckMist(false);
        CheckMist(true);
        NativeSharedEffectTests.CheckItem(0x0C, 308, 15, Clock<Ff7BattlePrimaryItemMistDraw>(), (_, primary, age) => Check(primary.Draws.OfType<Ff7BattlePrimaryItemMistDraw>().All(draw => draw.Anchor is not null), $"Echo Screen lost its joint at {age}."), setup: (initial, _, _, _) =>
        {
            Ff7BattleActorState actor = initial.Actors[0];
            initial.Actors[0] = actor with { Actor = actor.Actor with { Statuses = actor.Actor.Statuses | Ff7NativeBattleStatuses.Silence } };
        }, positioned: true, finish: (battle, _, _) => Check((battle.Actors[0].Actor.Statuses & Ff7NativeBattleStatuses.Silence) == 0, "Echo Screen left Silence active."));
        NativeSharedEffectTests.CheckItem(0x10, 609, 40, Clock<Ff7BattlePrimaryItemMistDraw>(), (_, primary, _) =>
        {
            Check(primary.ImpactTargets == 0, "Smoke Bomb issued an attack contact.");
        }, fixedPan: 64, requiresContact: false);
        for (byte variety = 0; variety < 8; variety++)
        {
            NativeSharedEffectTests.CheckItem((ushort)(0x3E + variety), 204, 39, Clock<Ff7BattlePrimaryGreensDraw>(), (_, primary, age) =>
            {
                Ff7BattlePrimaryGreensDraw model = primary.Draws.OfType<Ff7BattlePrimaryGreensDraw>().Single();
                Check(model.Variety == variety && model.Translucent == (age >= 30), "Incorrect greens model or material.");
                Check(primary.SecondaryCallbacks.OfType<Ff7BattleGunDustCallback>().Count() == (age is 15 or 19 ? 5 : 0), "Incorrect dust burst.");
            }, positioned: true);
        }
    }

    private static Func<Ff7BattlePrimaryState, int?> Clock<T>() where T : Ff7BattlePrimaryDraw
    {
        int? first = null;
        return primary =>
        {
            if (!primary.Draws.Any(draw => draw is T))
            {
                return null;
            }
            first ??= primary.Tick;
            return primary.Tick - first;
        };
    }

    private static Ff7BattlePrimaryContext Context(Ff7BattleRng random)
    {
        return new((_, _, _) => default, _ => new(0, 1024, 0), _ => 126, random.NextCrt, JointPoint: (slot, _) => new(125 + slot * 250, -700, 900)) { ActorRoot = _ => default };
    }

    private static void CheckFlight()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = Context(random);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleGreens(new(), 0, 0x10, 7);
        for (int tick = 0; tick < 40; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.ImpactTargets == (tick == 39 ? 0x10 : 0), "Incorrect greens contact.");
            Ff7BattlePrimaryGreensDraw model = (Ff7BattlePrimaryGreensDraw)state.Draws.Single();
            if (tick == 15)
            {
                Check(model is (7, -385, -25, 60, false) && state.PositionedSounds.Single().Sound == 204, "Incorrect greens landing.");
                Check(state.SecondaryCallbacks[0] is Ff7BattleGunDustCallback((-379, 0, 159), 4096, 4096), "Incorrect greens dust position.");
            }
            if (tick == 19)
            {
                Check(model is (7, -417, -85, 4, false) && state.PositionedSounds.Count == 0, "Incorrect greens bounce.");
                Check(state.SecondaryCallbacks[4] is Ff7BattleGunDustCallback((-434, 0, 102), 4096, 4096), "Incorrect final greens dust position.");
            }
            if (tick >= 20)
            {
                Check(model is (7, -417, 0, 4, _) && model.Translucent == (tick >= 30), "Incorrect grounded greens position.");
            }
        }
        Check(!state.HasCallbacks && random.Capture().CrtSeed == 0xDF90722B, "Incorrect greens lifetime or random consumption.");
    }

    private static void CheckMist(bool smoke)
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = Context(random);
        Ff7BattlePrimaryState state = smoke ? Ff7BattlePrimaryEffects.ScheduleSmokeBomb(new()) : Ff7BattlePrimaryEffects.ScheduleEchoScreen(new(), 0x10);
        int draws = 0;
        for (int tick = 0; tick <= (smoke ? 40 : 25); tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.ImpactTargets == (!smoke && tick == 15 ? 0x10 : 0), "Incorrect item contact.");
            draws += state.Draws.Count;
            if (tick == 0)
            {
                Check(smoke ? state.Draws[0] is Ff7BattlePrimaryItemMistDraw(null, -119, -53, 4096, 0, 0) : state.Draws[0] is Ff7BattlePrimaryItemMistDraw((1125, -700, 900), -178, -179, 10430, 126, 0), "Incorrect initial mist particle.");
            }
        }
        Check(smoke ? state.Draws[^1] is Ff7BattlePrimaryItemMistDraw(null, 101, -107, 4096, 0, 11) : state.Draws[^1] is Ff7BattlePrimaryItemMistDraw((1125, -700, 900), 10, 94, 12043, 126, 11), "Incorrect last mist particle.");
        Check(!state.HasCallbacks && draws == (smoke ? 2520 : 1260) && random.Capture().CrtSeed == (smoke ? 0xB7653E35u : 0x3F0BC472u), "Incorrect mist lifetime or random consumption.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
