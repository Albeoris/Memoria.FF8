using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeGrandSparkTests
{
    public static void Run()
    {
        CheckSequence();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed Grand Spark. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        NativeSceneEffectTests.CheckInstalled(installation, 0x42, null, 12, Age, [(75, 0x1CD), (76, 0x1CD), (81, 0x1CD), (299, 0x1CD)], restoreWhen: AtExplosion);
        NativeSceneEffectTests.CheckInstalled(installation, 0x42, null, 12, Age, [(539, 0x1CD), (807, 0x1CD)], sourceSlot: 5, restoreWhen: AtExplosion);
        NativeSceneEffectTests.CheckInstalled(installation, 0x42, null, 12, Age, [(818, 0x1CD), (840, 0x1CD)], sourceSlot: 6, restoreWhen: AtExplosion);
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryGrandSparkController>().SingleOrDefault()?.Age - 1;

    private static bool AtExplosion(Ff7BattleSession battle) => battle.PrimaryEffects is { } primary && Age(primary) == 10;

    private static void CheckSequence()
    {
        int calls = 0;
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Vector3 Joint(int slot, int joint)
        {
            calls++;
            Check(slot is 4 or 0 && joint == 0, "Grand Spark sampled the wrong joint.");
            return slot == 4 ? new(100, -800, 300) : new(1900, -350, -2000);
        }
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 999, random.NextCrt, JointPoint: Joint);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleGrandSpark(new(), 4, 1, owner: 8);
        Ff7BattleSecondaryState secondary = new();
        int models = 0;
        int shards = 0;
        int impacts = 0;
        for (int tick = 0; tick < 40; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(8) == (tick < 39) && state.ImpactTargets == (tick == 12 ? 1 : 0), $"Grand Spark changed owner or contact at {tick}.");
            bool shake = tick is >= 7 and <= 13;
            Check(state.CameraFocusYDelta == (shake ? 32 - (tick & 1) * 64 : 0) && state.SecondaryCallbacks.Count == (shake ? 2 : 0), $"Grand Spark changed camera motion or burst count at {tick}.");
            secondary = Ff7BattleSecondaryEffects.ScheduleCallbacks(secondary, state.SecondaryCallbacks);
            secondary = Ff7BattleSecondaryEffects.Advance(secondary, (_, _, _) => throw new InvalidOperationException(), _ => default, random.NextCrt);
            impacts += secondary.Billboards.Count;
            Ff7BattlePrimaryGrandSparkModelDraw[] meshes = state.Draws.OfType<Ff7BattlePrimaryGrandSparkModelDraw>().ToArray();
            Ff7BattlePrimaryGrandSparkSpriteDraw[] sprites = state.Draws.OfType<Ff7BattlePrimaryGrandSparkSpriteDraw>().ToArray();
            models += meshes.Length;
            shards += sprites.Length;
            if (tick < 30)
            {
                int red = tick < 16 ? tick * 4 : (31 - tick) * 4;
                Check(state.Draws.OfType<Ff7BattlePrimaryGrandSparkFlashDraw>().Single().Red == red, $"Grand Spark changed the red flash at {tick}.");
            }
            Check(state.PositionedSounds.Count == (tick is 0 or 10 ? 1 : 0), $"Grand Spark changed sound timing at {tick}.");
            if (tick == 0)
            {
                Check(state.PositionedSounds.Single() is { Sound: 371, Channel: 1, FallbackPan: 64, Actor: -1 }, "Grand Spark lost the launch sound.");
                Check(meshes.Single() is { Alpha: 192, Position: { X: 100, Y: 0, Z: 300 } } && sprites.Single() is { Frame: 18, Position: { X: 280, Y: 0, Z: 70 } }, "Grand Spark changed its initial trail step.");
                Check(state.Slots.OfType<Ff7BattlePrimaryGrandSparkSmoke>().Single().Position is { X: 80, Y: 0, Z: 339 }, "Grand Spark skipped the untextured smoke callback.");
            }
            if (tick == 1)
            {
                Check(sprites[0] is { Roll: 512, Position: { X: 379, Y: -167, Z: 76 } }, $"Grand Spark changed the first fragment. {sprites[0]}");
            }
            if (tick == 7)
            {
                Check(secondary.Billboards[0] is { Resource: 2, Position: { X: 2012, Y: -483, Z: -1501 } } && secondary.Billboards[1] is { Resource: 3, Position: { X: 2135, Y: -856, Z: -1297 } }, "Grand Spark changed the secondary impact order.");
                Check(meshes[0] is { Position.X: 820, Basis.Right: { X: 3155, Y: 0, Z: -4031 } }, $"Grand Spark changed the trail matrix. {meshes[0]}");
            }
            if (tick == 10)
            {
                Check(state.PositionedSounds.Single() is { Sound: 250, Channel: 2, FallbackPan: 64, Actor: -1 }, "Grand Spark lost the explosion sound.");
                Check(meshes.Single(model => model.Blast) is { Position: { X: 1900, Y: 0, Z: -2000 }, Alpha: 255 } && sprites.Length == 19 && sprites[0].Brightness == 160, "Grand Spark changed explosion timing.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 39)
            {
                Check(meshes.Single() is { Blast: true, Alpha: 24, Basis.Right: { X: -18860, Y: 0, Z: -5722 } }, $"Grand Spark changed the blast matrix. {meshes.Single()}");
            }
        }
        Check(calls == 2 && models == 78 && shards == 300 && impacts == 140 && state.GrandSpark?.Red == 4 && random.Capture().CrtSeed == 0x2FFF3ADF, "Grand Spark changed its final packet count, shared flash or random state.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
