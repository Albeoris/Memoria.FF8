using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeRefuseTests
{
    public static void Run()
    {
        CheckSequence();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII Refuse. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        NativeSceneEffectTests.CheckInstalled(installation, 0x14, 186, 80, Age, [(444, 0x17E), (445, 0x17E), (447, 0x17E), (450, 0x17E)], sourcePan: true, restoreWhen: battle => battle.PrimaryEffects is { } primary && Age(primary) == 36);
        NativeSceneEffectTests.CheckInstalled(installation, 0x14, 186, 80, Age, [(668, 0x292)], sourcePan: true);
    }

    private static int? Age(Ff7BattlePrimaryState state)
    {
        return state.Slots.OfType<Ff7BattlePrimaryRefuseController>().SingleOrDefault()?.Age - 1;
    }

    private static void CheckSequence()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Vector3 Joint(int slot, int selector)
        {
            Check(slot == 4 && selector == 0, "Refuse sampled the wrong target joint.");
            return new(500, -300, 7400);
        }
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 510, random.NextCrt, JointPoint: Joint);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleRefuse(new(), 0x10, new(-500, -200, 6200), new(500, 0, 7400), 5);
        int[] counts = new int[7];
        for (int tick = 0; tick <= 99; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 99) && state.ImpactTargets == (tick == 80 ? 0x10 : 0), $"Refuse changed timing at {tick}.");
            if (tick is >= 31 and < 40)
            {
                var spark = (Ff7BattleTimedBillboard)state.SecondaryCallbacks.Single();
                Check(spark is { Bank: Ff7BattleBillboardBank.Refuse, Resource: 3, Duration: 8 } && (tick != 31 || spark.Position == new Ff7BattleBraverPoint(391, -305, 7942)), "Refuse changed the secondary burst.");
                counts[3] += spark.Duration;
            }
            foreach (Ff7BattlePrimaryDraw draw in state.Draws)
            {
                Check(draw.Owner == 5, "Refuse lost its resource owner.");
                if (draw is Ff7BattlePrimaryRefuseModelDraw model)
                {
                    counts[0]++;
                    if (tick == 79)
                    {
                        Check(model is { Weight: 64, Basis.Up: { X: 0, Y: -1117, Z: 22864 } }, $"Refuse changed its last camera model. {model}");
                    }
                    continue;
                }
                var sprite = (Ff7BattlePrimaryRefuseSpriteDraw)draw;
                counts[sprite.Resource]++;
                if (tick == 45 && sprite.Resource == 6)
                {
                    Check(sprite is { Phase: 8754, Gray: 4 } && sprite.Position == new Ff7BattleBraverPoint(2050, -1968, 6370), $"Refuse changed its last ribbon. {sprite}");
                }
                if (tick == 89)
                {
                    Check(sprite is { Resource: 5, Gray: 12, Phase: 944 } && sprite.Rotation().Right == new Ff7BattleBraverPoint(501, 4065, 0), "Refuse changed the final cloud rotation.");
                }
            }
            if (tick == 34)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
        }
        Check(counts.SequenceEqual([50, 0, 144, 72, 420, 60, 420]) && random.Capture().CrtSeed == 0xF59A2FC3, "Refuse changed packet totals or random stream.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
