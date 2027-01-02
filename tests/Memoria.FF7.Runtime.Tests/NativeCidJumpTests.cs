using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeCidJumpTests
{
    public static void Run()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 0, random.NextCrt, JointPoint: (slot, joint) => slot == 4 && joint == 0 ? new(100, -500, 300) : throw new InvalidOperationException("Boost Jump sampled an unexpected anchor."));
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleBoostJump(new(), 0, 0x10);
        for (int tick = 0; tick < 100; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 99), "Boost Jump changed its duration.");
            Check(state.Draws.Count == (tick is >= 58 and < 66 ? 16 : tick is >= 68 and < 74 ? 1 : 0), "Boost Jump changed its layer count.");
            if (tick == 59)
            {
                Check(state.Draws[0] is Ff7BattlePrimaryCidJumpSpriteDraw { Hyper: false, Hit: false, Frame: 1, Position: { X: 100, Y: -41, Z: 500 } }, "Boost Jump lost the first ray's velocity.");
                Check(state.Draws[4] is Ff7BattlePrimaryCidJumpSpriteDraw { Position: { X: 300, Z: 300 } }, "Boost Jump changed the fan orientation.");
            }
            if (tick == 68)
            {
                Check(state.Draws[0] is Ff7BattlePrimaryCidJumpSpriteDraw { Hit: true, Frame: 0, Position: { X: 100, Y: -500, Z: 300 } }, "Boost Jump lost the target's original height.");
            }
        }

        Check(random.Capture().CrtSeed == 0x81EB59D1, "Boost Jump changed the CRT stream.");
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")))
        {
            Console.WriteLine("SKIP installed FFVII Boost Jump. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        int last = -1;
        int draws = 0;
        InstalledBattleCatalogTests.CheckLimit(0x9C, battle =>
        {
            if (battle.PrimaryEffects is not { } primary || primary.Slots.OfType<Ff7BattlePrimaryBoostJumpController>().SingleOrDefault() is not { } controller)
            {
                return;
            }
            int age = controller.Age - 1;
            if (last == age)
            {
                return;
            }
            Check(age == last + 1 && controller.Source == 0 && controller.Target == 4, "Boost Jump changed source, target or order.");
            last = age;
            int sound = age switch { 32 => 48, 58 => 346, 68 => 321, _ => -1 };
            Check(sound == -1 ? primary.PositionedSounds.Count == 0 : primary.PositionedSounds is [{ Actor: 0 } cue] && cue.Sound == sound, "Boost Jump changed its source sound.");
            Check(age == 58 ? primary.Hitmarks is [{ Target: 4, Style: 33, Scale: 4096 }] : primary.Hitmarks.Count == 0, "Boost Jump changed its hitmark.");
            Check(primary.ImpactTargets == (age == 68 ? 0x10 : 0), "Boost Jump changed contact timing.");
            draws += primary.Draws.OfType<Ff7BattlePrimaryCidJumpSpriteDraw>().Count();
        });
        Check(last == 98 && draws == 134, $"Boost Jump did not complete through the installed animation. Age {last}, sprites {draws}.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
