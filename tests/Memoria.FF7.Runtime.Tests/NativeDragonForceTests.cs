using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeDragonForceTests
{
    public static void Run()
    {
        VerifyTimeline();
        NativeSharedEffectTests.CheckInstalled(0x06, null, 304, 55, Age, CheckFrame, finish: CheckDefense);
    }

    private static void VerifyTimeline()
    {
        int samples = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => throw new InvalidOperationException())
        {
            JointPoint = (target, joint) =>
            {
                Check(target == 4 && joint == 0, "Dragon Force sampled a different actor or joint.");
                samples++;
                return new(425, -825, -721);
            }
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleDragonForce(new(), 0x50, owner: 7);
        int[] counts = new int[3];
        for (int tick = 0; tick <= 61; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(7) == (tick < 61) && state.ImpactTargets == (tick == 55 ? 0x10 : 0), $"Dragon Force changed its release or contact mask at pass {tick}.");
            Ff7BattlePrimaryDragonForceDraw[] draws = state.Draws.Cast<Ff7BattlePrimaryDragonForceDraw>().ToArray();
            foreach (Ff7BattlePrimaryDragonForceDraw draw in draws)
            {
                counts[(int)draw.Part]++;
                Check(draw.Center == new Ff7BattleBraverPoint(425, -825, -721) && draw.Owner == 7, "Dragon Force lost the initial anchor or owner.");
                if (draw.Part != Ff7BattleDragonForcePart.Light)
                {
                    int start = (draw.Part == Ff7BattleDragonForcePart.Inward ? 1 : 18) + draw.Index * 4;
                    Check(tick - start is >= 0 and <= 12, "Dragon Force changed its mesh order.");
                }
            }
            if (tick == 6)
            {
                Check(draws is [{ Slot: 3, Scale: 2454 }, { Slot: 4, Scale: 2391, Weight: 159 }, { Slot: 5, Scale: 3755, Weight: 31 }], "Dragon Force changed its first overlapping draws.");
                Check(draws[0].Basis.Right == new Ff7BattleBraverPoint(2347, 712, 0) && draws[1].Basis.Right == new Ff7BattleBraverPoint(-1423, 0, 1919), "Dragon Force lost the different light and mesh rotations.");
            }
            if (tick == 13)
            {
                Check(draws.Length == 5 && draws[0].Scale == 4915 && draws[1].Scale == 4 && draws[^1].Index == 3, "Dragon Force lost a division remainder or the last inward launch.");
            }
            if (tick == 18)
            {
                Check(draws[1] is { Part: Ff7BattleDragonForcePart.Outward, Slot: 4, Index: 0, Scale: 0 }, "Dragon Force did not reuse the first expired slot.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 24)
            {
                Check(draws[1] is { Weight: 191, Scale: 2046 } && draws[1].Basis.Right == new Ff7BattleBraverPoint(-593, 0, 1957), "Dragon Force changed the expanding turn after restoration.");
            }
            if (tick == 52)
            {
                Check(draws.Single() is { Part: Ff7BattleDragonForcePart.Light, Scale: 7 }, "Dragon Force lost the final light.");
            }
        }
        Check(samples == 1 && counts.SequenceEqual([53, 52, 52]), "Dragon Force resampled its joint or lost one of its layers.");
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryDragonForceController>().SingleOrDefault()?.Age - 1;

    private static void CheckFrame(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (age == 30)
        {
            Check(state.Draws.OfType<Ff7BattlePrimaryDragonForceDraw>().Count(draw => draw.Part == Ff7BattleDragonForcePart.Outward) == 4, "Dragon Force did not reach all four outward meshes.");
        }
    }

    private static void CheckDefense(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        Ff7BattleActorState previous = initial.Actors.Single(value => (targets & 1 << value.Actor.Slot) != 0);
        Ff7BattleActorState current = battle.Actors.Single(value => value.Actor.Slot == previous.Actor.Slot);
        Check(current.DefensiveModifier == previous.DefensiveModifier + 50 && current.AttackModifier == previous.AttackModifier && current.MagicModifier == previous.MagicModifier, "Dragon Force did not raise only the selected target's defense.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
