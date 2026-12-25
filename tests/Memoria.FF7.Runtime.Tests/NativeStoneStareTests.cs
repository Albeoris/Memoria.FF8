using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeStoneStareTests
{
    public static void Run()
    {
        CheckSequence();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII Stone Stare. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        Ff7BattleExplosionMesh mesh = Ff7PcExecutableData.LoadBattleStoneStare(installation);
        Check(mesh is { Vertices.Length: 42, Faces.Length: 80, Clut: 0x7888 } && mesh.Faces.All(face => face is { Quad: false, Textured: true }), "Stone Stare changed the final shell.");
        NativeSceneEffectTests.CheckInstalled(installation, 0x57, null, 85, Age, [(109, 0x1FE), (112, 0x1FE), (113, 0x1FE), (114, 0x1FE), (115, 0x1FE), (644, 0x27B)], checkResult: battle => battle.Actors[0].Actor is { HitPoints: 9999, Statuses: 0x2000 }, restoreWhen: battle => battle.PrimaryEffects is { } primary && Age(primary) == 90);
        NativeSceneEffectTests.CheckInstalled(installation, 0x57, null, 85, Age, [(120, 0x219), (123, 0x219)], checkResult: battle => battle.Actors[0].Actor is { HitPoints: 9999, Statuses: 0x4000 });
    }

    private static int? Age(Ff7BattlePrimaryState state)
    {
        return state.Slots.OfType<Ff7BattlePrimaryStoneStareController>().SingleOrDefault()?.Age - 1;
    }

    private static void CheckSequence()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Vector3 Joint(int slot, int selector)
        {
            Check(slot == 0 && selector == 9 || slot == 4 && selector == 0, "Stone Stare changed its sampled joints.");
            return slot == 0 ? new(-500, -200, 6200) : new(500, -300, 7400);
        }
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 510, random.NextCrt, JointPoint: Joint);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleStoneStare(new(), 0, 0x10, context, 5);
        int[] counts = new int[18];
        for (int tick = 0; tick <= 108; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 108) && state.ImpactTargets == (tick == 85 ? 0x10 : 0), $"Stone Stare changed timing at {tick}.");
            int sound = tick switch { 0 => 98, 45 => 392, 55 => 316, 85 => 393, _ => -1 };
            Check(sound < 0 ? state.PositionedSounds.Count == 0 : state.PositionedSounds.Single() is { FallbackPan: 0 } cue && cue.Sound == sound && cue.Actor == (tick == 0 ? 0 : 4), "Stone Stare changed its sound owner.");
            foreach (Ff7BattlePrimaryDraw draw in state.Draws)
            {
                Check(draw.Owner == 5, "Stone Stare lost its resource owner.");
                switch (draw)
                {
                    case Ff7BattlePrimaryStoneStareModelDraw model:
                        counts[model.Model]++;
                        if (tick == 4 && counts[1] == 9 && model.Model == 1)
                        {
                            Check(model.Basis is { Right: { X: 10425, Y: -105, Z: -6492 }, Up: { X: -1582, Y: -279, Z: -2536 } }, $"Stone Stare changed its rotating beam. {model.Basis}");
                        }
                        break;
                    case Ff7BattlePrimaryStoneStareSpriteDraw sprite:
                        counts[sprite.Resource]++;
                        if (counts[11] == 1 && sprite.Resource == 11)
                        {
                            Check(sprite.Position == new Ff7BattleBraverPoint(499, -299, 7399), "Stone Stare changed the first beam endpoint.");
                        }
                        break;
                    case Ff7BattlePrimaryStoneStareFractureDraw fracture:
                        counts[17]++;
                        Check(fracture.Step == tick - 85 && fracture.Velocities.Length == 128 && fracture.Brightness == Math.Min(255, 256 - (tick - 85) * 16), "Stone Stare changed its shell breakup timing.");
                        if (tick == 86)
                        {
                            Check(fracture.Offset(0) == new Vector3(-41, -134, -3) && fracture.Rotation.Up == new Ff7BattleBraverPoint(0, 3784, 1567), "Stone Stare changed its initial shard velocity or rotation.");
                        }
                        if (tick == 99)
                        {
                            Check(fracture.Offset(0) == new Vector3(-574, -56, -42), "Stone Stare changed its final shard position.");
                        }
                        break;
                    default:
                        throw new InvalidDataException("Stone Stare emitted an unknown packet.");
                }
            }
            if (tick is 5 or 92)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
        }
        Check(counts.SequenceEqual([64, 64, 15, 2, 2, 2, 2, 2, 2, 2, 16, 512, 768, 12, 18, 42, 552, 15]), $"Stone Stare changed packet counts. {string.Join(',', counts)}");
        Check(random.Capture().CrtSeed == 0x19FE55C8 && state.StageTransparency == 0 && state.StoneStare is null, "Stone Stare changed the random stream or retained particles.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
