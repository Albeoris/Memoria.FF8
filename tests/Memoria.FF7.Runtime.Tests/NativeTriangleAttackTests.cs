using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeTriangleAttackTests
{
    public static void Run()
    {
        CheckSequence();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed Triangle Attack. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        NativeSceneEffectTests.CheckInstalled(installation, 0x27, 255, 63, Age, [(890, 0x345), (890, 0x346), (890, 0x347)], sourcePan: true, restoreWhen: battle => battle.PrimaryEffects is { } primary && Age(primary) == 46);
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryTriangleAttackController>().SingleOrDefault()?.Age - 1;

    private static void CheckSequence()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Vector3 Joint(int slot, int selector)
        {
            Check(selector == 0 && slot is 0 or 4, "Triangle Attack sampled the wrong joint.");
            return slot == 4 ? new(-500, -200, 6200) : new(500, -300, 7400);
        }
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 999, random.NextCrt, JointPoint: Joint);
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleTriangleAttack(new(), 4, 1, 5);
        Ff7BattleSecondaryState secondary = new();
        int[] models = new int[13];
        int sparks = 0;
        int sprites = 0;
        for (int tick = 0; tick <= 88; tick++)
        {
            secondary = Ff7BattleSecondaryEffects.Advance(secondary, context.ActorPoint, context.ActorRotation, random.NextCrt);
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            Check(primary.HasOwner(5) == (tick < 79) && primary.ImpactTargets == (tick == 63 ? 1 : 0), $"Triangle Attack changed contact or retirement at {tick}.");
            Check(tick == 63 ? primary.PositionedSounds is [{ Actor: 0, Sound: 149 }] : primary.PositionedSounds.Count == 0, "Triangle Attack changed the contact sound.");
            Ff7BattlePrimaryTriangleAttackModelDraw[] meshes = primary.Draws.OfType<Ff7BattlePrimaryTriangleAttackModelDraw>().ToArray();
            foreach (Ff7BattlePrimaryTriangleAttackModelDraw mesh in meshes)
            {
                models[mesh.Model]++;
            }
            Ff7BattlePrimaryTriangleAttackSpriteDraw[] frames = primary.Draws.OfType<Ff7BattlePrimaryTriangleAttackSpriteDraw>().ToArray();
            sprites += frames.Length;
            if (tick == 20)
            {
                Check(meshes is [{ Model: 2, Weight: 240 }, { Model: 6, Weight: 239 }, ..] && meshes[0].Position == new Ff7BattleBraverPoint(500, -2000, 7400), "Triangle Attack changed its rising phase.");
                Check(meshes[0].Basis.Right == new Ff7BattleBraverPoint(-13650, 0, 20430) && meshes[^1].Basis.Right == new Ff7BattleBraverPoint(-2988, -17676, -16788), $"Triangle Attack changed the tilted faces. {meshes[0].Basis} {meshes[^1].Basis}");
            }
            if (tick == 39)
            {
                Check(meshes[^1] is { Model: 10, Position.Y: 0, Weight: 8 } && meshes[^1].Basis.Right == new Ff7BattleBraverPoint(20380, 0, 2005), $"Triangle Attack lost its second electrical ring. {meshes[^1]}");
                Check(frames is [{ Resource: 20, Frame: 1, Scale: 2552 }], "Triangle Attack lost its pulsing glow.");
                Check(secondary.Billboards is [{ Resource: 19, Frame: 0, Roll: 621 }], "Triangle Attack changed its first rotated secondary.");
            }
            if (tick == 46)
            {
                primary = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(primary))!;
                secondary = JsonSerializer.Deserialize<Ff7BattleSecondaryState>(JsonSerializer.SerializeToUtf8Bytes(secondary))!;
            }
            if (tick == 59)
            {
                Check(frames is [{ Scale: 8192, Brightness: 192, Position: { X: 492, Y: -218, Z: 7121 } }, { Resource: 17, Brightness: 128, Position: { X: 218, Y: -405, Z: 7247 } }, { Resource: 17 }], "Triangle Attack changed the close and scattered hits.");
            }
            if (tick == 63)
            {
                Check(meshes is [{ Model: 8, Weight: 207, Basis.Right.X: 3848 }] && primary.StageTransparency == 4095 && (primary.StageRed, primary.StageGreen, primary.StageBlue) == (32, 32, 32), "Triangle Attack changed the final light or arena fade.");
            }
            sparks += secondary.Billboards.Count;
            secondary = Ff7BattleSecondaryEffects.ScheduleCallbacks(secondary, primary.SecondaryCallbacks);
        }
        Check(models.SequenceEqual([7, 4, 7, 5, 6, 4, 33, 132, 16, 10, 10, 10, 10]) && sparks == 168 && sprites == 132, $"Triangle Attack changed its drawing totals. {string.Join(',', models)} {sparks} {sprites}");
        Check(random.Capture().CrtSeed == 0x07323F41 && !primary.HasCallbacks && primary.StageTransparency == 0 && primary.TriangleLevels is { Faces: 60, Electricity: 1 }, "Triangle Attack changed random consumption or final state.");
        primary = Ff7BattlePrimaryEffects.ScheduleTriangleAttack(primary, 4, 1);
        primary = Ff7BattlePrimaryEffects.Advance(primary, context);
        Check(primary.Draws[0] is Ff7BattlePrimaryTriangleAttackModelDraw { Weight: 120 }, "Triangle Attack lost the retained face strength.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
