using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeDeathMagicTests
{
    public static void Run()
    {
        CheckCallbacks(false, 0x10);
        CheckCallbacks(false, 0);
        CheckCallbacks(true, 0);
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII Death because MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        using (LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path))
        {
            Ff7BattleSummonModel model = Ff7BattleSummonModel.Load(archive, "deathdat");
            Check(model.Sequence is { HiddenFrames: 1, FadeIn: true, LoopFrom: 0 } && model.Sequence.Clips.SequenceEqual([0]), "Death must enter with the temporary actor's fade.");
            Check(model.Model.BodyClips[0].FrameCount == 72 && model.Parts.Count(part => part is not null) == 14, "Death lost its original model or animation.");
        }
        NativeSharedEffectTests.CheckMagic(0x18, 0x18, null, 70, state => state.Slots.OfType<Ff7BattlePrimaryDeathMagicEmitter>().SingleOrDefault()?.Age - 1, CheckInstalled, finish: CheckResult, verifyPointSounds: true);
    }

    private static void CheckInstalled(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (age == 58)
        {
            Check(state.StageTransparency == 2048 && state.Draws.OfType<Ff7BattlePrimaryDeathMagicDraw>().Single(draw => draw.Brightness == 0).Frame == 26, "Death lost its actor or stage fade.");
        }
        if (age == 70)
        {
            Ff7BattlePrimaryDeathMagicController controller = state.Slots.OfType<Ff7BattlePrimaryDeathMagicController>().Single();
            bool hit = (controller.Targets & controller.HitMask) != 0;
            Check(state.PositionedSounds.Any(cue => cue.Sound == 424) == (controller.Group || hit), "Death lost its conditional sound.");
        }
    }

    private static void CheckResult(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        Check(battle.LastHit is { } hit && (targets & 1 << hit.Target) != 0, "Death missed its selected targets.");
        Ff7BattleHit last = battle.LastHit!;
        Ff7BattleAiActor actor = battle.Actors.Single(value => value.Actor.Slot == last.Target).Actor;
        Check(last.Damage.Missed ? actor.HitPoints == initial.Actors.Single(value => value.Actor.Slot == last.Target).Actor.HitPoints : actor.HitPoints == 0, "Death changed HP independently of the resolved hit.");
    }

    private static void CheckCallbacks(bool group, ushort hitMask)
    {
        ushort targets = group ? (ushort)0x50 : (ushort)0x10;
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), slot => !group && slot == 4 ? new(0, 512, 0) : throw new InvalidOperationException(), _ => 999, random.NextCrt,
            JointPoint: (slot, joint) => slot == (group ? 0 : 4) && joint == 10 ? new(100, -800, 300) : throw new InvalidOperationException())
        {
            BaseCollisionRadius = _ => 510,
            TargetMaskCenter = mask => mask == targets && group ? new(1800, 0, -4100) : throw new InvalidOperationException()
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleDeathMagic(new(), 0, targets, hitMask, 6);
        Ff7BattleBraverPoint origin = group ? new(444, -500, -593) : new(-418, -500, -218);
        int particles = 0;
        for (int tick = 0; tick <= 107; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(6) == (tick < 107) && state.Draws.All(draw => draw.Owner == 6), "Death changed ownership or release timing.");
            Check(state.ImpactTargets == (tick == 70 ? targets : 0), "Death must contact the entire mask at tick 70.");
            int sound = tick switch { 0 => 421, 31 => 420, 54 => 419, 70 when group || hitMask != 0 => 424, _ => 0 };
            if (sound == 0)
            {
                Check(state.PositionedSounds.Count == 0, "Death played a spurious sound.");
            }
            else
            {
                Ff7BattlePrimaryPositionedSound cue = state.PositionedSounds.Single();
                Check(cue.Sound == sound && cue.Channel == (tick == 0 ? 1 : 2) && cue.Point == origin, $"Unexpected Death sound {cue}.");
            }
            int stage = tick switch { < 10 => tick * 204, <= 95 => 2048, < 103 => (103 - tick) * 256, _ => 0 };
            Check(state.StageTransparency == stage, "Death changed the stage fade.");
            Ff7BattlePrimaryDeathMagicDraw[] draws = state.Draws.OfType<Ff7BattlePrimaryDeathMagicDraw>().ToArray();
            Ff7BattlePrimaryDeathMagicDraw? actor = draws.SingleOrDefault(draw => draw.Brightness == 0);
            Check((actor is not null) == (tick is >= 32 and <= 85 or >= 87 and <= 101), "Death changed the actor's entry or exit clock.");
            if (actor is not null)
            {
                Check(actor.Frame == tick - 32 && actor.Yaw == (group ? -240 : 2560) && actor.Position == origin && actor.FadeOut == (tick < 87 ? -1 : tick - 87), "Death changed the actor pose.");
            }
            particles += draws.Length - (actor is null ? 0 : 1);
            if (!group && tick is 1 or 6 or 54 or 106)
            {
                Ff7BattlePrimaryDeathMagicDraw sample = tick == 6 ? draws[^1] : draws.First(draw => draw.Brightness != 0);
                bool expected = tick switch
                {
                    1 => sample is { Position: { X: -845, Y: -3110, Z: -185 }, Scale: 2436 },
                    6 => sample is { Position: { X: -459, Y: -3050, Z: -235 }, Scale: 2148 },
                    54 => sample is { Position: { X: -292, Y: -500, Z: -604 }, Scale: 3915 },
                    _ => sample is { Position: { X: -263, Y: -500, Z: 248 }, Scale: 5091 }
                };
                Check(expected, $"Unexpected Death particle at tick {tick}, {sample}.");
            }
        }
        Check(particles == 5628 && random.Capture().CrtSeed == 0x8CB376E5, "Death changed its smoke count or random sequence.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
