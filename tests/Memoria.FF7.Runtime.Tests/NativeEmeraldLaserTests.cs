using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeEmeraldLaserTests
{
    public static void Run()
    {
        CheckSequence(false);
        CheckSequence(true);
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII Emerald Laser. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        for (int eye = 0; eye < 4; eye++)
        {
            ushort attack = (ushort)(0x3DD + eye);
            byte selector = eye is 0 or 3 ? (byte)0x99 : (byte)0x9C;
            NativeSceneEffectTests.CheckInstalled(installation, selector, null, 26, Age, [(984, attack), (985, attack), (986, attack)], released: [577, 466], sourceSlot: 6 + eye, checkResult: battle => battle.LastHit is { } hit && hit.AttackId == attack);
            NativeSceneEffectTests.CheckInstalled(installation, selector, null, 26, Age, [(987, attack)], released: [577, 466], sourceSlot: 4 + eye, checkResult: battle => battle.LastHit is { } hit && hit.AttackId == attack);
        }
    }

    private static int? Age(Ff7BattlePrimaryState state)
    {
        return state.Slots.OfType<Ff7BattlePrimaryEmeraldLaserController>().SingleOrDefault()?.Age - 1;
    }

    private static void CheckSequence(bool gold)
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        SceneCameraPlacement camera = new(new(150, -2900, -1800), Vector3.Zero);
        int targetSamples = 0;
        int sourceSamples = 0;
        Vector3 Joint(int slot, int selector)
        {
            Check(selector == 0 && slot is 0 or 4, "Emerald Laser selected the wrong joint.");
            if (slot == 4)
            {
                targetSamples++;
                return new(500, -300, 7400);
            }
            sourceSamples++;
            return new(-500, -200, 6200);
        }
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 510, random.NextCrt, JointPoint: Joint)
        {
            ScriptCamera = () => camera
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleEmeraldLaser(new(), 0, 0x10, gold, 5);
        int[] counts = new int[6];
        for (int tick = 0; tick <= 41; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 41) && state.ImpactTargets == (tick == 26 ? 0x10 : 0), $"Emerald Laser changed timing at {tick}.");
            if (tick == 7)
            {
                Check(state.PositionedSounds.Single() is { Sound: 577, Channel: 1, Point.Z: 6200, Routing: Ff7BattleSoundRouting.PreloadedChannel }, "Emerald Laser lost the preloaded caster sound.");
            }
            if (tick == 16)
            {
                Check(state.PositionedSounds is [{ Sound: 466, Channel: 2, Point.Z: 7400, Routing: Ff7BattleSoundRouting.PreloadedChannel }, { Sound: 466, Channel: 3, Point.Z: 7400, Routing: Ff7BattleSoundRouting.PreloadedChannel }], "Emerald Laser changed the impact channels.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 40)
            {
                Check(state.SoundReleases is [{ Sound: 577, QueueBank: 15 }, { Sound: 466, QueueBank: 15 }], "Emerald Laser failed to release sounds.");
            }
            foreach (Ff7BattlePrimaryDraw draw in state.Draws)
            {
                Check(draw.Owner == 5, "Emerald Laser lost its resource owner.");
                if (draw is Ff7BattlePrimaryEmeraldLaserModelDraw model)
                {
                    counts[model.Model]++;
                    if (tick == 9 && model.Model < 4)
                    {
                        Check(model.Basis is { Right: { X: -2684, Y: 256, Z: -3219 }, Up: { X: -1131, Y: 638, Z: 994 } }, $"Emerald Laser changed the beam matrix. {model.Basis}");
                    }
                    if (tick == 17)
                    {
                        Check(model.Basis.Right.X == 2156 && model.DepthOffset == 269 && model.Weight == 0, "Emerald Laser changed the charge fade.");
                    }
                    continue;
                }
                var sprite = (Ff7BattlePrimaryEmeraldLaserSpriteDraw)draw;
                if (++counts[sprite.Resource] == 1)
                {
                    bool first = sprite.Resource == 0
                        ? tick == 18 && sprite is { Scale: 1487, Position: { X: 848, Y: -208, Z: 7726 } }
                        : tick == 17 && sprite.Gold == gold && sprite is { Scale: 10283, Position: { X: 795, Y: -45, Z: 7719 } };
                    Check(first, $"Emerald Laser changed its first particle. {sprite}");
                }
            }
        }
        Check(sourceSamples == 41 && targetSamples == 1 && counts.SequenceEqual(gold ? [680, 48, 0, 11, 0, 17] : [680, 48, 11, 0, 17, 0]) && random.Capture().CrtSeed == 0x4F68A896, "Emerald Laser changed joints, packet totals or random stream.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
