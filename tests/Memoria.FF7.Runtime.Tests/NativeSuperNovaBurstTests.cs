using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeSuperNovaBurstTests
{
    public static void Run()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 0, random.NextCrt);
        Ff7BattlePrimaryCallback?[] slots = new Ff7BattlePrimaryCallback?[Ff7BattlePrimaryEffects.Capacity];
        slots[0] = new Ff7BattlePrimarySuperNovaBurst(34, []);
        slots[1] = new Ff7BattlePrimarySuperNovaBurst(35, []);
        slots[2] = new Ff7BattlePrimarySuperNovaBurst(36, []);
        slots[3] = new Ff7BattlePrimarySuperNovaBurst(-1, []);
        Ff7BattlePrimaryState state = new() { Slots = slots };
        int count = 0;
        for (int tick = 0; tick < 70; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 69) && state.Draws.Count == (tick == 0 ? 4 : 5), "Super Nova burst changed its lifetime or layer count.");
            var layers = state.Draws.Cast<Ff7BattlePrimarySuperNovaBurstDraw>().ToArray();
            Check(layers[0].Resource == 34 && layers[1].Resource == 35 && layers[2].Resource == 35 && layers[3].Resource == 36, "Super Nova burst changed dispatch order.");
            Check(layers[1].Angle == tick * 8 && layers[2].Angle == -tick * 8 && layers[3].Angle == tick * 4, "Super Nova burst changed layer rotation.");
            if (tick == 61)
            {
                Check(layers.Select(packet => (int)packet.Brightness).SequenceEqual([126, 128, 126, 126, 126]), "Super Nova burst lost the previous color on the first rotation.");
            }
            if (tick == 0)
            {
                continue;
            }
            var stars = layers[4].Stars;
            Check(layers[4].Resource == -1 && stars.Length == Math.Min(tick, 19) * 8, "Super Nova burst changed the star density.");
            count += stars.Length;
            if (tick == 1)
            {
                Check(stars[0] == new Ff7BattleParticlePoint(-1033, -1166, 11400), "Super Nova burst changed the first star.");
            }
            if (tick == 19)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 20)
            {
                Check(stars[0] == new Ff7BattleParticlePoint(-1118, 921, 600), "Super Nova burst lost the oldest group after restoration.");
            }
            if (tick == 21)
            {
                Check(stars[0] == new Ff7BattleParticlePoint(586, 1065, 11400), "Super Nova burst failed to reuse the first available group.");
            }
            if (tick == 69)
            {
                Check(layers.Select(packet => (int)packet.Brightness).SequenceEqual([20, 40, 20, 20, 20]) && stars[^1] == new Ff7BattleParticlePoint(-569, 1044, 6000), "Super Nova burst changed the final pass.");
            }
        }
        Check(count == 9120 && random.Capture().CrtSeed == 0xE6FBA651, "Super Nova burst changed the final star count or CRT stream.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
