using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeFascinationTests
{
    public static void Run()
    {
        CheckSequence(1);
        CheckSequence(3);
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed Fascination. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        NativeSceneEffectTests.CheckInstalled(installation, 0x25, 125, 40, Age, [(679, 0x37A), (876, 0x37A)], sourcePan: true, checkResult: Confused);
        NativeSceneEffectTests.CheckInstalled(installation, 0x25, 125, 40, Age, [(645, 0x37A)], sourcePan: true, checkResult: Confused, sourceSlot: 6);
        NativeSceneEffectTests.CheckInstalled(installation, 0x25, 125, 40, Age, [(840, 0x377)], sourcePan: true, checkResult: Confused);
        NativeSceneEffectTests.CheckInstalled(installation, 0x25, 125, 40, Age, [(212, 0x2D2)], sourcePan: true, checkResult: battle => Confused(battle) == (battle.Actors[0].Actor.Level % 2 == 0));
    }

    private static bool Confused(Ff7BattleSession battle) => (battle.Actors[0].Actor.Statuses & Ff7NativeBattleStatuses.Confusion) != 0;

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryFascinationController>().SingleOrDefault()?.Age - 1;

    private static void CheckSequence(int count)
    {
        int calls = 0;
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Vector3 Joint(int slot, int joint)
        {
            calls++;
            Check(joint == 0, "Fascination sampled the wrong joint.");
            return slot == 4 ? new(100, -800, 300) : new(1900, -350, -2000);
        }
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 999, random.NextCrt, JointPoint: Joint);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleFascination(new(), 4, (ushort)((1 << count) - 1), owner: 8);
        int draws = 0;
        int last = 69 + (count - 1) * 4;
        for (int tick = 0; tick <= last; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            int expected = tick >= 40 && tick < 40 + count * 4 && tick % 4 == 0 ? 1 << ((tick - 40) / 4) : 0;
            Check(state.HasOwner(8) == (tick < last - 9) && state.ImpactTargets == expected, $"Fascination changed owner or contact timing at {tick}.");
            Check(state is { StageRed: 64, StageGreen: 32, StageBlue: 96 }, "Fascination changed the stage tint.");
            draws += state.Draws.Count;
            if (count != 1)
            {
                continue;
            }
            if (tick is 0 or 19 or 39)
            {
                Ff7BattlePrimaryFascinationModelDraw[] models = state.Draws.OfType<Ff7BattlePrimaryFascinationModelDraw>().ToArray();
                Check(models.Length == 2 && models[0].Model == 0 && models[1].Model == 1 + tick % 7 && models[0].Position == models[1].Position, "Fascination changed model order or cycle.");
                Ff7BattlePrimaryFascinationModelDraw heart = models[1];
                switch (tick)
                {
                    case 0:
                        Check(heart.Position is { X: 100, Y: -1600, Z: 300 } && models[0].Basis.Right.X == 9216 && state.StageTransparency == 409, "Fascination changed the launch.");
                        break;
                    case 19:
                        Check(heart.Position is { X: 1493, Y: -1600, Z: -1885 } && heart.Basis.Right.X == -3405 && state.StageTransparency == 4095, "Fascination changed its final approach.");
                        state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
                        break;
                    case 39:
                        Check(heart.Position is { X: 1900, Y: -840, Z: -2000 } && heart.Basis.Right.X == 296, "Fascination changed the final model scale.");
                        break;
                }
            }
            if (tick == 40)
            {
                Check(state.Draws.OfType<Ff7BattlePrimaryFascinationSpriteDraw>().First() is { Sprite: 12, Position: { X: 1892, Y: -350, Z: -2316 } }, "Fascination changed the burst projection.");
            }
            if (tick == 55)
            {
                Check(state.Draws.OfType<Ff7BattlePrimaryFascinationSpriteDraw>().First() is { Sprite: 12, Frame: 15, Position: { X: 1862, Y: -350, Z: -2899 } }, "Fascination changed the last particle or deceleration.");
            }
        }
        Check(!state.HasCallbacks && state.StageTransparency == 0 && calls == count * 18 && draws == count * 1056 && (count != 1 || random.Capture().CrtSeed == 0x2DB5E611), "Fascination changed packet count, stage restoration or random consumption.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
