using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeConfuMissileTests
{
    public static void Run()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 126, random.NextCrt, JointPoint: (slot, _) => new(125 + slot * 250, -700, 900));
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleConfuMissile(new(), 0, 0x10);
        int sprites = 0;
        int models = 0;
        int sparks = 0;
        for (int tick = 0; tick <= 50; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 50) && state.ImpactTargets == (tick == 35 ? 0x10 : 0), $"Confu Missile timing at {tick}.");
            if (tick == 35)
            {
                Check(state.PositionedSounds.Single() is { Actor: 4, Sound: 250 }, "Confu Missile lost its contact sound.");
            }
            if (tick is 19 or 38)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            foreach (Ff7BattlePrimaryDraw draw in state.Draws)
            {
                switch (draw)
                {
                    case Ff7BattlePrimaryConfuMissileModelDraw model:
                        models++;
                        Check(model.Model == Math.Clamp(tick - 10, 0, 9) && model.Basis.Up.X == -3072, $"Confu Missile frame {tick} {model}.");
                        if (tick == 20)
                        {
                            Check(model.Position == new Ff7BattleBraverPoint(285, -490, 900), "Confu Missile acceleration.");
                        }
                        if (tick == 32)
                        {
                            Check(model.Position == new Ff7BattleBraverPoint(1077, -610, 900), "Confu Missile endpoint.");
                        }
                        break;
                    case Ff7BattlePrimaryConfuMissileSpriteDraw sprite:
                        sprites++;
                        Check(sprite.Resource is 10 or 12 or 13, "Confu Missile emitted an unbound strip.");
                        if (tick == 33 && sprites == 34)
                        {
                            Check(sprite.Position == new Ff7BattleBraverPoint(1301, -571, 1050), "Confu Missile impact scatter.");
                        }
                        break;
                    case Ff7BattlePrimaryConfuMissileSparkDraw spray:
                        sparks += spray.Points.Length;
                        Check(tick != 0 || spray.Points[0] == new Ff7BattleParticlePoint(-134, -833, 1034), "Confu Missile exhaust scatter.");
                        break;
                }
            }
        }
        Check(models == 33 && sprites == 313 && sparks == 330 && random.Capture().CrtSeed == 0x92C68E1E, $"Confu Missile counts {models}/{sprites}/{sparks}.");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(path))
        {
            NativeSceneEffectTests.CheckInstalled(Ff7Installation.Discover(path), 0x68, 130, 35, Age, [(756, 0x2DF), (757, 0x2DF)], sourceSlot: 6, sourcePan: true);
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryConfuMissileController>().SingleOrDefault()?.Age - 1;

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidDataException(message);
        }
    }
}
