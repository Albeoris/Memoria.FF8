using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeTransformationTests
{
    public static void Run()
    {
        VerifyPasses(Ff7BattlePrimaryFamily.Toad, 0x90, 42, 2496, 832);
        VerifyPasses(Ff7BattlePrimaryFamily.Mini, 0x90, 37, 1248, 624);
        VerifyPasses(Ff7BattlePrimaryFamily.Toad, 0x3F0, 46, 7488, 2496);
        VerifyPasses(Ff7BattlePrimaryFamily.Mini, 0x3F0, 41, 3744, 1872);
        NativeSharedEffectTests.CheckMagic(0x0A, [0x0A, 0x32], 308, 12, Age, VerifyFrame, step: 1, setup: PrepareRemedy, finish: VerifyFrog);
        NativeSharedEffectTests.CheckMagic(0x09, [0x0B, 0x33], 308, 28, Age, VerifyFrame, step: 1, setup: PrepareRemedy, finish: VerifySmall, contactSound: 177);
    }

    private static void VerifyPasses(Ff7BattlePrimaryFamily family, ushort mask, int lastPass, int expectedSprites, int expectedSamples)
    {
        int samples = 0;
        int joints = 0;
        bool mini = family == Ff7BattlePrimaryFamily.Mini;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => (1777 * samples++ + 333) & 32767)
        {
            BaseCollisionRadius = slot => slot == 4 ? 313 : 1234,
            JointPoint = (slot, selector) =>
            {
                Check(selector == 0 && (mask & (1 << slot)) != 0, "Transformation must read joint selector zero on a selected actor.");
                joints++;
                return new(-344.75f + slot * 26, -555.25f - slot * 4, 555.75f + slot * 39);
            }
        };
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleTransformation(new(), mask, family, owner: 8);
        int sprites = 0;
        int remaining = mask;
        int nextImpact = mini ? 28 : 12;
        for (int tick = 0; tick <= lastPass; tick++)
        {
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            Check(primary.HasOwner(8) == (tick < lastPass), $"{family} resource release lifetime changed on pass {tick}.");
            Check(joints == Math.Min(tick + 1, BitOperations.PopCount(mask)), $"{family} target group must start one target on each consecutive pass.");
            if (tick == nextImpact && remaining != 0)
            {
                int target = BitOperations.TrailingZeroCount(remaining);
                Check(primary.ImpactTargets == (1 << target) && primary.TargetReactions.Single().Target == target, $"{family} missed target {target} on pass {tick}.");
                if (mini)
                {
                    Ff7BattlePrimaryTransformationController controller = primary.Slots.OfType<Ff7BattlePrimaryTransformationController>().Single(value => value.Target == target);
                    Check(primary.PositionedSounds.Single() is { Sound: 177 } sound && sound.Point == controller.Anchor, "Mini lost the original target joint at contact.");
                }
                remaining &= remaining - 1;
                nextImpact++;
            }
            else
            {
                Check(primary.ImpactTargets == 0 && primary.PositionedSounds.Count == 0, $"{family} issued an unexpected contact or sound.");
            }
            foreach (Ff7BattlePrimaryTransformationDraw draw in primary.Draws)
            {
                Check(draw.Family == family && draw.Owner == 8 && draw.Sprites.Length == (mini ? 3 : 4) && (uint)draw.Frame < (mini ? 8 : 12), $"{family} produced a malformed sprite group.");
                sprites += draw.Sprites.Length;
            }
            if (mask == 0x90 && tick == 2)
            {
                Ff7BattlePrimaryTransformationDraw first = (Ff7BattlePrimaryTransformationDraw)primary.Draws.Single();
                Ff7BattleTransformationSprite expected = mini ? new(259, -740, 468, 2367) : new(259, -461, 468, 2840);
                Check(first.Slot == 4 && first.Frame == 0 && first.Sprites[0] == expected, $"{family} initial sprite bounds or sample order changed.");
            }
            if (mask == 0x90 && tick == (mini ? 10 : 14))
            {
                Ff7BattlePrimaryTransformationDraw reused = (Ff7BattlePrimaryTransformationDraw)primary.Draws[0];
                Ff7BattleTransformationSprite expected = mini ? new(-569, -520, 714, 2737) : new(-91, -179, 1192, 6028);
                Check(reused.Slot == 4 && reused.Frame == 0 && reused.Sprites[0] == expected, $"{family} failed to reuse the oldest expired sprite slot.");
            }
        }
        Check(remaining == 0 && samples == expectedSamples && sprites == expectedSprites && !primary.HasCallbacks, $"{family} did not complete all target callbacks.");
    }

    private static int? Age(Ff7BattlePrimaryState primary)
    {
        return primary.Slots.OfType<Ff7BattlePrimaryTransformationController>().FirstOrDefault()?.Age - 1;
    }

    private static void VerifyFrame(Ff7BattleSession battle, Ff7BattlePrimaryState primary, int age)
    {
        if (age == 2)
        {
            Ff7BattlePrimaryTransformationDraw draw = primary.Draws.OfType<Ff7BattlePrimaryTransformationDraw>().Single();
            Check(draw.Frame == 0 && draw.Sprites.All(sprite => sprite.Scale > 0), "Transformation did not emit its first cloud on the selected battle route.");
        }
    }

    private static void PrepareRemedy(Ff7BattleSnapshot initial, Ff7BattleCommand command, ushort argument, ushort targets)
    {
        if (command != Ff7BattleCommand.Item || argument is not (0x0A or 0x0B))
        {
            return;
        }
        int slot = BitOperations.TrailingZeroCount(targets);
        int index = Array.FindIndex(initial.Actors, actor => actor.Actor.Slot == slot);
        Ff7BattleActorState previous = initial.Actors[index];
        uint status = argument == 0x0A ? Ff7NativeBattleStatuses.Frog : Ff7NativeBattleStatuses.Small;
        initial.Actors[index] = previous with { Actor = previous.Actor with { Statuses = previous.Actor.Statuses | status } };
        int model = Array.FindIndex(initial.ActorModels, actor => actor.Slot == slot);
        initial.ActorModels[model] = new(slot);
    }

    private static void VerifyFrog(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        Ff7BattleSnapshot result = battle.Capture();
        foreach (Ff7BattleActorState current in result.Actors.Where(actor => (targets & (1 << actor.Actor.Slot)) != 0))
        {
            int slot = current.Actor.Slot;
            bool frog = (current.Actor.Statuses & Ff7NativeBattleStatuses.Frog) != 0;
            Check(frog == ((initial.Actors.Single(actor => actor.Actor.Slot == slot).Actor.Statuses & Ff7NativeBattleStatuses.Frog) == 0), $"Toad did not change Frog on slot {slot}.");
            Check(result.ActorModels.Single(model => model.Slot == slot).PresentedFrog == frog, "Toad left the body inconsistent with its status.");
        }
    }

    private static void VerifySmall(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        foreach (Ff7BattleActorState current in battle.Actors.Where(actor => (targets & (1 << actor.Actor.Slot)) != 0))
        {
            int slot = current.Actor.Slot;
            bool small = (current.Actor.Statuses & Ff7NativeBattleStatuses.Small) != 0;
            Check(small == ((initial.Actors.Single(actor => actor.Actor.Slot == slot).Actor.Statuses & Ff7NativeBattleStatuses.Small) == 0), $"Mini did not change Small on slot {slot}.");
            Check(battle.GetActorScale(slot) == (small ? 2048 : 4096), "Mini left the actor scale inconsistent with its status.");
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
