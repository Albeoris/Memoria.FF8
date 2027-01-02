using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeMagicExtinguishTests
{
    public static void Run()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 126, random.NextCrt, JointPoint: (slot, _) => new(125 + slot * 250, -700, 900));
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleMagicExtinguish(new(), 0, 0x10);
        int draws = 0;
        for (int tick = 0; tick < 50; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 49) && state.ImpactTargets == (tick == 30 ? 0x10 : 0), $"Magic Extinguish timing at {tick}.");
            draws += state.Draws.Count;
            if (tick == 0)
            {
                Check(state.PositionedSounds.Single() is { Sound: 286, Actor: 0 }, "Magic Extinguish lost the source pan.");
                Check(state.Slots.OfType<Ff7BattlePrimaryJammerParticle>().Single().Velocity == new Ff7BattleBraverPoint(66, 3, -59), "Magic Extinguish launch velocity.");
            }
            if (tick == 24)
            {
                Check(state.PositionedSounds.Single() is { Sound: 393, Actor: 4 }, "Magic Extinguish lost the target pan.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 25)
            {
                Ff7BattlePrimaryJammerSpriteDraw spark = state.Draws.OfType<Ff7BattlePrimaryJammerSpriteDraw>().First(draw => draw.Resource >= 9);
                Check(spark.Extinguish && spark.Position == new Ff7BattleBraverPoint(1628, -289, 422), $"Wrong sparks {spark}.");
            }
            if (tick == 31)
            {
                Check(state.Draws.OfType<Ff7BattlePrimaryJammerModelDraw>().Single() is { Extinguish: true, Basis.Right.X: 6248, Weight: 143 }, "Magic Extinguish light plane.");
            }
        }
        Check(draws == 547 && random.Capture().CrtSeed == 0xD7D36243, "Magic Extinguish changed the particle count or RNG.");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(path))
        {
            Ff7Installation installation = Ff7Installation.Discover(path);
            NativeSceneEffectTests.CheckInstalled(installation, 0x71, null, 30, Age, [(873, 0x34C)], checkResult: Silenced);
            NativeSceneEffectTests.CheckInstalled(installation, 0x71, null, 30, Age, [(878, 0x34C)], sourceSlot: 5, checkResult: Silenced);
        }
    }

    private static bool Silenced(Ff7BattleSession battle) => battle.Actors[0].Actor is { HitPoints: 9999, Statuses: 0x80 };

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryJammerController>().SingleOrDefault()?.Age - 1;

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidDataException(message);
        }
    }
}
