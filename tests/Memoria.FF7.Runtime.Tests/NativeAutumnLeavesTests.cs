using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeAutumnLeavesTests
{
    public static void Run()
    {
        CheckSequence();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed Autumn Leaves. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        bool firstCue = false;
        Ff7Installation installation = Ff7Installation.Discover(root);
        NativeSceneEffectTests.CheckInstalled(installation, 0x23, 104, 40, Age, [(657, 0x294), (788, 0x289), (792, 0x289), (977, 0x289)], sourcePan: true, observe: CheckHitmark, checkResult: CheckResult, restoreWhen: battle => battle.PrimaryEffects is { } primary && Age(primary) == 39);

        void CheckHitmark(Ff7BattleSession battle)
        {
            if (firstCue || battle.SecondaryEffects is not { } secondary)
            {
                return;
            }
            foreach (Ff7BattleHitmarkState hitmark in secondary.Hitmarks)
            {
                if (hitmark.Target == 0 && hitmark.Frame == 0 && hitmark.Definition.Cues is [{ Sprite: 0, OffsetX: -384, OffsetY: 192, Scale: 12288, Palette: 24 }])
                {
                    firstCue = true;
                }
            }
        }

        bool CheckResult(Ff7BattleSession battle)
        {
            Check(firstCue, "Autumn Leaves lost the scaled first sprite in the secondary pass.");
            firstCue = false;
            return battle.LastHit is { AttackId: 0x294, Damage.Missed: true }
                ? battle.Actors[0].Actor.HitPoints == 9999
                : battle.LastHit is { AttackId: 0x289, Damage.Missed: false } && battle.Actors[0].Actor.HitPoints < 9999;
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryAutumnLeavesController>().SingleOrDefault()?.Age - 1;

    private static void CheckSequence()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 999, random.NextCrt);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleAutumnLeaves(new(), 0x15, new(100, -800, 300), new(1900, 0, -2000), owner: 8);
        for (int tick = 0; tick < 50; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(8) == (tick < 49) && state.ImpactTargets == (tick == 40 ? 0x15 : 0), $"Autumn Leaves changed owner or contact at {tick}.");
            Check(state.Hitmarks.Count == (tick == 40 ? 3 : 0) && state.Hitmarks.All(mark => mark is { Style: 0x27, Scale: 6144 }), $"Autumn Leaves changed hitmark timing or scale at {tick}.");
            if (tick == 40)
            {
                Check(state.Hitmarks.Select(mark => mark.Target).SequenceEqual([0, 2, 4]), "Autumn Leaves changed the hitmark target order.");
            }
            Check(state.Draws.Count == (tick < 45 ? 60 : 0), $"Autumn Leaves lost a mesh at {tick}.");
            if (tick >= 45)
            {
                continue;
            }
            Ff7BattlePrimaryAutumnLeavesDraw leaf = (Ff7BattlePrimaryAutumnLeavesDraw)state.Draws[0];
            Check(leaf.Model == (tick is >= 7 and <= 42 ? 2 : 5), $"Autumn Leaves changed the model bank at {tick}.");
            if (tick == 0)
            {
                Matrix4x4 rotation = leaf.Rotation;
                Check(leaf is { X: 174, Y: 0, Z: 1477, Alpha: 32 } && rotation.M11 * 4096 == 3419 && rotation.M13 * 4096 == -2254 && rotation.M23 * 4096 == -982, $"Autumn Leaves changed its initial orbit or spin. {leaf}");
            }
            if (tick == 25)
            {
                Check(leaf is { X: 1380, Y: 0, Z: -3055, Alpha: 255 }, $"Autumn Leaves changed its horizontal movement. {leaf}");
            }
            if (tick == 34)
            {
                Check(leaf is { X: 2072, Y: -1117, Z: -1843 } && random.Capture().CrtSeed == 0x30040731, $"Autumn Leaves changed its contraction. {leaf}");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 44)
            {
                Check(leaf is { X: -2140, Y: -1654, Z: -4778, Alpha: 192 } && random.Capture().CrtSeed == 0x8871F849, $"Autumn Leaves changed its final scatter. {leaf}");
            }
        }
        Check(!state.HasCallbacks, "Autumn Leaves retained callbacks after the final pass.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
