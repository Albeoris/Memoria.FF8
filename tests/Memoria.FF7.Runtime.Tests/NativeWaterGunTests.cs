using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeWaterGunTests
{
    public static void Run()
    {
        CheckSequence();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII Water Gun. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        NativeSceneEffectTests.CheckInstalled(installation, 6, 235, 10, Age, [(389, 0x147), (390, 0x147), (391, 0x147)], sourcePan: true);
        NativeSceneEffectTests.CheckInstalled(installation, 6, 235, 10, Age, [(145, 0x22D), (146, 0x22D)], checkResult: battle => battle.Actors[0].Actor is { HitPoints: 9999, Statuses: 0x4000000 }, sourcePan: true);
        NativeSceneEffectTests.CheckInstalled(installation, 6, 235, 10, Age, [(528, 0x209), (530, 0x209)], checkResult: battle => battle.Actors[0].Actor is { HitPoints: 9999, Statuses: 0x400 }, sourcePan: true);
    }

    private static int? Age(Ff7BattlePrimaryState state)
    {
        return state.Slots.OfType<Ff7BattlePrimaryWaterGunController>().SingleOrDefault()?.Age - 1;
    }

    private static void CheckSequence()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Vector3 Joint(int slot, int selector)
        {
            Check(slot == 0 && selector == 8 || slot == 4 && selector == 0, "Water Gun sampled the wrong joint.");
            return slot == 0 ? new(-500, -200, 6200) : new(500, -300, 7400);
        }
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 510, random.NextCrt, JointPoint: Joint);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleWaterGun(new(), 0, 0x10, 5);
        int[] counts = new int[3];
        for (int tick = 0; tick <= 20; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 20) && state.ImpactTargets == (tick == 10 ? 0x10 : 0), $"Water Gun changed timing at {tick}.");
            foreach (Ff7BattlePrimaryDraw draw in state.Draws)
            {
                Check(draw.Owner == 5, "Water Gun lost its resource owner.");
                if (draw is Ff7BattlePrimaryWaterGunModelDraw model)
                {
                    counts[0]++;
                    if (tick is 0 or 7)
                    {
                        Ff7BattleBraverPoint expected = tick == 0 ? new(-365, 36, -438) : new(-1827, 182, -2193);
                        Check(model.Basis.Up == expected && model.Basis.Right.X == (tick == 0 ? 6292 : 1573), $"Water Gun changed stream geometry. {model.Basis}");
                    }
                }
                else
                {
                    var sprite = (Ff7BattlePrimaryWaterGunSpriteDraw)draw;
                    if (++counts[sprite.Resource] == 1)
                    {
                        Ff7BattleBraverPoint point = sprite.Resource == 1 ? new(-59, -433, 7134) : new(278, -42, 7662);
                        Check(tick == 6 && sprite.Position == point, "Water Gun changed initial splash positions.");
                    }
                }
            }
            if (tick == 6)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
        }
        Check(counts.SequenceEqual([8, 96, 24]) && random.Capture().CrtSeed == 0x4DC8AAB5, "Water Gun changed packet counts or random stream.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
