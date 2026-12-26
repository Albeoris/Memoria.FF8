using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeCardSuitTests
{
    public static void Run()
    {
        CheckOutcome(0x30);
        CheckOutcome(0x31);
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(path))
        {
            Console.WriteLine("SKIP installed Club and Diamond. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(path);
        foreach (int slot in new[] { 4, 5 })
        {
            NativeSceneEffectTests.CheckInstalled(installation, 0x30, null, 104, Age, [(100, 0x155)], sourceSlot: slot, restoreWhen: battle => battle.PrimaryEffects is { } primary && Age(primary) == 98);
            NativeSceneEffectTests.CheckInstalled(installation, 0x31, null, 125, Age, [(100, 0x156)], sourceSlot: slot, restoreWhen: battle => battle.PrimaryEffects is { } primary && Age(primary) == 102);
        }
        NativeSceneEffectTests.CheckInstalled(installation, 0x30, null, 104, Age, [(101, 0x155)]);
        NativeSceneEffectTests.CheckInstalled(installation, 0x31, null, 125, Age, [(101, 0x156)]);
    }

    private static int? Age(Ff7BattlePrimaryState state)
    {
        if (state.Slots.OfType<Ff7BattlePrimaryCardOutcome>().SingleOrDefault() is { } outcome)
        {
            return outcome.Age - 1;
        }
        if (state.Slots.OfType<Ff7BattlePrimaryQuakeController>().SingleOrDefault() is { Club: true } quake)
        {
            return 89 + quake.Age;
        }
        return 89 + state.Slots.OfType<Ff7BattlePrimaryCardSuitController>().SingleOrDefault()?.Age;
    }

    private static void CheckOutcome(byte selector)
    {
        bool club = selector == 0x30;
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Vector3 Joint(int slot, int bone)
        {
            Check(slot == 0 && (bone == 0 || !club && bone == 10), "Card outcome changed target joints.");
            return bone == 0 ? new(500, -300, 7400) : new(0, -600, 0);
        }
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 999, random.NextCrt, JointPoint: Joint)
        {
            BaseCollisionRadius = _ => 480,
            TargetMaskCenter = mask => mask == 1 ? new(400, 0, 7000) : throw new InvalidOperationException()
        };
        Ff7BattlePrimaryCallback?[] slots = new Ff7BattlePrimaryCallback?[Ff7BattlePrimaryEffects.Capacity];
        slots[0] = new Ff7BattlePrimaryCardOutcome(selector, 1, 4, 0, new(200, -256, 1690), 0) { Owner = 17, Age = 90 };
        Ff7BattlePrimaryState state = new() { Slots = slots };
        int last = club ? 22 : 40;
        int solid = 0;
        int fading = 0;
        int sparks = 0;
        for (int age = 0; age <= last; age++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(17) == (age < last) && state.ImpactTargets == (age == (club ? 14 : 35) ? 1 : 0), $"Card {selector:X} changed its lifetime or impact on pass {age}.");
            if (age == 0)
            {
                Ff7BattlePrimaryPositionedSound sound = state.PositionedSounds.Single();
                Check(club ? sound is { Sound: 71, Point: { X: 400, Y: 0, Z: 7000 } } : sound is { Sound: 475, Point: { X: 500, Y: -1112, Z: 7400 } }, "Card outcome lost the sound or target projection.");
            }
            else
            {
                Check(state.PositionedSounds.Count == 0, "Card outcome repeated its starting sound.");
            }
            if (age == 7)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (club)
            {
                int scale = Math.Min(8, Math.Min(age, 22 - age)) * 88 * 4096 / 600;
                Check(state.Draws is [Ff7BattlePrimaryQuakeDraw { Club: true, Position: { X: 500, Y: 0, Z: 7400 } } ground] && ground.Scale == scale, "Club changed the ground radius or resource.");
                continue;
            }

            foreach (Ff7BattlePrimaryCardSuitSpriteDraw burst in state.Draws.OfType<Ff7BattlePrimaryCardSuitSpriteDraw>())
            {
                sparks += burst.Sparks.Length;
                Check(burst.Resource == 2 ? burst.Frame <= 2 && burst.Sparks.Length == 4 : burst.Frame <= 7 && burst.Sparks.Length == 2, "Diamond changed frame count or burst width.");
                if (age == 1)
                {
                    Check(burst.Sparks[0] is { Scale: 5605, Position: { X: 285, Y: -1333, Z: 7334 } }, "Diamond lost its first spark.");
                }
            }
            Ff7BattlePrimaryCardSuitModelDraw[] coins = state.Draws.OfType<Ff7BattlePrimaryCardSuitModelDraw>().ToArray();
            solid += coins.Count(coin => coin.Resource == 4);
            fading += coins.Count(coin => coin.Resource == 5);
            if (age == 4)
            {
                Matrix4x4 matrix = coins[0].Rotation;
                Check(matrix.M11 * 4096 == 1147 && matrix.M12 * 4096 == 158 && matrix.M23 * 4096 == 826, $"Diamond changed the first coin's basis. {matrix}");
            }
            if (age == 15)
            {
                Check(coins.Length == 42 && coins[0].Position == new Ff7BattleParticlePoint(506, -1791, 6884), "Diamond changed the coin launch count or trajectory.");
            }
            if (age == 40)
            {
                Check(coins.Length == 6 && coins[0] is { Weight: 4, Position: { X: 3179, Y: -321, Z: 9890 } }, "Diamond changed the last bounce or final fade.");
            }
        }
        Check(!state.HasCallbacks && random.Capture().CrtSeed == (club ? 1 : 0x2ABC4F79), "Card outcome changed the CRT stream or retained callbacks.");
        Check(club || (solid, fading, sparks) == (1008, 294, 352), "Diamond changed packet totals.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
