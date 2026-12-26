using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

internal static class NativeSouthernCrossTests
{
    public static void Run()
    {
        VerifyTimeline(1);
        VerifyTimeline(3);
        VerifyTimeline(1, northern: true);
        VerifyTimeline(3, northern: true);
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(root))
        {
            Ff7Installation installation = Ff7Installation.Discover(root);
            NativeSceneEffectTests.CheckInstalled(installation, 0x44, 291, 70, Age, [(852, 0x395), (972, 0x395), (974, 0x395), (975, 0x395)], sourcePan: true, checkResult: battle => battle.LastHit is { AttackId: 0x395 } && battle.Actors[0].Actor.HitPoints == 9999);
            NativeSceneEffectTests.CheckInstalled(installation, 0x1D, 291, 70, Age, [(608, 0x261)], sourcePan: true);
            NativeSceneEffectTests.CheckInstalled(installation, 0x1D, 291, 70, Age, [(640, 0x26D)], sourcePan: true, checkResult: battle => battle.LastHit is { AttackId: 0x26D, Damage.Missed: true } && battle.Actors[0].Actor is { HitPoints: 9999, Statuses: 0 });
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimarySouthernCrossController>().FirstOrDefault()?.Age - 1;

    private static void VerifyTimeline(ushort targets, bool northern = false)
    {
        int random = 0;
        int samples = 0;
        Vector3 Joint(int actor, int index)
        {
            samples++;
            return (actor, index) switch
            {
                (0, 0) => new(425, -825, -721),
                (1, 0) => new(-320, -960, -1350),
                _ => throw new InvalidOperationException()
            };
        }
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => ++random * 97 & 32767)
        {
            JointPoint = Joint
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleSouthernCross(new(), targets, new(355, 0, -580), owner: 7, northern: northern);
        Ff7BattleBillboardBank bank = northern ? Ff7BattleBillboardBank.NorthernCross : Ff7BattleBillboardBank.SouthernCross;
        int count = BitOperations.PopCount(targets);
        int stars = 0;
        int models = 0;
        int bursts = 0;
        for (int tick = 0; tick <= 98; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(7) == (tick < 79), $"Southern Cross changed owner lifetime on pass {tick}.");
            Check(state.ImpactTargets == (tick == 70 ? targets : 0), $"Southern Cross changed contact order on pass {tick}.");
            Check(tick == 70 ? state.PositionedSounds is [{ Sound: 250, Actor: -1, FallbackPan: 64 }] : state.PositionedSounds.Count == 0, "Southern Cross changed its contact sound.");
            if (tick is >= 19 and <= 78)
            {
                Check(state.StageTransparency == 4095, $"Southern Cross changed its fade on pass {tick}.");
            }
            Ff7BattlePrimarySouthernCrossDraw[] batch = state.Draws.Cast<Ff7BattlePrimarySouthernCrossDraw>().ToArray();
            Check(batch.All(draw => draw.Northern == northern), "Cross model bank changed.");
            stars += batch.Count(draw => draw.Resource == 4);
            models += batch.Count(draw => draw.Resource != 4);
            foreach (Ff7BattleTimedBillboard billboard in state.SecondaryCallbacks)
            {
                Check(billboard.Bank == bank && billboard.IsValid && billboard.Age == 0, "Southern Cross issued an invalid secondary animation.");
                Check(billboard.Duration == (billboard.Resource == 5 ? 8 : billboard.Resource == 10 ? 16 : 12), "Southern Cross changed its secondary duration.");
                bursts++;
            }
            if (tick == 0)
            {
                Check(batch is [{ Position: { X: 383, Y: -4000, Z: -389 }, Scale: 4096 }, { Position: { X: 522, Y: -4000, Z: -231 } }], "Southern Cross changed its first stars.");
            }
            if (tick == 21)
            {
                Check(state.SecondaryCallbacks[0] is Ff7BattleTimedBillboard { Resource: 5, Position: { X: 431, Y: -722, Z: -521 } }, "Southern Cross changed the first hitmark.");
            }
            if (tick == 70 && count == 1)
            {
                Check(northern ? state.SecondaryCallbacks is [Ff7BattleTimedBillboard { Resource: 10 }, Ff7BattleTimedBillboard { Resource: 6, Position: { X: 418, Y: -735, Z: -534 } }] : state.SecondaryCallbacks.Count == 0, "Cross contact changed its burst pair.");
            }
            if (tick == 36)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 45)
            {
                Ff7BattlePrimarySouthernCrossDraw[] layers = batch.Where(draw => draw.Resource is 1 or 2).ToArray();
                Check(layers is [{ Resource: 2, Position: { X: 2886, Y: -143, Z: 592 } }, { Resource: 1 }] && layers[0].Basis == layers[1].Basis, "Southern Cross changed its last falling point or dome order.");
            }
            if (tick == (northern ? 68 : 69) && count == 1)
            {
                Check(state.SecondaryCallbacks is [Ff7BattleTimedBillboard { Resource: 10 }, Ff7BattleTimedBillboard { Resource: 7, Position: { X: 339, Y: -814, Z: -613 } }], "Southern Cross changed its restored burst pair.");
            }
        }
        int expectedBursts = (northern ? 45 : 43) * count;
        Check(random == 141 + (northern ? 138 : 131) * count && samples == expectedBursts && bursts == expectedBursts && stars == 1800 && models == 490, $"Southern Cross consumed {random} draws, sampled {samples} joints and submitted {stars} stars, {models} models and {bursts} bursts.");
        Check(state.StageTransparency == 0 && !state.HasCallbacks, "Southern Cross did not release its stage fade.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
