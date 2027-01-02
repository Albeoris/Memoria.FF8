using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeWhirlsandTests
{
    public static void Run()
    {
        CheckSequence();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII Whirlsand. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        NativeSceneEffectTests.CheckInstalled(installation, 0x95, null, 20, Age, [(982, 0x3C8), (983, 0x3C8), (982, 0x3C9), (983, 0x3C9)], [261, 383, 638], observe: Observe, restoreWhen: battle => battle.PrimaryEffects is { } primary && Age(primary) == 36, checkResult: battle => battle.ActorModelOutput(0) is { Visible: false, WorldRotation: null } && battle.Capture().Camera is { WhirlsandCamera: null, Scripts.ActiveAction: 0 });
    }

    private static void Observe(Ff7BattleSession battle)
    {
        if (battle.PrimaryEffects is not { } primary || Age(primary) != 34)
        {
            return;
        }
        Ff7BattleCameraPresentation camera = battle.Capture().Camera!;
        Check(camera.Output is { Position.X: -3083, Position.Y: -6934, Position.Z: 7800, Focus.Y: 16, Focus.Z: -1016 }, $"Whirlsand changed its camera. {camera.Output}");
        Check(battle.ActorModelOutput(0) is { WorldRotation: not null, ShadowSuppressed: true }, "Whirlsand did not apply the actor rotation.");
    }

    private static int? Age(Ff7BattlePrimaryState state)
    {
        return state.Slots.OfType<Ff7BattlePrimaryWhirlsandController>().SingleOrDefault()?.Age - 1;
    }

    private static void CheckSequence()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattleActorModelModifiers[] actors = [new(), new(), new()];
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => new(0, 512, 0), _ => 510, random.NextCrt, ActorModel: slot => actors[slot])
        {
            ModelMask = 7,
            ActorRoot = slot => new(-680 + 680 * slot, 0, -3450),
            ShadowParameters = _ => new(4000, 4000, -1)
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleWhirlsand(new(), 1, context);
        int surfaces = 0;
        int dust = 0;
        int shadows = 0;
        for (int tick = 0; tick <= 139; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 139) && state.ImpactTargets == (tick == 20 ? 1 : 0), $"Whirlsand changed the contact or camera lifetime at {tick}.");
            Check(state.ClearCameraActiveAction == (tick == 125), "Whirlsand changed its camera release.");
            Check(state.PositionedSounds.Count == (tick == 5 ? 3 : 0) && state.PositionedSounds.All(sound => sound is { Actor: -1, FallbackPan: 64, PlayCached: true }), "Whirlsand changed its cached sounds.");
            foreach (var write in state.ActorWrites)
            {
                actors[write.Target] = write.Modifiers!;
                if (write.Target != 0)
                {
                    continue;
                }
                bool valid = tick switch
                {
                    20 => write is { WorldX: -680, WorldY: 565, WorldZ: -3450, Modifiers.WorldRotation.Y: 768 },
                    34 => write is { WorldX: -1430, WorldY: 996, WorldZ: -2700, Modifiers.WorldRotation.Y: 4352 },
                    94 => write is { WorldX: 35, WorldY: 998, WorldZ: -2054, Modifiers.WorldRotation.Y: 19712, Modifiers.Transparency: 3822 },
                    95 => write is { WorldX: -680, WorldY: 0, WorldZ: -3450, Modifiers.WorldRotation: null, Modifiers.Visible: false },
                    _ => true
                };
                Check(valid, $"Whirlsand changed the actor pose at {tick}. {write}");
            }
            foreach (var draw in state.Draws)
            {
                if (draw is Ff7BattlePrimaryWhirlsandSurfaceDraw)
                {
                    surfaces++;
                }
                else if (draw is Ff7BattlePrimaryWhirlsandDustDraw grain)
                {
                    if (++dust == 1)
                    {
                        Check(tick == 16 && grain is { Position.X: -44, Position.Y: 574, Position.Z: -2819, Red: 128, Blue: 64, Additive: false }, $"Whirlsand changed the first grain. {grain}");
                    }
                    if (dust == 3615)
                    {
                        Check(tick == 129 && grain is { Position.X: -1031, Position.Y: -1470, Position.Z: -2540, Red: 26, Blue: 13, Additive: true }, $"Whirlsand changed the last grain. {grain}");
                    }
                }
                else if (draw is Ff7BattlePrimaryWhirlsandShadowDraw)
                {
                    shadows++;
                }
            }
        }
        Check(actors[0] is { Visible: false, ShadowSuppressed: true } && actors[1] == new Ff7BattleActorModelModifiers() && actors[2] == actors[1], "Whirlsand changed an unaffected actor.");
        Check(surfaces == 360 && shadows == 327 && dust == 3615 && random.Capture().CrtSeed == 0x51B1EFA5, $"Whirlsand changed packet counts or the random stream. {surfaces}, {shadows}, {dust}.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
