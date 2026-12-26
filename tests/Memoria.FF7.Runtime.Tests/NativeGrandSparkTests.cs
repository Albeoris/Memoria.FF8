using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeGrandSparkTests
{
    public static void Run()
    {
        CheckSequence(swamp: false);
        CheckSequence(swamp: true);
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed Grand Spark. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        CheckSwampShardPalette(installation);
        NativeSceneEffectTests.CheckInstalled(installation, 0x18, 371, 12, Age, [(472, 0x1BC)], checkResult: battle => battle.Actors[0].Actor is { HitPoints: 9988, Statuses: 0x4000000 }, fixedPan: 64, restoreWhen: AtExplosion);
        NativeSceneEffectTests.CheckInstalled(installation, 0x18, 371, 12, Age, [(473, 0x1BC)], checkResult: battle => battle.LastHit is { AttackId: 0x1BC, Damage.Missed: true } && battle.Actors[0].Actor.HitPoints == 9999, fixedPan: 64, restoreWhen: AtExplosion);
        NativeSceneEffectTests.CheckInstalled(installation, 0x42, null, 12, Age, [(75, 0x1CD), (76, 0x1CD), (81, 0x1CD), (299, 0x1CD)], restoreWhen: AtExplosion);
        NativeSceneEffectTests.CheckInstalled(installation, 0x42, null, 12, Age, [(539, 0x1CD), (807, 0x1CD)], sourceSlot: 5, restoreWhen: AtExplosion);
        NativeSceneEffectTests.CheckInstalled(installation, 0x42, null, 12, Age, [(818, 0x1CD), (840, 0x1CD)], sourceSlot: 6, restoreWhen: AtExplosion);
    }

    private static void CheckSwampShardPalette(Ff7Installation installation)
    {
        const string directory = "ff7/data/battle/special/geki1/";
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        PcTexture texture = archive.ReadTexture(archive.Find(directory + "geki00.tex").Single());
        IReadOnlyList<IReadOnlyList<BattleBillboardQuad>> frames = BattleBillboard.Read(archive.ReadEntry(archive.Find(directory + "hahen1.s").Single()));
        int first = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(texture.Header.Span[0xE0..]);
        Check(first == 480 && frames.Count == 20 && frames.All(frame => (frame.Single().Clut >> 6) - first == 1), "Swamp Shoot changed the fragment palette mapping.");
        Check(texture.Palettes.Count == 3 && texture.Palettes[1].All(color => color == 0) && texture.Palettes[0].Any(color => color != 0), "Swamp Shoot no longer selects a fully transparent palette for its shards.");
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryGrandSparkController>().SingleOrDefault()?.Age - 1;

    private static bool AtExplosion(Ff7BattleSession battle) => battle.PrimaryEffects is { } primary && Age(primary) == 10;

    private static void CheckSequence(bool swamp)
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
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleGrandSpark(new(), 4, 1, owner: 8, swamp: swamp);
        Ff7BattleSecondaryState secondary = new();
        int models = 0;
        int shards = 0;
        int impacts = 0;
        int smoke = 0;
        for (int tick = 0; tick < 40; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(8) == (tick < (swamp ? 34 : 39)) && state.ImpactTargets == (tick == 12 ? 1 : 0), $"Grand Spark changed owner or contact at {tick}.");
            bool shake = tick is >= 7 and <= 13;
            Check(state.CameraFocusYDelta == (shake ? 32 - (tick & 1) * 64 : 0) && state.SecondaryCallbacks.Count == (shake ? 2 : 0), $"Grand Spark changed camera motion or burst count at {tick}.");
            secondary = Ff7BattleSecondaryEffects.ScheduleCallbacks(secondary, state.SecondaryCallbacks);
            secondary = Ff7BattleSecondaryEffects.Advance(secondary, (_, _, _) => throw new InvalidOperationException(), _ => default, random.NextCrt);
            impacts += secondary.Billboards.Count;
            Ff7BattlePrimaryGrandSparkModelDraw[] meshes = state.Draws.OfType<Ff7BattlePrimaryGrandSparkModelDraw>().ToArray();
            Ff7BattlePrimaryGrandSparkSpriteDraw[] sprites = state.Draws.OfType<Ff7BattlePrimaryGrandSparkSpriteDraw>().Where(sprite => !sprite.Smoke).ToArray();
            Ff7BattlePrimaryGrandSparkSpriteDraw[] puffs = state.Draws.OfType<Ff7BattlePrimaryGrandSparkSpriteDraw>().Where(sprite => sprite.Smoke).ToArray();
            Check(meshes.All(model => model.Swamp == swamp) && sprites.All(sprite => sprite.Swamp == swamp) && puffs.All(sprite => sprite.Swamp), "Grand Spark used another effect's resources.");
            smoke += puffs.Length;
            models += meshes.Length;
            shards += sprites.Length;
            if (swamp)
            {
                Check(!state.Draws.OfType<Ff7BattlePrimaryGrandSparkFlashDraw>().Any() && !meshes.Any(mesh => mesh.Blast), "Swamp Shoot used the Grand Spark blast or flash.");
            }
            else if (tick < 30)
            {
                int red = tick < 16 ? tick * 4 : (31 - tick) * 4;
                Check(state.Draws.OfType<Ff7BattlePrimaryGrandSparkFlashDraw>().Single().Red == red, $"Grand Spark changed the red flash at {tick}.");
            }
            Check(state.PositionedSounds.Count == (tick == 10 || tick == 0 && !swamp ? 1 : 0), $"Grand Spark changed sound timing at {tick}.");
            if (tick == 0)
            {
                if (swamp)
                {
                    Check(puffs.Single() is { Frame: 0, Position: { X: 80, Y: 0, Z: 339 } }, "Swamp Shoot lost the first smoke frame.");
                }
                else
                {
                    Check(state.PositionedSounds.Single() is { Sound: 371, Channel: 1, FallbackPan: 64, Actor: -1 }, "Grand Spark lost the launch sound.");
                }
                Check(meshes.Single() is { Alpha: 192, Position: { X: 100, Y: 0, Z: 300 } } && sprites.Single() is { Frame: 18, Position: { X: 280, Y: 0, Z: 70 } }, "Grand Spark changed its initial trail step.");
                Check(state.Slots.OfType<Ff7BattlePrimaryGrandSparkSmoke>().Single().Position is { X: 80, Y: 0, Z: 339 }, "Grand Spark skipped the untextured smoke callback.");
            }
            if (tick == 1)
            {
                Check(sprites[0] is { Roll: 512, Position: { X: 379, Y: -167, Z: 76 } }, $"Grand Spark changed the first fragment. {sprites[0]}");
            }
            if (tick == 7)
            {
                Ff7BattleBillboardBank expected = swamp ? Ff7BattleBillboardBank.SwampShoot : Ff7BattleBillboardBank.GrandSpark;
                Check(secondary.Billboards.All(draw => draw.Bank == expected) && secondary.Billboards[0].Resource == (swamp ? 1 : 2) && secondary.Billboards[1].Resource == (swamp ? 2 : 3), "Grand Spark chose the wrong secondary textures.");
                Check(secondary.Billboards[0].Position is { X: 2012, Y: -483, Z: -1501 } && secondary.Billboards[1].Position is { X: 2135, Y: -856, Z: -1297 }, "Grand Spark changed the secondary impact order.");
                Check(meshes[0] is { Position.X: 820, Basis.Right: { X: 3155, Y: 0, Z: -4031 } }, $"Grand Spark changed the trail matrix. {meshes[0]}");
            }
            if (tick == 10)
            {
                Check(state.PositionedSounds.Single() is { Channel: 2, FallbackPan: 64, Actor: -1 } sound && sound.Sound == (swamp ? 20 : 250), "Grand Spark lost the explosion sound.");
                Check((swamp || meshes.Single(model => model.Blast) is { Position: { X: 1900, Y: 0, Z: -2000 }, Alpha: 255 }) && sprites.Length == 19 && sprites[0].Brightness == 160, "Grand Spark changed explosion timing.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 39 && !swamp)
            {
                Check(meshes.Single() is { Blast: true, Alpha: 24, Basis.Right: { X: -18860, Y: 0, Z: -5722 } }, $"Grand Spark changed the blast matrix. {meshes.Single()}");
            }
        }
        Check(calls == 2 && models == (swamp ? 48 : 78) && shards == 300 && smoke == (swamp ? 96 : 0) && impacts == 140 && state.GrandSpark?.Red == (swamp ? 0 : 4) && random.Capture().CrtSeed == 0x2FFF3ADF, "Grand Spark changed its final packet count, shared flash or random state.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
