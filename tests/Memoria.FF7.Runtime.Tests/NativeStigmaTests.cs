using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeStigmaTests
{
    public static void Run()
    {
        CheckYaw();
        CheckSequence();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII Stigma. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        (int FormationId, ushort AttackId)[] attacks = [(912, 0x3AF), (912, 0x3B2), (916, 0x3AF), (916, 0x3B2), (920, 0x3AF), (920, 0x3B2), (928, 0x3AF), (928, 0x3B2), (932, 0x3AF), (932, 0x3B2), (936, 0x3AF), (936, 0x3B2)];
        NativeSceneEffectTests.CheckInstalled(Ff7Installation.Discover(root), 0x8E, 317, 180, Age, attacks, maxTicks: 2400, observe: CheckCamera, fixedPan: 64, restoreWhen: RestoreDuringTurn);
    }

    private static bool RestoreDuringTurn(Ff7BattleSession battle)
    {
        if (battle.Formation.FormationId is 912 or 932)
        {
            return battle.PrimaryEffects is { } primary && Age(primary) == 90;
        }
        if (battle.Action?.Pose is not { ClipIndex: >= 0 })
        {
            return false;
        }
        Ff7BattleActorStepMotion? yaw = battle.Capture().ActorMotion?.StepSlots.SingleOrDefault(step => step is { RotateYaw: true });
        if (yaw is not { Remaining: 65 })
        {
            return false;
        }
        int direction = battle.Formation.FormationId is 916 or 936 ? -1 : 1;
        int start = Ff7BattlePlacementTables.EnemyYaw(battle.Layout, battle.VisualPlacement(4).Position);
        Check(yaw.Step == direction * 8 && battle.VisualPlacement(4).Yaw == ((start + direction * 40) & 4095), "Stigma changed the first five signed turns.");
        return true;
    }

    private static void CheckYaw()
    {
        byte[] script = [0x94, 0xFE, 0xFF, 0x07, 0x00, 4, 0, 0xEE];
        IReadOnlyList<BattleActionInstruction> decoded = BattleActionInstructions.ReadUntilIdle(script, 1);
        Check(decoded.Count == 3 && decoded[0].Operands.Length == 5 && decoded[1].Offset == 6, "Actor yaw changed the next clip offset.");
        Ff7BattleActorMotionState state = Ff7BattleActorMotionEffects.ScheduleVertical(new(), 1, 120, 4);
        state = Ff7BattleActorMotionEffects.ScheduleYaw(state, 4, -2, 7, 4);
        state = Ff7BattleActorMotionEffects.ScheduleYaw(state, 4, short.MaxValue, short.MinValue, 4);
        for (int tick = 0; tick <= 4; tick++)
        {
            state = Ff7BattleActorMotionEffects.Advance(state, _ => new(), new(0, new short[15]), _ => 1);
            if (tick == 1)
            {
                state = JsonSerializer.Deserialize<Ff7BattleActorMotionState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick < 4)
            {
                Check(state.ActorWrites is [{ WorldY: 31 }, { Target: 4, YawDelta: 2 }, { Target: 4, YawDelta: -16383 }], "Actor yaw changed signed division or shared callback order.");
            }
            else
            {
                Check(state.ActorWrites.Count == 0 && state.StepSlots.All(step => step is null), "Actor yaw changed its zero-remaining retirement pass.");
            }
        }
    }

    private static int? Age(Ff7BattlePrimaryState primary)
    {
        return primary.Slots.OfType<Ff7BattlePrimaryStigmaCamera>().SingleOrDefault()?.Age - 1;
    }

    private static void CheckCamera(Ff7BattleSession battle)
    {
        if (battle.PrimaryEffects is not { } primary || Age(primary) is not int age || age < 0)
        {
            return;
        }
        SceneCameraPlacement camera = battle.CameraOutput;
        if (age < 70)
        {
            int offset = (age & 1) == 0 ? -age / 2 : (age + 1) / 2;
            Check(camera.Position.Y == -2000 + offset && camera.Focus.Y == -1000 + offset, $"Stigma changed camera shake at {age}.");
        }
        if (age is 85 or 94 or 129 or 208)
        {
            Vector3 expected = age switch
            {
                85 => new(4392, -1897, 11382),
                94 => new(7880, -1000, 5936),
                _ => new(8000, -1000, 1000)
            };
            Check(camera.Position == expected, $"Stigma changed the camera orbit at {age}. {camera}");
        }
    }

    private static void CheckSequence()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 510, random.NextCrt, JointPoint: (slot, selector) => slot == 0 && selector == 15 ? new(-500, -200, 6200) : throw new InvalidOperationException());
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleStigma(new(), 0, 0x30, context, 5);
        int[] counts = new int[11];
        for (int tick = 0; tick <= 209; tick++)
        {
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            Check(primary.HasCallbacks == (tick < 209), "Stigma changed its camera lifetime.");
            Check(primary.ImpactTargets == (tick == 180 ? 0x30 : 0), "Stigma changed its group impact.");
            Ff7BattlePrimaryPositionedSound[] sounds = tick switch
            {
                0 => [new(317, -1, 64)],
                70 => [new(386, -1, 64), new(577, -1, 64, 2)],
                130 => [new(318, -1, 64, 3)],
                199 => [new(0, -1, 64)],
                _ => []
            };
            Check(primary.PositionedSounds.SequenceEqual(sounds), "Stigma changed its sound channels.");
            foreach (Ff7BattlePrimaryDraw draw in primary.Draws)
            {
                Check(draw.Owner == 5, "Stigma lost the source effect owner.");
                Ff7BattleStigmaPart part = draw switch
                {
                    Ff7BattlePrimaryStigmaSpriteDraw sprite => sprite.Part,
                    Ff7BattlePrimaryStigmaModelDraw mesh => mesh.Part,
                    _ => throw new InvalidDataException("Stigma emitted an unexpected packet.")
                };
                counts[(int)part]++;
            }
            if (tick == 0)
            {
                Check(Sprite(Ff7BattleStigmaPart.Vortex).Position == new Ff7BattleBraverPoint(-1465, -400, 6260), "Stigma changed its smoke vortex.");
                Check(Sprite(Ff7BattleStigmaPart.Spark).Position == new Ff7BattleBraverPoint(-310, -2900, 7470), "Stigma changed its first converging spark.");
            }
            if (tick == 110)
            {
                Check(Sprite(Ff7BattleStigmaPart.Smoke).Position == new Ff7BattleBraverPoint(2000, -50, 6401), "Stigma changed its beam trail.");
            }
            if (tick == 143)
            {
                primary = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(primary))!;
            }
            if (tick == 189)
            {
                Ff7BattlePrimaryStigmaModelDraw pulse = primary.Draws.OfType<Ff7BattlePrimaryStigmaModelDraw>().Last();
                Check(pulse is { Position.Z: 5487, Scale: 288, Basis.Right.X: -288, Basis.Up.Z: -20480 }, $"Stigma changed its last pulse. {pulse}");
            }
            Ff7BattlePrimaryStigmaSpriteDraw Sprite(Ff7BattleStigmaPart part) => primary.Draws.OfType<Ff7BattlePrimaryStigmaSpriteDraw>().First(draw => draw.Part == part);
        }
        Check(counts.SequenceEqual([20, 120, 110, 60, 1200, 216, 152, 700, 510, 1020, 60]) && random.Capture().CrtSeed == 0xD65AD6B1, $"Stigma changed packet counts or random stream. {string.Join(',', counts)}");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
