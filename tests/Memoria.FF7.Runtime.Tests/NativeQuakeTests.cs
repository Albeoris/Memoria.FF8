using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using System.Numerics;
using System.Text.Json;

internal static class NativeQuakeTests
{
    public static void Run()
    {
        VerifyTargets();
        VerifyGreaterQuake(false, false);
        VerifyGreaterQuake(false, true);
        NativeSharedEffectTests.CheckMagic(0x24, (ushort?)null, 71, 14, Age, CheckFrame, step: 1, finish: CheckDamage);
        NativeSharedEffectTests.CheckMagic(0x25, (ushort?)null, 64, 36, GreaterAge, CheckGreaterFrame, finish: CheckDamage, verifyPointSounds: true);
        NativeSharedEffectTests.CheckMagic(0x26, (ushort?)null, 88, 32, GreaterAge, CheckGreaterFrame, finish: CheckDamage, verifyPointSounds: true);
        NativeSharedEffectTests.CheckItem(0x24, 212, 63, GreaterAge, CheckGreaterFrame, finish: CheckDamage);
        NativeSharedEffectTests.CheckItem(0x25, 88, 38, GreaterAge, CheckGreaterFrame, finish: CheckDamage);
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(root))
        {
            Ff7Installation installation = Ff7Installation.Discover(root);
            Ff7BattleQuakeEmissionTables tables = Ff7PcExecutableData.LoadBattleQuakeEmissions(installation);
            VerifyGreaterQuake(true, false, tables);
            VerifyGreaterQuake(true, true, tables);
            VerifyTerrain(installation);
            NativeSceneEffectTests.CheckInstalled(installation, 0x86, 64, 36, GreaterAge, [(592, 0x24C), (626, 0x24C)]);
            NativeSceneEffectTests.CheckInstalled(installation, 0x87, 88, 32, GreaterAge, [(193, 0x280), (227, 0x1F0), (288, 0x315), (740, 0x2C6), (740, 0x2C7)]);
            NativeSceneEffectTests.CheckInstalled(installation, 0x87, 88, 32, GreaterAge, [(740, 0x2CD), (740, 0x2CE)], sourceSlot: 5);
            NativeSceneEffectTests.CheckInstalled(installation, 0x85, 71, 14, Age, [(108, 0x1FD), (264, 0x1FD)]);
            IReadOnlyList<Ff7BattleGunDust>? previous = null;
            int dustPackets = 0;
            NativeSceneEffectTests.CheckInstalled(installation, 0x85, 71, 14, Age, [(48, 0x1B1)], sourceSlot: 5, observe: battle =>
            {
                if (battle.SecondaryEffects is { Dust: { Count: > 0 } dust } && !ReferenceEquals(dust, previous))
                {
                    Check(dust.All(value => value.MinimumScale == value.MaximumScale && value.MinimumScale is 8192 or 12288 or 16384), "Sinking lost its authored dust scales.");
                    previous = dust;
                    dustPackets += dust.Count;
                }
            });
            Check(dustPackets == 18 * 8, $"Sinking produced {dustPackets} dust frames instead of 144.");
        }
    }

    private static void VerifyTerrain(Ff7Installation installation)
    {
        var second = Ff7PcExecutableData.LoadBattleQuakeTerrain(installation, false);
        var third = Ff7PcExecutableData.LoadBattleQuakeTerrain(installation, true);
        Check(second.Length == 96 && second.Count(value => value.Quad) == 80 && second[0].Center == new Vector3(367, 852, -245) && second[0].Delay == 1, "Quake2 fragment geometry changed.");
        Check(third.Length == 96 && third.Count(value => value.Quad) == 88 && third[0].Center == new Vector3(367, -3261, 152) && third[0].Delay == 2, "Quake3 triangle fragment geometry changed.");
        Check(third[8].Center == new Vector3(550, -1961, 228) && third[8].Delay == 4 && third[0].C.Position != third[0].C.Raised, "Quake3 quad delay or terrain morph changed.");
    }

    private static void VerifyGreaterQuake(bool third, bool multiple, Ff7BattleQuakeEmissionTables? tables = null)
    {
        int random = 0;
        ushort mask = multiple ? (ushort)0x30 : (ushort)0x10;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => ++random * 97 & 32767)
        {
            JointPoint = (target, joint) => !multiple && target == 4 && joint == 0 ? new(425, -825, -721) : throw new InvalidOperationException("Unexpected Quake joint."),
            BaseCollisionRadius = _ => 313,
            TargetMaskCenter = targets => targets == mask ? new(355, 0, -580) : throw new InvalidOperationException("Unexpected Quake target mask."),
            QuakeEmissionTables = () => tables ?? throw new InvalidOperationException("Unexpected Quake light table.")
        };
        Ff7BattlePrimaryState primary = third ? Ff7BattlePrimaryEffects.ScheduleQuake3(new(), mask, 7) : Ff7BattlePrimaryEffects.ScheduleQuake2(new(), mask, 7);
        int contact = third ? (multiple ? 38 : 32) : (multiple ? 63 : 36);
        int release = third ? (multiple ? 58 : 52) : (multiple ? 106 : 43);
        int start = third ? (multiple ? 12 : 8) : (multiple ? 31 : 18);
        int[] counts = new int[6];
        for (int tick = 0; tick <= release; tick++)
        {
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            Check(primary.HasCallbacks == (tick < release), $"Quake callback lifetime changed at {tick}.");
            Check(primary.ImpactTargets == (tick == contact ? mask : 0), $"Wrong Quake contact at {tick}.");
            if (tick == 0)
            {
                ushort[] sounds = third ? (multiple ? [88, 89] : [88]) : (multiple ? [212] : [64]);
                Check(primary.PositionedSounds.Select(value => value.Sound).SequenceEqual(sounds) && primary.PositionedSounds.All(value => value.Point is { X: 355, Y: 0, Z: -580 } && value.PlayCached == (third && multiple)), "Quake sound bank or pan origin changed.");
                Check(random == (third || multiple ? 96 : 0), "Quake consumed the wrong number of face seeds.");
            }
            else
            {
                Check(primary.PositionedSounds.Count == 0, "Quake repeated a launch sound.");
            }
            foreach (Ff7BattlePrimaryQuakeLayerDraw draw in primary.Draws)
            {
                Check(draw.Owner == 7 && draw.Third == third, "Quake lost layer ownership.");
                counts[(int)draw.Layer]++;
                if (draw.Layer == Ff7BattleQuakeLayer.Ground)
                {
                    Check(draw.Position == (multiple ? new Ff7BattleBraverPoint(355, 0, -580) : new Ff7BattleBraverPoint(425, 0, -721)), "Wrong Quake ground placement.");
                    if (tick == start + 12)
                    {
                        Check(draw.ScaleX == (third ? (multiple ? 5762 : 2305) : (multiple ? 2173 : 1151)), "Quake horizontal scale changed.");
                        Check(!third || draw.ScaleY == (multiple ? 2 : 1), "Quake3 height quantization changed.");
                    }
                }
                if (draw.Layer == Ff7BattleQuakeLayer.Fragments)
                {
                    Check(draw.Seeds.Length == 96 && draw.Seeds[0] == 97 && draw.Seeds[95] == 9312 && draw.Frame == tick - contact + (third ? 0 : 4), "Quake changed its retained fragment seeds or time base.");
                }
                if (draw.Layer == Ff7BattleQuakeLayer.Stone && counts[(int)draw.Layer] == 1)
                {
                    Ff7BattleBraverPoint expected = !third ? new(369, -3, -540) : multiple ? new(426, -3, -655) : new(445, -3, -711);
                    Check(tick == start && draw.Index == 160 && draw.ScaleX == (multiple ? 3413 : 2389) && draw.Position == expected, $"Unexpected first Quake stone {draw.Position}.");
                }
            }
            if (tick == start + 5)
            {
                primary = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(primary))!;
            }
        }
        int[] expectedCounts = third ? (multiple ? [204, 7, 13, 26, 20, 384] : [136, 0, 0, 24, 20, 288]) : (multiple ? [137, 12, 0, 32, 43, 736] : [67, 0, 0, 25, 0, 0]);
        Check(counts.SequenceEqual(expectedCounts), $"Quake layer counts changed to {string.Join(", ", counts)}.");
        Check(random == (third ? (multiple ? 348 : 288) : (multiple ? 579 : 0)), "Quake random stream consumption changed.");
    }

    private static int? GreaterAge(Ff7BattlePrimaryState primary)
    {
        foreach (Ff7BattlePrimaryCallback? slot in primary.Slots)
        {
            if (slot is Ff7BattlePrimaryQuakeLauncher launcher)
            {
                return launcher.Age - 1;
            }
            if (slot is Ff7BattlePrimaryQuakeTerrain terrain)
            {
                bool multiple = !BitOperations.IsPow2(terrain.Targets);
                int start = terrain.Third ? (multiple ? 12 : 8) : (multiple ? 31 : 18);
                return start + terrain.Age - 1;
            }
        }
        return null;
    }

    private static void CheckGreaterFrame(Ff7BattleSession battle, Ff7BattlePrimaryState primary, int age)
    {
        if (age == 1)
        {
            Check(primary.Draws.OfType<Ff7BattlePrimaryQuakeLayerDraw>().Any(draw => draw is { Layer: Ff7BattleQuakeLayer.Light, Angle: 256 }), "Quake omitted its first light.");
        }
        if (primary.ImpactTargets != 0)
        {
            Check(primary.Draws.OfType<Ff7BattlePrimaryQuakeLayerDraw>().Any(draw => draw.Layer == (age == 36 ? Ff7BattleQuakeLayer.Ground : Ff7BattleQuakeLayer.Fragments)), "Quake lost its ground at contact.");
        }
    }

    private static void VerifyTargets()
    {
        int joints = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => throw new InvalidOperationException())
        {
            JointPoint = (target, selector) =>
            {
                Check(selector == 0 && target == (joints++ == 0 ? 4 : 7), "Quake did not sample joint zero in target order.");
                return target == 4 ? new(425, -825, -721) : new(-50, -812, 721);
            },
            BaseCollisionRadius = target => target == 4 ? 313 : 3000
        };
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleQuake(new(), 0x90, owner: 9);
        Check(joints == 0 && primary.Slots[0] is Ff7BattlePrimaryResourceRelease, "Quake sampled a joint before the first primary pass.");
        ReadOnlySpan<int> scale = [0, 457, 914, 1372, 1829, 2286, 2744, 3201, 3659, 3659, 3659, 3659, 3659, 3659, 3659, 3201, 2744, 2286, 1829, 1372, 914, 457, 0];
        int packets = 0;
        for (int tick = 0; tick <= 24; tick++)
        {
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            Check(primary.HasCallbacks == (tick < 24), $"Quake release changed at {tick}.");
            Check(primary.ImpactTargets == (tick == 14 ? 0x10 : tick == 15 ? 0x80 : 0), $"Quake contacted the wrong target at {tick}.");
            foreach (Ff7BattlePrimaryQuakeDraw draw in primary.Draws)
            {
                Check(draw.Owner == 9 && draw.Position.Y == 0, "Quake draw lost its owner or ground level.");
                if (draw.Slot == 2)
                {
                    Check(draw.Position is { X: 425, Z: -721 } && draw.Scale == scale[tick], $"Quake scale changed at {tick}.");
                }
                else
                {
                    int age = tick - 1;
                    int distance = Math.Min(8, Math.Min(age, 22 - age)) * 237;
                    Check(draw.Slot == 3 && draw.Position is { X: -50, Z: 721 } && draw.Scale == (distance << 12) / 600, $"Quake did not clamp and truncate the large target's radius at {tick}.");
                }
                packets++;
            }
        }
        Check(joints == 2 && packets == 46, "Quake failed to drain all mesh submissions.");
    }

    private static int? Age(Ff7BattlePrimaryState primary) => primary.Slots.OfType<Ff7BattlePrimaryQuakeController>().FirstOrDefault()?.Age - 1;

    private static void CheckFrame(Ff7BattleSession battle, Ff7BattlePrimaryState primary, int age)
    {
        if (age == 8)
        {
            Check(primary.Draws[0] is Ff7BattlePrimaryQuakeDraw { Scale: > 0, Position.Y: 0 }, "Quake did not open its mesh at ground level.");
        }
    }

    private static void CheckDamage(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        foreach (Ff7BattleActorState actor in battle.Actors.Where(actor => (targets & 1 << actor.Actor.Slot) != 0))
        {
            uint before = initial.Actors.Single(value => value.Actor.Slot == actor.Actor.Slot).Actor.HitPoints;
            Check(actor.Actor.HitPoints < before, $"Quake did not damage target {actor.Actor.Slot}.");
        }
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
