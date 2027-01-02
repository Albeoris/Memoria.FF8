using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeAireTamStormTests
{
    public static void Run()
    {
        CheckSequence();
        CheckParty();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII Aire Tam Storm. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        NativeSceneEffectTests.CheckInstalled(installation, 0x9A, null, 149, Age, [(984, 0x3E1), (985, 0x3E1), (986, 0x3E1)], observe: ObserveFlight, restoreWhen: battle => battle.PrimaryEffects is { } primary && Age(primary) == 135, checkResult: battle => battle.LastHit is { AttackId: 0x3E1 } && battle.ActorModelOutput(0) is { ShadowSuppressed: false, WorldRotation: null } && battle.Capture().Camera!.Scripts.ActiveAction == 0);
    }

    private static void ObserveFlight(Ff7BattleSession battle)
    {
        if (battle.PrimaryEffects is { } primary && Age(primary) == 1)
        {
            Check(battle.Capture().ActorModels.Any(model => model.Slot == 5 && model.LinkedAction && model.Action == 16), "Aire Tam Storm did not dispatch the other body’s linked action.");
        }
        if (battle.PrimaryEffects is not { } state || Age(state) != 136)
        {
            return;
        }
        Check(battle.ActorModelOutput(0) is { WorldRotation: not null, ShadowSuppressed: true }, "Aire Tam Storm lost the target rotation or shadow suppression.");
        Ff7BattleSnapshot snapshot = battle.Capture();
        Ff7BattleActorModelState model = snapshot.ActorModels.Single(actor => actor.Slot == 0);
        Check(snapshot.Camera!.Scripts.ActiveAction == 1 && model.Render!.Position.Y < 0 && model.Joints!.Length > 1, "Aire Tam Storm did not submit the airborne pose.");
    }

    private static int? Age(Ff7BattlePrimaryState state)
    {
        return state.Slots.OfType<Ff7BattlePrimaryAireTamStormController>().SingleOrDefault()?.Age - 1;
    }

    private static void CheckParty()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattleActorModelModifiers[] actors = [new(), new(Visible: false) { ShadowSuppressed = true }, new() { WorldRotation = new(0, 256, 0) }];
        Ff7BattleActorModelModifiers[] initial = [.. actors];
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => new(0, 512, 0), _ => 510, random.NextCrt, JointPoint: (_, _) => new(0, -300, 240), ActorModel: slot => actors[slot])
        {
            ActorRoot = _ => Vector3.Zero,
            TargetMaskCenter = _ => new(0, 0, 240)
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleAireTamStorm(new(), 4, 7);
        for (int tick = 0; tick <= 161; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            int expected = tick switch
            {
                149 => 2,
                150 => 4,
                151 => 1,
                _ => 0
            };
            Check(state.ImpactTargets == expected, $"Aire Tam Storm changed the order of party impacts at {tick}.");
            foreach (var write in state.ActorWrites)
            {
                actors[write.Target] = write.Modifiers!;
                if (tick == 136)
                {
                    Vector3 origin = new(write.WorldX!.Value, write.WorldY!.Value, write.WorldZ!.Value);
                    Matrix4x4 world = BattleRigidPose.WorldTransform(origin, 0, write.Modifiers!.PoseTransform);
                    Vector3 pivot = Vector3.Transform(new Vector3(0, -300, 240), world);
                    int y = state.Slots.OfType<Ff7BattlePrimaryAireTamStormTarget>().Single(target => target.Target == write.Target).Y;
                    Check(Vector3.Distance(pivot, new(0, y, 240)) < 1.74f, "Aire Tam Storm moved the pivot independently of the visible pose.");
                }
            }
        }
        Check(actors.SequenceEqual(initial) && random.Capture().CrtSeed == 0x765D0F4B, "Aire Tam Storm failed to restore each party member's retained modifiers.");
    }

    private static void CheckSequence()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattleActorModelModifiers actor = new();
        Vector3 Joint(int slot, int selector) => slot == 4 ? new(-500, -200, 6200) : new(500, -300, 7400);
        Ff7BattlePrimaryContext context = new((slot, bone, _) => Joint(slot, bone), _ => new(0, 512, 0), _ => 510, random.NextCrt, JointPoint: Joint, ActorModel: _ => actor)
        {
            ActorRoot = _ => Vector3.Zero,
            TargetMaskCenter = _ => new(500, 0, 7400)
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleAireTamStorm(new(), 4, 1, 5);
        int[] counts = new int[12];
        int[] pulse = [255, 192, 128, 64, 0];
        for (int tick = 0; tick <= 161; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 161) && state.ClearCameraActiveAction == (tick == 160) && state.ImpactTargets == (tick == 151 ? 1 : 0), $"Aire Tam Storm changed timing at {tick}.");
            if (tick is 1 or 92 or 126)
            {
                var sound = state.PositionedSounds.Single();
                Check(sound.Sound == (tick == 1 ? 396 : tick == 92 ? 304 : 374) && sound.Point!.Z == (tick == 126 ? 7400 : 6200), "Aire Tam Storm changed its positional sounds.");
            }
            if (tick is >= 124 and <= 128)
            {
                Check(state.Draws.OfType<Ff7BattlePrimaryMindblowPulseDraw>().Single().Brightness == pulse[tick - 124], "Aire Tam Storm changed the white flash.");
            }
            if (tick is 48 or 101 or 134)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            foreach (var write in state.ActorWrites)
            {
                actor = write.Modifiers!;
                if (tick == 129)
                {
                    Check(actor.WorldRotation is { X: 237, Y: 512, Z: 306 } && write is { WorldX: -4791, WorldY: 1922, WorldZ: 2932 }, $"Aire Tam Storm changed the offset around the target joint. {write}");
                }
                if (tick == 151)
                {
                    Check(actor.WorldRotation is { X: 2048, Y: 2172, Z: 0 } && write is { WorldX: 0, WorldY: -300, WorldZ: 0 }, "Aire Tam Storm changed the landing orientation.");
                }
            }
            Check(actor.ShadowSuppressed == (tick is >= 128 and < 158) && actor.WorldRotation.HasValue == (tick is >= 129 and < 158), "Aire Tam Storm changed target restoration.");
            foreach (Ff7BattlePrimaryDraw draw in state.Draws)
            {
                Check(draw.Owner == 5, "Aire Tam Storm lost its resource owner.");
                if (draw is Ff7BattlePrimaryAireTamStormModelDraw model)
                {
                    if (++counts[model.Model] == 1 && model.Model == 2)
                    {
                        Check(tick == 126 && model.Position is { X: 40, Y: 0, Z: 6467 } && model.Basis.Right.X == -6781, $"Aire Tam Storm changed the first column. {model}");
                    }
                }
                else if (draw is Ff7BattlePrimaryAireTamStormStripDraw strip)
                {
                    counts[9 + strip.Layer]++;
                }
                else if (draw is Ff7BattlePrimaryAireTamStormParticlesDraw particles)
                {
                    int resource = particles.Group == 0 ? 1 : 0;
                    foreach (var item in particles.Pool)
                    {
                        if (item.Scale != 0 && ++counts[resource] == 1)
                        {
                            bool expected = resource == 1
                                ? tick == 2 && item is { X: 441, Y: -600, Z: 6217, Scale: 6568 }
                                : tick == 33 && particles.SourceZ == 6200 && item is { X: -676, Y: -1099, Scale: 6093 };
                            Check(expected, $"Aire Tam Storm changed the first particle. {item}");
                        }
                    }
                }
            }
        }
        Check(counts.SequenceEqual([5112, 6074, 126, 226, 166, 129, 147, 112, 91, 310, 459, 486]) && random.Capture().CrtSeed == 0x235ABFA3, $"Aire Tam Storm changed packet totals or random stream. {string.Join(',', counts)}");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
