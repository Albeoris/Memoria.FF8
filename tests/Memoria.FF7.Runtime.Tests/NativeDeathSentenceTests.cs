using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeDeathSentenceTests
{
    public static void Run()
    {
        CheckCallbacks(false);
        CheckCallbacks(true);
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII Death Sentence and Roulette because MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        using (LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path))
        {
            Ff7BattleSummonModel model = Ff7BattleSummonModel.Load(archive, "5dethdat");
            Check(model.Sequence is { HiddenFrames: 1, FadeIn: true, LoopFrom: 0 } && model.Sequence.Clips.SequenceEqual([0]), "Death Sentence lost its entry commands.");
            Check(model.Model.BodyClips[0].FrameCount == 44 && model.Parts.Count(part => part is not null) == 2, "Death Sentence lost its original model or animation.");
        }
        NativeSharedEffectTests.CheckInstalled(0x14, null, null, 36, Age, CheckInstalled, finish: CheckSentence);
        NativeSharedEffectTests.CheckInstalled(0x15, null, null, 36, Age, CheckInstalled, finish: CheckRoulette, expectedTargets: 0x20);
    }

    private static int? Age(Ff7BattlePrimaryState state)
    {
        if (state.Slots.OfType<Ff7BattlePrimaryDeathSentenceController>().SingleOrDefault() is { } controller)
        {
            return controller.Age - 1;
        }
        return state.Slots.OfType<Ff7BattlePrimaryRoulette>().Any() ? -1 : null;
    }

    private static void CheckInstalled(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (age == 17)
        {
            Check(state.PositionedSounds.Single().Sound == 420 && state.Draws.OfType<Ff7BattlePrimaryDeathSentenceDraw>().Any(draw => draw.PointerSlot < 0), "Death Sentence lost the actor sound.");
        }
    }

    private static void CheckSentence(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        Ff7BattleHit hit = battle.LastHit ?? throw new InvalidOperationException("Death Sentence did not resolve.");
        Ff7BattleAiActor actor = battle.Actors.Single(value => value.Actor.Slot == hit.Target).Actor;
        Check(targets == 1 << hit.Target && ((actor.Statuses & Ff7NativeBattleStatuses.DeathSentence) == 0) == hit.Damage.Missed, "Death Sentence status differed from the resolved result.");
    }

    private static void CheckRoulette(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        Ff7BattleHit hit = battle.LastHit ?? throw new InvalidOperationException("Roulette did not resolve.");
        Ff7BattleAiActor actor = battle.Actors.Single(value => value.Actor.Slot == hit.Target).Actor;
        Check(targets == 1 << hit.Target && (actor.HitPoints == 0) != hit.Damage.Missed, "Roulette struck a different actor or ignored a miss.");
    }

    private static void CheckCallbacks(bool roulette)
    {
        int tick = 0;
        int calls = 0;
        int Next()
        {
            calls++;
            return 41;
        }
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), slot => slot == 4 ? new(0, 512, 0) : throw new InvalidOperationException(), _ => 999, Next,
            JointPoint: (slot, joint) => joint switch
            {
                0 when roulette => new(100 + slot, -800, 300 + tick),
                10 when slot == 4 && tick == 0 => new(104, -1000, 300),
                _ => throw new InvalidOperationException()
            });
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleDeathSentence(new(), 0x10, roulette, 0x51, 5);
        int actorStart = roulette ? 90 : 0;
        int steps = 0;
        int[] delays = [41, 43, 46, 49, 53, 57, 63, 69, 75, 81];
        int[] order = [0, 4, 6];
        for (; tick <= actorStart + 50; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            int age = tick - actorStart;
            Check(state.HasOwner(5) == (age < 50) && state.Draws.All(draw => draw.Owner == 5), "Death Sentence changed ownership or release.");
            Check(state.ImpactTargets == (age == 36 ? 0x10 : 0), "Death Sentence lost its recipient or timing.");
            bool moved = roulette && (tick <= 39 || delays.Contains(tick));
            if (moved)
            {
                steps++;
            }
            if (roulette && tick <= 125)
            {
                int slot = order[(steps - 1) % order.Length];
                Ff7BattlePrimaryDeathSentenceDraw pointer = state.Draws.OfType<Ff7BattlePrimaryDeathSentenceDraw>().Single(draw => draw.PointerSlot >= 0);
                Check(pointer.PointerSlot == slot && pointer.Position == new Ff7BattleBraverPoint((short)(100 + slot), -800, (short)(300 + tick)), "Roulette must project the live candidate joint.");
                if (moved)
                {
                    Check(state.PositionedSounds.Single() is { Sound: 483 } cue && cue.Point == pointer.Position, "Roulette lost a pointer sound.");
                }
            }
            else
            {
                Check(!state.Draws.OfType<Ff7BattlePrimaryDeathSentenceDraw>().Any(draw => draw.PointerSlot >= 0), "Roulette left a pointer after selection.");
            }
            if (!moved)
            {
                Check(age == 17 ? state.PositionedSounds.Single() is { Sound: 420, Point.Y: -1000 } : state.PositionedSounds.Count == 0, "Death Sentence lost its delayed sound.");
            }
            Ff7BattlePrimaryDeathSentenceDraw? model = state.Draws.OfType<Ff7BattlePrimaryDeathSentenceDraw>().SingleOrDefault(draw => draw.PointerSlot < 0);
            Check((model is not null) == (age is >= 2 and <= 32 or >= 34 and <= 48), "Death Sentence changed actor visibility.");
            if (model is not null)
            {
                Check(model.Position == new Ff7BattleBraverPoint(104, -1000, 300) && model.Yaw == 512 && model.ScriptAge == age - 2 && model.FadeOut == (age < 34 ? -1 : age - 34), "Death Sentence changed its frozen actor pose.");
            }
            if (roulette && tick is 46 or 83)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
        }
        Check(calls == (roulette ? 1 : 0) && steps == (roulette ? 50 : 0), "Roulette changed the CRT stream or step count.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
