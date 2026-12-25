using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeAqualungTests
{
    public static void Run()
    {
        VerifyPrimaryPasses();
        NativeSharedEffectTests.CheckInstalled(0x0D, 0x31, 157, 40, primary => primary.Slots.OfType<Ff7BattlePrimaryAqualungController>().SingleOrDefault()?.Age - 1, VerifyInstalledFrame, finish: VerifyDamage);
    }

    private static void VerifyPrimaryPasses()
    {
        int samples = 0;
        int centers = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => (1777 * samples++ + 333) & 32767)
        {
            TargetMaskCenter = mask =>
            {
                Check(mask == 0xB0, "Aqualung must use the original physical mask.");
                centers++;
                return new(-351, 0, -543);
            }
        };
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleAqualung(new(), 0xB0, owner: 9);
        Check(primary.Slots[0] is Ff7BattlePrimaryAqualungInitializer && centers == 0 && samples == 0, "Aqualung must freeze the roots on the first pass.");
        ReadOnlySpan<int> secondScale = [0, 657, 1314, 1971, 2628, 3285, 3942, 3943, 3286, 2629, 1972, 1315, 658, 1];
        int packets = 0;
        for (int tick = 0; tick <= 48; tick++)
        {
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            Check(primary.HasOwner(9) == (tick < 48) && (tick == 48 || primary.Slots[1] is Ff7BattlePrimaryAqualungController), $"Aqualung controller lifetime changed on pass {tick}.");
            Check(centers == 1 && samples == Math.Clamp(tick - 1, 0, 31) * 8, $"Aqualung changed its center or CRT consumption on pass {tick}.");
            Check(primary.StageRed == 0 && primary.StageGreen == 0 && primary.StageBlue == (tick == 48 ? 0 : 48), "Aqualung did not restore the stage color.");
            int opacity = tick < 8 ? tick * 384 : tick <= 40 ? 3072 : (48 - tick) * 384;
            Check(primary.StageTransparency == opacity, $"Incorrect stage transparency on pass {tick}.");
            Check(primary.ImpactTargets == (tick == 40 ? 0xB0 : 0), "Aqualung released the wrong target mask or tick.");
            if (tick == 40)
            {
                Check(primary.TargetReactions.Select(receipt => receipt.Target).SequenceEqual([4, 5, 7]), "Aqualung must publish one ordered reaction per selected slot.");
            }

            Ff7BattlePrimaryAqualungDraw[] draws = primary.Draws.Cast<Ff7BattlePrimaryAqualungDraw>().ToArray();
            packets += draws.Length;
            Check(draws.All(draw => draw.Owner == 9), "Aqualung children lost their owner.");
            if (tick is >= 2 and <= 15)
            {
                Check(draws[0] is { Slot: 2, Position: { X: -801, Y: -1583, Z: -2559 } } && draws[1] is { Slot: 2, Position: { X: 1187, Y: -1779, Z: -571 } } && draws[1].Scale == secondScale[tick - 2], $"Aqualung pair sampling or integer scale changed on pass {tick}.");
            }
            if (tick == 16)
            {
                Check(draws is [{ Slot: 2, Scale: 0, Position.X: 1615 }, .., { Slot: 15, Scale: 716 }] && draws.Length == 28, "Aqualung did not reuse the first expired pair in physical callback order.");
            }
            if (tick == 45)
            {
                Check(draws is [{ Slot: 4, Scale: 3 }, { Slot: 4, Scale: 4 }], "Aqualung must draw both final division remainders before release.");
            }
        }
        Check(!primary.HasCallbacks && packets == 868, "Aqualung must retire after all 62 bubbles have drawn 14 times.");
    }

    private static void VerifyInstalledFrame(Ff7BattleSession battle, Ff7BattlePrimaryState primary, int age)
    {
        if (age == 0)
        {
            Ff7BattlePrimaryAqualungController controller = primary.Slots.OfType<Ff7BattlePrimaryAqualungController>().Single();
            Check(controller.Center.Position == NativeSharedEffectTests.TargetCenter(battle, controller.Targets), "Aqualung must use the selected actors' root bounds.");
        }
        if (age == 15)
        {
            Ff7BattlePrimaryAqualungDraw[] draws = primary.Draws.OfType<Ff7BattlePrimaryAqualungDraw>().ToArray();
            Check(draws.Length == 28 && draws.Any(draw => draw.Scale > 0) && primary.StageTransparency == 3072, "Aqualung did not draw all overlapping pairs on the selected battle route.");
        }
    }

    private static void VerifyDamage(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort mask)
    {
        foreach (Ff7BattleActorState previous in initial.Actors)
        {
            if ((mask & (1 << previous.Actor.Slot)) != 0)
            {
                Ff7BattleActorState current = battle.Actors.Single(actor => actor.Actor.Slot == previous.Actor.Slot);
                Check(current.Actor.HitPoints < previous.Actor.HitPoints, "Aqualung did not damage a selected enemy.");
            }
        }
        Check(battle.PrimaryEffects is { StageBlue: 0, StageTransparency: 0 }, "Aqualung left a stage tint after completion.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
