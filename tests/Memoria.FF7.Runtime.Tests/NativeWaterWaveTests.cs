using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeWaterWaveTests
{
    public static void Run()
    {
        CheckSequence();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII Water Wave. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        NativeSceneEffectTests.CheckInstalled(installation, 0x65, null, 35, Age, [(772, 0x2E1), (819, 0x2E1), (844, 0x320), (845, 0x320), (846, 0x320), (847, 0x320), (973, 0x320)]);
        NativeSceneEffectTests.CheckInstalled(installation, 0x65, null, 35, Age, [(774, 0x2E1), (775, 0x2E1)], sourceSlot: 5);
        NativeSceneEffectTests.CheckInstalled(installation, 0x65, null, 35, Age, [(774, 0x2E1), (817, 0x2E1)], sourceSlot: 6);
    }

    private static int? Age(Ff7BattlePrimaryState state)
    {
        return state.Slots.OfType<Ff7BattlePrimaryWaveController>().SingleOrDefault(controller => controller.Water)?.Age - 1;
    }

    private static void CheckSequence()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Vector3 Joint(int slot, int selector)
        {
            Check(slot == 0 && selector == 6 || slot == 4 && selector == 0, "Water Wave changed the sampled joints.");
            return slot == 0 ? new(-500, -200, 6200) : new(500, -300, 7400);
        }
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 510, random.NextCrt, JointPoint: Joint);
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleWaterWave(new(), 0, 0x10, 5);
        Ff7BattleSecondaryState secondary = new();
        int[] counts = new int[12];
        for (int tick = 0; tick <= 53; tick++)
        {
            secondary = Ff7BattleSecondaryEffects.Advance(secondary, context.ActorPoint, context.ActorRotation, random.NextCrt);
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            Check(primary.HasCallbacks == (tick < 53) && primary.ImpactTargets == (tick == 35 ? 0x10 : 0), $"Water Wave changed timing at {tick}.");
            int sound = tick switch { 0 => 250, 10 => 356, _ => -1 };
            Check(sound < 0 ? primary.PositionedSounds.Count == 0 : primary.PositionedSounds.Single() is { FallbackPan: 64 } cue && cue.Sound == sound && cue.Actor == (tick == 0 ? 0 : 4), "Water Wave changed its sound owner.");
            foreach (Ff7BattlePrimaryDraw draw in primary.Draws)
            {
                Check(draw.Owner == 5, "Water Wave lost its resource owner.");
                if (draw is Ff7BattlePrimaryWaveMeshDraw { Water: true } model)
                {
                    counts[model.Model]++;
                    if (model.Model <= 5)
                    {
                        Check(model.Alpha == (model.Model <= 2 ? 127 : 255), "Water Wave inherited a Wave fade.");
                    }
                    if (model.Model == 5 && tick == 9)
                    {
                        Check(model.Position == new Ff7BattleBraverPoint(998, -349, 7999), "Water Wave changed the last orb position.");
                    }
                }
                else if (draw is Ff7BattlePrimaryWaveSpriteDraw { Water: true } sprite)
                {
                    counts[sprite.Resource]++;
                    if (tick == 7 && sprite.Resource == 11 && counts[11] == 1)
                    {
                        Check(sprite.Position == new Ff7BattleBraverPoint(-59, -433, 7134), "Water Wave changed the first scatter.");
                    }
                }
                else
                {
                    throw new InvalidDataException("Water Wave used the ordinary Wave bank.");
                }
            }
            Check(secondary.Billboards.All(draw => draw.Bank == Ff7BattleBillboardBank.WaterWave && draw.Resource == 10), "Water Wave lost the secondary page.");
            counts[10] += secondary.Billboards.Count;
            secondary = Ff7BattleSecondaryEffects.ScheduleCallbacks(secondary, primary.SecondaryCallbacks);
            if (tick == 8)
            {
                primary = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(primary))!;
            }
        }
        Check(counts.SequenceEqual([0, 10, 10, 10, 10, 10, 15, 60, 30, 20, 1056, 698]), $"Water Wave changed packet counts. {string.Join(',', counts)}");
        Check(random.Capture().CrtSeed == 0x4E57A60F && primary.StageTransparency == 0 && secondary.IsIdle, "Water Wave changed the random stream or retirement.");
        Ff7BattlePrimaryState wave = Ff7BattlePrimaryEffects.ScheduleWave(new(), 0, 0x10);
        string json = JsonSerializer.Serialize(Ff7BattlePrimaryEffects.Advance(wave, context with { JointPoint = (slot, _) => Joint(slot, slot == 0 ? 6 : 0) }));
        Check(!json.Contains("Water", StringComparison.Ordinal) && JsonSerializer.Deserialize<Ff7BattlePrimaryState>(json)!.Draws.First() is Ff7BattlePrimaryWaveMeshDraw { Water: false }, "Existing Wave snapshots changed banks.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
