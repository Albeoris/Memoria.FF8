using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeConfusionTests
{
    public static void Run()
    {
        CheckCallbacks(false);
        CheckCallbacks(true);
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII Confu because MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        using (LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path))
        {
            Ff7BattleSummonModel model = Ff7BattleSummonModel.Load(archive, "confdat");
            Check(model.Sequence is { HiddenFrames: 1, FadeIn: true, LoopFrom: 0 } && model.Sequence.Clips.SequenceEqual([0]), "Confu must wait while hidden and loop its first clip.");
            Check(model.Model.BodyClips[0].FrameCount == 4 && model.Parts.Count(part => part is not null) == 3 && model.Frame(0, 4) == model.Frame(0, 0), "Confu lost its animated parts or four-frame loop.");
        }
        NativeSharedEffectTests.CheckMagic(0x0C, 0x1D, null, 54, state => state.Slots.OfType<Ff7BattlePrimaryConfusionController>().SingleOrDefault()?.Age - 1, CheckInstalled, finish: CheckResult, verifyPointSounds: true);
    }

    private static void CheckInstalled(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (age is 1 or 17)
        {
            Check(state.PositionedSounds.Single().Sound == (age == 1 ? 415 : 414), "Confu lost a delayed sound.");
        }
        if (age == 26)
        {
            Ff7BattlePrimaryConfusionEmitter emitter = state.Slots.OfType<Ff7BattlePrimaryConfusionEmitter>().Single();
            Ff7BattlePrimaryConfusionDraw[] draws = state.Draws.OfType<Ff7BattlePrimaryConfusionDraw>().ToArray();
            Check(draws.Single(draw => draw.Basis is null).ScriptAge == 24 && draws.Count(draw => draw.Basis is not null) == (emitter.Group ? 72 : 8), "Confu lost its actor or particles.");
        }
    }

    private static void CheckResult(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        Check(targets == 0x10 ? battle.LastHit is { Target: 4, Damage.Missed: false } : targets == 0x30 && battle.LastHit is { Target: 5, Damage.Missed: true }, $"Unexpected final Confu hit {battle.LastHit}.");
        foreach (Ff7BattleActorState state in battle.Actors)
        {
            Ff7BattleAiActor actor = state.Actor;
            uint before = initial.Actors.Single(value => value.Actor.Slot == actor.Slot).Actor.Statuses;
            uint expected = actor.Slot == 4 ? Ff7NativeBattleStatuses.Confusion : 0;
            Check(((actor.Statuses ^ before) & Ff7NativeBattleStatuses.Confusion) == expected, $"Confu status differed for actor {actor.Slot} in mask {targets:X}.");
        }
    }

    private static void CheckCallbacks(bool group)
    {
        ushort targets = group ? (ushort)0x50 : (ushort)0x10;
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), slot => slot == 1 ? new(0, 512, 0) : throw new InvalidOperationException(), _ => 999, random.NextCrt,
            JointPoint: (slot, joint) => (!group && slot == 4, joint) switch
            {
                (true, 0) => new(100, -800, 300),
                (true, 10) => new(400, -52, -20),
                _ => throw new InvalidOperationException()
            })
        {
            TargetMaskCenter = mask => mask == targets && group ? new(100, 0, 300) : throw new InvalidOperationException()
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleConfusion(new(), 1, targets, 9);
        int particles = 0;
        int height = group ? -1568 : -500;
        for (int tick = 0; tick <= 61; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 61) && state.Draws.All(draw => draw.Owner == 9), "Confu changed ownership or release timing.");
            Check(state.ImpactTargets == (tick == 54 ? targets : 0), "Confu must contact its full target mask once.");
            if (tick is 1 or 17)
            {
                Ff7BattlePrimaryPositionedSound sound = state.PositionedSounds.Single();
                Check(sound.Sound == (tick == 1 ? 415 : 414) && sound.Point == new Ff7BattleBraverPoint(100, (short)(tick == 1 ? height - 672 : height), 300), "Confu lost a sound origin.");
            }
            else
            {
                Check(!state.PositionedSounds.Any(), "Confu repeated a delayed sound.");
            }
            Ff7BattlePrimaryConfusionDraw[] draws = state.Draws.OfType<Ff7BattlePrimaryConfusionDraw>().ToArray();
            Ff7BattlePrimaryConfusionDraw? model = draws.SingleOrDefault(draw => draw.Basis is null);
            Check((model is not null) == (tick is >= 2 and <= 42 or >= 44 and <= 58), "Confu lost the actor's entry or exit delay.");
            if (model is not null)
            {
                Check(model.Yaw == 2560 && model.ScriptAge == tick - 2 && model.FadeOut == (tick < 44 ? -1 : tick - 44), "Confu changed the actor's yaw or script clock.");
                if (tick is 2 or 16 or 41 or 42 or 44 or 58)
                {
                    int offset = tick switch { 2 => 42, 16 or 41 => 630, 42 => 588, 44 => 504, _ => -42 };
                    Check(model.Position.Y == height - 672 + offset, "Confu lost its model displacement.");
                }
            }
            particles += draws.Count(draw => draw.Basis is not null);
            Ff7BattlePrimaryConfusionDraw? first = draws.FirstOrDefault(draw => draw.Basis is not null);
            if (group)
            {
                if (tick == 17)
                {
                    Check(first is { Yaw: -1012, Basis.Right: { X: 49, Z: 2729 }, Brightness: 0 }, "Confu changed the first launch direction.");
                    Check(state.Slots.OfType<Ff7BattlePrimaryConfusionParticle>().First() is { Position: { X: -71, Y: -1858, Z: 302 }, StepY: -225, Acceleration: 61 }, "Confu changed its initial velocity.");
                }
                if (tick == 33)
                {
                    Check(first is { Position: { X: -2636, Y: -73, Z: 332 } } && state.Slots.OfType<Ff7BattlePrimaryConfusionParticle>().First() is { StepY: -266, Acceleration: 63, Spin: -41 }, "Confu changed the first bounce.");
                }
                if (tick == 46)
                {
                    Check(first is { Position: { X: -4859, Y: -456, Z: 358 }, Basis.Right: { X: -2074, Z: 1773 }, Brightness: 0 }, "Confu changed its last spinning frame.");
                }
            }
            else if (tick == 18)
            {
                Check(first is { Position: { X: 245, Y: -500, Z: 1410 }, Basis.Right: { X: 2706, Z: -354 }, Brightness: 26 }, "Confu changed the ring radius, direction or fade-in.");
            }
            else if (tick == 45)
            {
                Check(first is { Position: { X: -446, Y: -500, Z: -677 }, Brightness: 26 }, "Confu changed its last visible orbit.");
            }
        }
        Check(particles == (group ? 2160 : 240) && random.Capture().CrtSeed == (group ? 0x4B9978AE : 1), "Confu changed the number of draws or the native random stream.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
