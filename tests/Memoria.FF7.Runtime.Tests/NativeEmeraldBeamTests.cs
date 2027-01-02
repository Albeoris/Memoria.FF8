using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeEmeraldBeamTests
{
    public static void Run()
    {
        CheckSequence();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII Emerald Beam. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        NativeSceneEffectTests.CheckInstalled(installation, 0x98, null, 120, Age, [(984, 0x3D9), (985, 0x3D9), (986, 0x3D9), (984, 0x3DC), (985, 0x3DC), (986, 0x3DC)]);
    }

    private static int? Age(Ff7BattlePrimaryState state)
    {
        return state.Slots.OfType<Ff7BattlePrimaryEmeraldBeamController>().SingleOrDefault()?.Age - 1;
    }

    private static void CheckSequence()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        int sourceSamples = 0;
        int targetSamples = 0;
        Vector3 Joint(int slot, int selector)
        {
            Check(slot == 0 && selector == 9, "Emerald Beam selected the wrong source joint.");
            sourceSamples++;
            return new(-500, -200, 6200);
        }
        Vector3 Center(ushort mask)
        {
            Check(mask == 0x30, "Emerald Beam lost its target group.");
            targetSamples++;
            return new(500, 0, 7400);
        }
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 510, random.NextCrt, JointPoint: Joint)
        {
            TargetMaskCenter = Center
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleEmeraldBeam(new(), 0, 0x30, 5);
        int[] counts = new int[7];
        for (int tick = 0; tick <= 131; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 131) && state.ImpactTargets == (tick == 120 ? 0x30 : 0), $"Emerald Beam changed timing at {tick}.");
            int opacity = tick < 60 ? Math.Max(0, tick - 20) * 51 : tick < 122 ? 2048 : Math.Max(0, 130 - tick) * 256;
            Check(state.StageTransparency == opacity, "Emerald Beam changed the stage fade.");
            if (tick is 6 or 20 or 44)
            {
                var sound = state.PositionedSounds.Single();
                Check(sound.Sound == (tick == 6 ? 463 : tick == 20 ? 535 : 120) && sound.Channel == (tick == 20 ? 2 : 1) && sound.Point is { Z: 6200 }, "Emerald Beam changed the source sounds.");
            }
            if (tick == 25)
            {
                var line = state.Draws.OfType<Ff7BattlePrimaryEmeraldBeamSpriteDraw>().First(draw => draw.Resource == 2);
                Check(line.Basis is { Right: { X: 6669, Y: -2012, Z: -556 }, Up: { X: 2140, Y: 6065, Z: 3725 } }, $"Emerald Beam changed the first ray. {line.Basis}");
            }
            if (tick == 67)
            {
                var ring = state.Draws.OfType<Ff7BattlePrimaryEmeraldBeamModelDraw>().Single();
                Check(ring.Basis.Right is { X: -4547, Y: -2221, Z: 4170 }, $"Emerald Beam changed the launch ring. {ring.Basis}");
            }
            if (tick == 69)
            {
                var trail = state.Draws.OfType<Ff7BattlePrimaryEmeraldBeamSpriteDraw>().ElementAt(3);
                Check(trail is { Scale: 7584, Position: { X: 253, Y: -218, Z: 6773 } }, $"Emerald Beam changed trail order. {trail}");
            }
            if (tick is 26 or 76)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            foreach (Ff7BattlePrimaryDraw draw in state.Draws)
            {
                Check(draw.Owner == 5, "Emerald Beam lost its resource owner.");
                if (draw is Ff7BattlePrimaryEmeraldBeamModelDraw model)
                {
                    if (++counts[model.Model] == 1 && model.Model == 6)
                    {
                        Check(tick == 14 && model.Position is { X: -385, Y: -390, Z: 6329 }, $"Emerald Beam changed its water sphere. {model}");
                    }
                    continue;
                }
                var sprite = (Ff7BattlePrimaryEmeraldBeamSpriteDraw)draw;
                if (++counts[sprite.Resource] == 1 && sprite.Resource < 2)
                {
                    bool first = sprite.Resource == 0
                        ? tick == 6 && sprite is { Scale: 1106, Position: { X: 75, Y: -334, Z: 6236 } }
                        : tick == 77 && sprite is { Scale: 16020, Position: { X: 1138, Y: -742, Z: 6184 } };
                    Check(first, $"Emerald Beam changed its first particle. {sprite}");
                }
            }
        }
        Check(sourceSamples == 64 && targetSamples == 1 && counts.SequenceEqual([1241, 768, 660, 800, 7, 88, 135]) && random.Capture().CrtSeed == 0x6FEA5DA0, "Emerald Beam changed joints, packet totals or random stream.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
