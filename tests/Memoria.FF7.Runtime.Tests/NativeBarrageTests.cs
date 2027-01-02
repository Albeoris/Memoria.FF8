using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeBarrageTests
{
    public static void Run()
    {
        CheckSequence(true, 44, 1056, 0x65CAA750, 0x890165A7);
        CheckSequence(true, 44, 1056, 0x65CAA750, 0x6BB6D24B, cameraX: 150);
        CheckSequence(false, 53, 840, 0x32CFDA5F, 0x3365C178);
        CheckMine();
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")))
        {
            Console.WriteLine("SKIP installed FFVII explosive items. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }

        NativeSharedEffectTests.CheckItem(0x15, null, 37, Age, (_, state, age) =>
        {
            if (age == 2)
            {
                Check(state.Draws.OfType<Ff7BattlePrimaryWindCloudDraw>().Single().Shrapnel, "Shrapnel failed to start its moving explosions.");
            }
        });
        NativeSharedEffectTests.CheckItem(0x16, null, 44, Age, (_, state, age) =>
        {
            if (age == 2)
            {
                Check(state.Draws.OfType<Ff7BattlePrimaryBarrageDraw>().Select(draw => draw.Smoke).SequenceEqual([false, true]), "Right arm lost the smoke or the blast.");
            }
        });
        NativeSharedEffectTests.CheckItem(0x36, null, 35, MineAge, (_, state, age) =>
        {
            if (age == 20)
            {
                Check(state.Draws.OfType<Ff7BattlePrimaryBigBomberMeshDraw>().Count(draw => draw.Mine) == 9, "S-mine did not start a single explosion.");
            }
        });
        Ff7Installation installation = Ff7Installation.Discover(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")!);
        NativeSceneEffectTests.CheckInstalled(installation, 0x59, null, 35, MineAge, [(532, 0x202)], sourceSlot: 5);
        NativeSceneEffectTests.CheckInstalled(installation, 0x5D, null, 44, Age, [(485, 0x1D8)]);
        NativeSceneEffectTests.CheckInstalled(installation, 0x79, null, 37, Age, [(380, 0x13E)]);
    }

    private static int? MineAge(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryBigBomberController>().SingleOrDefault()?.Age - 1;

    private static void CheckMine()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 126, random.NextCrt, JointPoint: (slot, selector) => new(125 + 250 * slot, -700, 900 + selector));
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleBigBomber(new(), 0, 0x10, mine: true);
        int draws = 0;
        for (int tick = 0; tick <= 44; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            draws += state.Draws.Count;
            Check(state.HasCallbacks == (tick < 44) && state.ImpactTargets == (tick == 35 ? 0x10 : 0), $"Unexpected S-mine contact or release at {tick}.");
            if (tick == 0)
            {
                Check(state.PositionedSounds.Count == 1 && state.PositionedSounds[0] is { Sound: 20, Actor: 0 } && state.Draws.Count == 1 && state.Draws[0] is Ff7BattlePrimaryBigBomberSpriteDraw { Mine: true, Position.Z: 908, Angle: 2048 }, $"Wrong S-mine muzzle. Sounds {state.PositionedSounds.Count} draws {state.Draws.Count} first {state.Draws.FirstOrDefault()}.");
            }
            if (tick == 20)
            {
                Check(state.PositionedSounds.Single() is { Sound: 250, Actor: 4 } && state.Draws[0] is Ff7BattlePrimaryBigBomberSpriteDraw { Mine: true, Position: { X: 966, Y: 0, Z: 767 }, Frame: 1 }, "Incorrect S-mine burst.");
            }
        }
        Check(draws == 668 && random.Capture().CrtSeed == 0x5E9DAB94, "S-mine used the wrong particle count or CRT stream.");
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryBarrageController>().SingleOrDefault()?.Age - 1;

    private static void CheckSequence(bool shrapnel, int last, int count, uint finalSeed, uint trace, int cameraX = 0)
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 126, random.NextCrt)
        {
            TargetMaskCenter = _ => default,
            ScriptCamera = () => new(new(cameraX, -1100, -6500), default)
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleBarrage(new(), 0x30, shrapnel);
        int draws = 0;
        uint path = 0;
        for (int tick = 0; tick <= last; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < last), $"Incorrect release at {tick}.");
            Check(state.ImpactTargets == (tick == (shrapnel ? 37 : 44) ? 0x30 : 0), $"Unexpected explosion impact at {tick}.");
            bool sound = shrapnel ? tick is >= 4 and <= 32 && tick % 4 == 0 : tick is >= 2 and <= 36 && tick % 2 == 0;
            Check(state.PositionedSounds.Count == (sound ? 1 : 0) && (!sound || state.PositionedSounds[0].Sound == 124), $"Wrong explosion sound at {tick}.");
            foreach (Ff7BattlePrimaryDraw draw in state.Draws)
            {
                if (draw is Ff7BattlePrimaryWindCloudDraw cloud)
                {
                    Append(cloud.Sprites.A, cloud.Frame);
                    Append(cloud.Sprites.B, cloud.Frame);
                    Append(cloud.Sprites.C, cloud.Frame);
                    Append(cloud.Sprites.D, cloud.Frame);
                }
                else if (draw is Ff7BattlePrimaryBarrageDraw blast)
                {
                    Append(blast.Sprite, blast.Frame);
                }
            }

            void Append(Ff7BattleCloudSprite sprite, int frame)
            {
                draws++;
                unchecked
                {
                    path = path * 31 + (uint)tick;
                    path = path * 31 + (uint)sprite.X;
                    path = path * 31 + (uint)sprite.Y;
                    path = path * 31 + (uint)sprite.Z;
                    path = path * 31 + (uint)sprite.Scale;
                    path = path * 31 + (uint)frame;
                }
            }
        }
        Check(random.Capture().CrtSeed == finalSeed && draws == count && path == trace, $"Unexpected explosion sequence of {draws} sprites, path {path:X8}, seed {random.Capture().CrtSeed:X8}.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
