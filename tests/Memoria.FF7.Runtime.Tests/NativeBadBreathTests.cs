using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeBadBreathTests
{
    public static void Run()
    {
        VerifyCallbacks();
        NativeSharedEffectTests.CheckInstalled(0x0B, 0x3D, 162, 40, primary => primary.Slots.OfType<Ff7BattlePrimaryBadBreathController>().SingleOrDefault()?.Age - 1, VerifyInstalled, finish: VerifyStatuses);
    }

    private static void VerifyCallbacks()
    {
        const ushort mask = 0x232;
        int reads = 0;
        int bounds = 0;
        int[] first = [0, 0, 0, 0, 4095, 4479, 2015, 4479];
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => first[reads++ % first.Length])
        {
            TargetMaskCenter = targets =>
            {
                Check(targets == mask, "Bad Breath lost the selected root mask.");
                bounds++;
                return new(-100, 0, 500);
            }
        };
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleBadBreath(new(), mask, owner: 9);
        Check(primary.Slots[0] is Ff7BattlePrimaryResourceRelease && primary.Slots[1] is Ff7BattlePrimaryBadBreathInitializer && bounds == 0 && reads == 0, "Bad Breath must acquire the packet buffer before its initializer.");
        primary = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.Serialize(primary))!;
        int draws = 0;
        for (int tick = 0; tick <= 49; tick++)
        {
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            Check(primary.HasOwner(9) == (tick < 49) && !primary.HasOwner(0), $"Bad Breath released the wrong owner at {tick}.");
            Check(bounds == 1 && reads == 16 * Math.Clamp(tick - 1, 0, 31), $"Bad Breath sampled its center or presentation random stream incorrectly at {tick}.");
            Check(primary.ImpactTargets == (tick == 40 ? mask : 0), $"Bad Breath contacted at the wrong callback {tick}.");
            if (tick == 40)
            {
                Check(primary.TargetReactions.Select(reaction => reaction.Target).SequenceEqual([1, 4, 5, 9]), "Bad Breath must publish each masked contact in slot order.");
            }
            Ff7BattlePrimaryBadBreathDraw[] groups = primary.Draws.Cast<Ff7BattlePrimaryBadBreathDraw>().ToArray();
            int minimumFrame = Math.Max(0, tick - 32);
            int maximumFrame = Math.Min(11, tick - 2);
            Check(groups.Select(group => group.Frame).Order().SequenceEqual(Enumerable.Range(minimumFrame, Math.Max(0, maximumFrame - minimumFrame + 1))), $"Bad Breath drew the wrong sprite frames at {tick}.");
            foreach (Ff7BattlePrimaryBadBreathDraw group in groups)
            {
                Check(group.Owner == 9 && group.Sprites.Length == 4, "Each Bad Breath callback must own four sprites.");
                Check(group.Sprites[0] == new Ff7BattleBadBreathSprite(new(-2340, 0, -1740), 5097) && group.Sprites[1] == new Ff7BattleBadBreathSprite(new(2139, -2015, 2739), 15288), "Bad Breath changed fixed-point scale, coordinate bounds or CRT order.");
                draws += group.Sprites.Length;
            }
            if (tick == 14)
            {
                Check(groups[0] is { Slot: 3, Frame: 0 } && groups[1] is { Slot: 4, Frame: 11 }, "Bad Breath must reuse the first expired slot before the older groups.");
            }
            if (tick == 48)
            {
                Check(primary.OccupiedSlotCount == 1 && primary.Slots[0] is Ff7BattlePrimaryResourceRelease, "Bad Breath must retain the packet buffer through controller retirement.");
            }
        }
        Check(draws == 1488 && reads == 496 && !primary.HasCallbacks, "Bad Breath did not consume and drain the complete native sequence.");
    }

    private static void VerifyInstalled(Ff7BattleSession battle, Ff7BattlePrimaryState primary, int age)
    {
        if (age == 0)
        {
            Ff7BattlePrimaryBadBreathController controller = primary.Slots.OfType<Ff7BattlePrimaryBadBreathController>().Single();
            Check(controller.Center.Position == NativeSharedEffectTests.TargetCenter(battle, controller.Targets), "Bad Breath must freeze the center of the selected root bounds.");
        }
        if (age == 13)
        {
            Check(primary.Draws.OfType<Ff7BattlePrimaryBadBreathDraw>().Count() == 12, "Bad Breath must draw all twelve overlapping groups.");
        }
    }

    private static void VerifyStatuses(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort mask)
    {
        foreach (Ff7BattleActorState actor in battle.Actors.Where(actor => actor.Actor.Slot >= 4))
        {
            Ff7BattleActorState original = initial.Actors.Single(before => before.Actor.Slot == actor.Actor.Slot);
            uint actual = actor.Actor.Statuses & 0x18CC;
            uint expected = (mask & 1 << actor.Actor.Slot) == 0 ? original.Actor.Statuses & 0x18CC : 0x18CCu;
            Check(actual == expected, $"Unexpected Bad Breath statuses {actual:X} on actor {actor.Actor.Slot}, expected {expected:X}.");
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
