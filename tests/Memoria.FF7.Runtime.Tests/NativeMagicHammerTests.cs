using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeMagicHammerTests
{
    public static void Run()
    {
        CheckCallbacks();
        NativeSharedEffectTests.CheckInstalled(2, null, null, 16, state => state.Slots.OfType<Ff7BattlePrimaryMagicHammerController>().FirstOrDefault()?.Age - 1, CheckInstalled, step: 5, finish: CheckResult, prepare: SetMp, restoresMp: true);
    }

    private static void SetMp(Ff7BattleSnapshot initial)
    {
        for (int i = 0; i < initial.Actors.Length; i++)
        {
            Ff7BattleActorState state = initial.Actors[i];
            initial.Actors[i] = state with { Actor = state.Actor with { MagicPoints = 200, MaxMagicPoints = 999 } };
        }
    }

    private static void CheckInstalled(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (age == 16)
        {
            Check(state.Draws.OfType<Ff7BattlePrimaryMagicHammerDraw>().Count(draw => draw.Basis is null) == 27, "Magic Hammer did not show the first three bursts on contact.");
        }
    }

    private static void CheckResult(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        Ff7BattleAiActor source = battle.Actors[0].Actor;
        Ff7BattleAiActor target = battle.Actors.Single(value => value.Actor.Slot == 4).Actor;
        Check(targets == 0x10 && source.MagicPoints == 297 && target.MagicPoints == 100, $"Magic Hammer changed its MP transfer, caster {source.MagicPoints}, recipient {target.MagicPoints}.");
    }

    private static void CheckCallbacks()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => new(0, 512, 0), _ => 999, random.NextCrt,
            JointPoint: (slot, joint) => slot == 4 && joint == 10 ? new(100, -800, 300) : throw new InvalidOperationException()) { BaseCollisionRadius = _ => 510 };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleMagicHammer(new(), 0x10, 8);
        int sparks = 0;
        for (int tick = 0; tick <= 27; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(8) == (tick < 27) && state.ImpactTargets == (tick == 16 ? 0x10 : 0), $"Magic Hammer changed contact or retirement at {tick}.");
            Check(state.PositionedSounds.Count == (tick == 0 ? 1 : 0), "Magic Hammer changed entry sound timing.");
            if (tick == 0)
            {
                Check(state.PositionedSounds.Single() is { Sound: 164, Point: { X: 100, Y: -800, Z: 300 } }, "Magic Hammer did not sample the impact point for sound.");
            }
            if (tick == 27)
            {
                Check(state.Draws.Count == 0, "Magic Hammer emitted a model during release.");
                continue;
            }

            Ff7BattlePrimaryMagicHammerDraw hammer = (Ff7BattlePrimaryMagicHammerDraw)state.Draws.First();
            Check(hammer.Owner == 8 && hammer.Position == new Ff7BattleBraverPoint(-550, -1465, -350) && hammer.Scale == Math.Min(tick, 8) * 544, "Magic Hammer lost the original pivot or scale.");
            if (tick == 11)
            {
                Check(hammer.Basis?.Right == new Ff7BattleBraverPoint(-2842, -1664, -2842), $"Magic Hammer changed its first swing step to {hammer.Basis?.Right}.");
            }
            if (tick == 14)
            {
                Check(hammer.Basis?.Right == new Ff7BattleBraverPoint(0, -4352, 0), "Magic Hammer did not complete its quarter turn.");
            }
            int count = 9 * Math.Clamp(Math.Min(tick - 13, 25 - tick), 0, 4);
            Check(state.Draws.Count == count + 1, $"Magic Hammer changed spark lifetime at {tick}.");
            foreach (Ff7BattlePrimaryMagicHammerDraw spark in state.Draws.Skip(1).Cast<Ff7BattlePrimaryMagicHammerDraw>())
            {
                Check(spark is { Owner: 8, Basis: null, Scale: 9338, Frame: >= 0 and < 8 }, "Magic Hammer lost its spark strip or scale.");
                if (sparks is 0 or 27 or 279)
                {
                    Ff7BattleBraverPoint expected = tick switch
                    {
                        14 => new(-449, -800, 169),
                        16 => new(-587, -800, 135),
                        _ => new(-452, -800, 1094)
                    };
                    Check(spark.Position == expected, $"Unexpected Magic Hammer spark at {tick}, {spark.Position}.");
                }
                sparks++;
            }
        }
        Check(sparks == 288 && random.Capture().CrtSeed == 0xA88F3851, "Magic Hammer changed the number of draws or the native random stream.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
