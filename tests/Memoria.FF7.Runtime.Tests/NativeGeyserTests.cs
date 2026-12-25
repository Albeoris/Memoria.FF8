using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeGeyserTests
{
    public static void Run()
    {
        for (byte selector = 0x51; selector <= 0x54; selector++)
        {
            CheckSequence(selector);
        }
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed Sewer, Hot Springs, Magma and Gold Mountain. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        CheckScenes(0x51, 267, 0x1B0);
        CheckScenes(0x52, 267, 0x1B3);
        CheckScenes(0x53, 357, 0x27F);
        CheckScenes(0x54, 286, 0x281);

        void CheckScenes(byte selector, ushort sound, ushort attack)
        {
            if (selector <= 0x52)
            {
                NativeSceneEffectTests.CheckInstalled(installation, selector, sound, 60, Age, [(48, attack)], sourcePan: true, sourceSlot: 5, prepare: WoundTarget, checkResult: CheckResult);
            }
            NativeSceneEffectTests.CheckInstalled(installation, selector, sound, 60, Age, [(193, attack), (194, attack), (195, attack), (661, attack), (662, attack)], sourcePan: true, prepare: WoundTarget, checkResult: CheckResult);
        }
    }

    private static void WoundTarget(Ff7BattleSnapshot initial)
    {
        initial.Actors[0] = initial.Actors[0] with { Actor = initial.Actors[0].Actor with { HitPoints = 5000 } };
    }

    private static bool CheckResult(Ff7BattleSession battle)
    {
        if (battle.LastHit is not { Damage.Missed: false } hit || battle.Actors[0].Actor.HitPoints != 5000 - hit.Damage.Damage)
        {
            return false;
        }
        return hit.AttackId == 0x1B3 ? hit.Damage.Damage < 0 : hit.Damage.Damage > 0;
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryGeyserController>().SingleOrDefault()?.Age - 1;

    private static void CheckSequence(byte selector)
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Vector3 Joint(int slot, int joint)
        {
            Check(slot == 4 ? joint == 9 : slot == 0 && joint == 0, "Geyser changed the two native joint selectors.");
            return slot == 4 ? new(100, -800, 300) : new(1900, -350, -2000);
        }
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 999, random.NextCrt, JointPoint: Joint);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleGeyser(new(), 4, 1, selector, owner: 8);
        int draws = 0;
        int finalTick = selector == 0x54 ? 69 : 87;
        for (int tick = 0; tick <= finalTick; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(8) == (tick < finalTick) && state.ImpactTargets == (tick == 60 ? 1 : 0), $"Geyser {selector:X} changed owner or contact at {tick}.");
            int shake = selector == 0x53 && tick < 80 ? (tick & 1) == 0 ? 32 : -32 : 0;
            Check(state.CameraFocusYDelta == shake, $"Geyser changed the camera focus at {tick}.");
            CheckFlash(selector, tick, state);
            if (selector == 0x54)
            {
                Ff7BattlePrimaryGoldCoinDraw[] coins = state.Draws.OfType<Ff7BattlePrimaryGoldCoinDraw>().ToArray();
                draws += coins.Length;
                Check(coins.Length == 3 * Math.Max(0, Math.Min(tick + 1, 38) - Math.Max(0, tick - 29)), $"Gold Mountain changed its coin lifetime at {tick}.");
                if (tick == 0)
                {
                    Check(coins[0] is { Frame: 0, Roll: 2785, Fade: 0, Position: { X: 100, Y: -800, Z: 300 } }, "Gold Mountain changed its first coin.");
                }
                if (tick == 23)
                {
                    Check(coins[0] is { Fade: 1, Roll: 14561 }, "Gold Mountain did not switch to its fading descriptor.");
                }
                if (tick == 33)
                {
                    Check(coins.Any(coin => coin is { Frame: 3, Roll: 15265, Position: { X: 883, Y: 0, Z: 975 } }), "Gold Mountain missed its first bounce.");
                }
            }
            else if (tick is >= 1 and <= 86)
            {
                Ff7BattlePrimaryEruptionDraw field = state.Draws.OfType<Ff7BattlePrimaryEruptionDraw>().Single();
                Check(field.Selector == selector, "Geyser lost its particle bank.");
                draws += field.Particles.Count(drop => drop.Scale > 0);
                if (tick == 1)
                {
                    Check(field.Particles[0] is { Position: { X: 166, Y: -1150, Z: 304 }, Fade: 0 } drop && drop.Scale == (selector == 0x53 ? 3584 : 2560), "Geyser changed its launch radius, velocity or scale.");
                }
                if (tick == 32)
                {
                    Check(field.Particles.Length == 300 && field.Particles.All(drop => drop.Scale > 0) && random.Capture().CrtSeed == 0x412B798D, "Geyser consumed CRT samples after its pool filled.");
                }
                if (tick == 44)
                {
                    Check(field.Particles[0] is { Position: { X: 122, Y: -2604, Z: 836 }, Fade: 0 } drop && drop.Scale == (selector == 0x53 ? 3106 : 3072), "Geyser changed the first reused slot.");
                }
            }
            if (tick == 31)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
        }
        Check(!state.HasCallbacks && draws == (selector == 0x54 ? 3420 : 11723), $"Geyser {selector:X} submitted {draws} sprites.");
        Check(random.Capture().CrtSeed == (selector == 0x54 ? 0x4908471B : 0x0C3E0D89), $"Geyser {selector:X} changed CRT consumption.");
        if (selector != 0x51)
        {
            state = Ff7BattlePrimaryEffects.ScheduleGeyser(state, 4, 1, selector);
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.Draws.OfType<Ff7BattlePrimaryGeyserFlashDraw>().Single().Red == (selector == 0x54 ? 3 : 4), "Geyser lost the retained tint on its next cast.");
        }
    }

    private static void CheckFlash(byte selector, int tick, Ff7BattlePrimaryState state)
    {
        Ff7BattlePrimaryGeyserFlashDraw? flash = state.Draws.OfType<Ff7BattlePrimaryGeyserFlashDraw>().SingleOrDefault();
        int end = selector == 0x53 ? 80 : 70;
        if (selector == 0x51 || tick >= end)
        {
            Check(flash is null, "Geyser generated an unexpected flash.");
            return;
        }
        int white = Math.Min(16, Math.Min(tick, end + 1 - tick)) * 4;
        int gold = white * (3 + (tick & 1)) >> 2;
        (int r, int g, int b) = selector switch
        {
            0x52 => (white, white, white),
            0x53 => (white, 0, 0),
            _ => (gold, gold, gold >> 1)
        };
        Check(flash is not null && flash.Red == r && flash.Green == g && flash.Blue == b, $"Geyser {selector:X} changed the pulse at {tick}.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
