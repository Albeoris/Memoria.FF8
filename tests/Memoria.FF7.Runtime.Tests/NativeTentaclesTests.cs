using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeTentaclesTests
{
    public static void Run()
    {
        CheckSequence();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII tentacles. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        var parts = Ff7PcExecutableData.LoadBattleTentacles(installation);
        Check(parts.Length == 6 && parts[0]?.Vertices[0] == new Vector3(237, -143, 13) && parts[4]?.Vertices.Length == 4 && parts[5] is null && parts.Sum(part => part?.Faces.Length ?? 0) == 15 && parts.Sum(part => part?.Vertices.Length ?? 0) == 28, "The selected tentacle mesh or its joint mapping changed.");
        NativeSceneEffectTests.CheckInstalled(installation, 0x97, 632, -1, Age, [(982, 0x3D1), (983, 0x3D1)], fixedPan: 64, restoreWhen: battle => battle.PrimaryEffects is { } primary && Age(primary) == 17, checkResult: battle => battle.Actors[0].Actor.HitPoints == 9999 && !battle.ActorModelOutput(5).Visible && !battle.ActorModelOutput(6).Visible);
        CheckRising(installation);
        NativeSceneEffectTests.CheckInstalled(installation, 0x96, null, -1, Age, [(982, 0x3D0), (983, 0x3D0)], observe: ObserveRising, restoreWhen: battle => battle.PrimaryEffects is { } primary && Age(primary) == 44, checkResult: battle => battle.Actors[0].Actor.HitPoints == 9999 && battle.ActorModelOutput(5).Visible && battle.ActorModelOutput(6).Visible && battle.Capture().Camera is { TentacleCamera: null, Scripts.ActiveAction: 0 });
    }

    private static void ObserveRising(Ff7BattleSession battle)
    {
        if (battle.PrimaryEffects is { } primary && Age(primary) == 44)
        {
            Ff7BattleCameraPresentation camera = battle.Capture().Camera!;
            Check(camera.Output is { Position.X: -1000, Position.Y: -4000, Position.Z: -3308, Focus.Y: -539, Focus.Z: 2500 }, $"The tentacle camera changed. {camera.Output}");
            Check(battle.VisualPlacement(5).Position.Y == 3335 && battle.VisualPlacement(6).Position.Y == 3335, "The tentacles did not rise together.");
        }
    }

    private static void CheckRising(Ff7Installation installation)
    {
        Ff7BattleTentacleGround ground = Ff7PcExecutableData.LoadBattleTentacleGround(installation);
        Ff7BattleExplosionMesh surface = Ff7PcExecutableData.LoadBattleTentacleSurface(installation);
        Check(surface.Faces.Length == 370 && ground.Keys.Length == 8 && ground.Keys.All(frame => frame.Length == 341), "Tentacle terrain topology changed.");
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Vector3 Root(int slot) => new(slot == 5 ? -1100 : 1100, 0, -3500);
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 800, random.NextCrt, BoneCount: _ => 7, ActorModel: _ => new(Visible: false))
        {
            ModelMask = 0x70,
            ActorRoot = Root,
            EffectPose = (slot, joints) => joints.Fill(Matrix4x4.CreateTranslation(Root(slot))),
            TentacleGround = () => ground
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleRisingTentacles(new(), context);
        int smoke = 0;
        int limbs = 0;
        int patches = 0;
        for (int tick = 0; tick <= 84; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 84) && state.ClearCameraActiveAction == (tick == 84) && state.ImpactTargets == 0, $"Rising tentacles changed lifetime or sent impact at {tick}.");
            int sound = tick == 1 ? 332 : tick == 39 ? 338 : 0;
            Check(sound == 0 ? state.PositionedSounds.Count == 0 : state.PositionedSounds is [{ Actor: -1, FallbackPan: 64 } cue] && cue.Sound == sound, "Rising tentacles changed their sound sequence.");
            if (tick == 11)
            {
                var first = state.Draws.OfType<Ff7BattlePrimaryTentaclesSmokeDraw>().First(cloud => cloud.Frame == 0);
                Check(first is { Scale: 7113, Position.X: 3340, Position.Y: -1, Position.Z: -3398 }, $"The rising ground smoke changed. {first}");
            }
            foreach (var draw in state.Draws)
            {
                if (draw is Ff7BattlePrimaryTentaclesSmokeDraw cloud)
                {
                    smoke++;
                    if (smoke == 2432)
                    {
                        Check(tick == 68 && cloud is { Position.X: 1304, Position.Z: -3733, Scale: 6793, Frame: 15 }, $"The last rising smoke changed. {cloud}");
                    }
                }
                else if (draw is Ff7BattlePrimaryTentaclesActorDraw actor)
                {
                    limbs++;
                    Check(tick is >= 40 and <= 53 && actor.Joints.Length == 6 && actor.Joints[1].Y == (tick == 53 ? 0 : 5000 - 333 * (tick - 39)), $"The rising limb changed at {tick}.");
                }
                else if (draw is Ff7BattlePrimaryTentaclesTerrainDraw patch)
                {
                    Check(tick is >= 11 and <= 83 && patch.Time == tick - 11 && patch.Mirrored == (patches % 2 == 0), "The two terrain halves changed order.");
                    patches++;
                }
            }
        }
        Check(smoke == 2432 && limbs == 28 && patches == 146 && random.Capture().CrtSeed == 0x12895974, $"Rising tentacles changed their particle sequence. {smoke}, {limbs}, {patches}.");
    }

    private static int? Age(Ff7BattlePrimaryState state)
    {
        return state.Slots.OfType<Ff7BattlePrimaryTentaclesController>().SingleOrDefault()?.Age - 1;
    }

    private static void CheckSequence()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Vector3 Root(int slot) => new(slot == 5 ? -1100 : 1100, 0, -3500);
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 800, random.NextCrt, BoneCount: _ => 7, ActorModel: _ => new())
        {
            ModelMask = 0x70,
            ActorRoot = Root,
            EffectPose = (slot, joints) => joints.Fill(Matrix4x4.CreateTranslation(Root(slot)))
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleTentacles(new());
        int smoke = 0;
        int limbs = 0;
        for (int tick = 0; tick <= 54; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 54) && state.ImpactTargets == 0, $"Tentacle withdrawal changed lifetime or sent impact at {tick}.");
            if (tick == 0)
            {
                Check(state.PositionedSounds is [{ Sound: 632, Actor: -1, FallbackPan: 64 }] && state.ActorWrites.Count == 2 && state.ActorWrites.All(write => write.Modifiers is { Visible: false }), "Tentacle withdrawal changed model visibility or sound.");
            }
            foreach (var draw in state.Draws)
            {
                if (draw is Ff7BattlePrimaryTentaclesSmokeDraw cloud)
                {
                    if (++smoke == 1)
                    {
                        Check(tick == 0 && cloud is { Position.X: 2560, Position.Z: -2536, Scale: 8382, Frame: 0 }, $"The first cloud changed. {cloud}");
                    }
                    if (smoke == 2208)
                    {
                        Check(tick == 54 && cloud is { Position.X: -2498, Position.Z: -2974, Scale: 8769, Frame: 15 }, $"The last cloud changed. {cloud}");
                    }
                }
                else if (draw is Ff7BattlePrimaryTentaclesActorDraw actor)
                {
                    limbs++;
                    Check(tick is >= 1 and <= 29 && actor.Joints.Length == 6 && actor.Joints[1].Y == 166 * tick, $"The descending limb changed at {tick}.");
                }
            }
        }
        Check(smoke == 2208 && limbs == 58 && random.Capture().CrtSeed == 0x0A41932F, $"Tentacle withdrawal changed its particle sequence. {smoke}, {limbs}.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
