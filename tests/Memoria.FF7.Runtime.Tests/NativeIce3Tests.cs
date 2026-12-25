using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeIce3Tests
{
    public static void Run()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(root))
        {
            Ff7Installation installation = Ff7Installation.Discover(root);
            Ff7BattleIce3Geometry geometry = Ff7PcExecutableData.LoadBattleIce3Geometry(installation);
            Ff7BattleIce3Tables tables = Ff7PcExecutableData.LoadBattleIce3Tables(installation);
            Check(geometry.Faces.Length == 256 && tables.FaceCount == 256 && geometry.QuarterSine[1024] == 4096, "Ice3 geometry and angle tables changed.");
            Ff7BattleIce3Face first = geometry.Faces[0];
            Check(first.Center == new Vector3(597, -305, -597) && first.Normal == new Vector3(2892, -206, -2892) && first.Delay == 7, $"Ice3 shard center, normal or timing changed. {first}");
            CheckSequence(tables, false);
            CheckSequence(tables, true);
        }
        NativeSharedEffectTests.CheckMagic(0x20, (ushort?)null, 121, 41, Age, CheckFrame, finish: CheckDamage, verifyPointSounds: true);
        NativeSharedEffectTests.CheckItem(0x21, 163, 54, Age, CheckFrame, finish: CheckDamage);
    }

    private static int? Age(Ff7BattlePrimaryState primary)
    {
        if (primary.Slots.OfType<Ff7BattlePrimaryIce3Intro>().SingleOrDefault() is { } intro)
        {
            return intro.Age - 1;
        }
        if (primary.Slots.OfType<Ff7BattlePrimaryIce3Controller>().SingleOrDefault() is { } controller)
        {
            return controller.Age - 1;
        }
        if (primary.Slots.OfType<Ff7BattlePrimaryIce3Crystal>().SingleOrDefault() is { } crystal)
        {
            return (crystal.Multiple ? 46 : 26) + crystal.Age - 1;
        }
        return null;
    }

    private static void CheckFrame(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (state.ImpactTargets != 0)
        {
            Ff7BattlePrimaryIce3ShardsDraw shards = state.Draws.OfType<Ff7BattlePrimaryIce3ShardsDraw>().Single();
            Check(shards.Multiple
                ? shards is { Frame: 6, Seeds.Length: 512, Position.Y: -1280, Scale: 7340 }
                : shards is { Frame: 10, Seeds.Length: 256 }, "Ice3 changed crystal fracture at contact.");
        }
    }

    private static void CheckDamage(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        foreach (Ff7BattleActorState actor in battle.Actors)
        {
            int slot = actor.Actor.Slot;
            if (slot >= 4)
            {
                uint original = initial.Actors.Single(value => value.Actor.Slot == slot).Actor.HitPoints;
                Check((actor.Actor.HitPoints < original) == ((targets & 1 << slot) != 0), $"Ice3 did not preserve the damage mask {targets:X} at slot {slot}.");
            }
        }
    }

    private static void CheckSequence(Ff7BattleIce3Tables tables, bool multiple)
    {
        ushort mask = multiple ? (ushort)0x30 : (ushort)0x10;
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 490, random.NextCrt, JointPoint: (slot, selector) => !multiple && slot == 4 && selector == 0 ? new Vector3(500, -300, 7400) : throw new InvalidOperationException())
        {
            BaseCollisionRadius = _ => 510,
            TargetMaskCenter = targets => targets == mask ? new Vector3(500, 0, 7400) : throw new InvalidOperationException(),
            Ice3Tables = () => tables
        };
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleIce3(new(), mask, owner: 5);
        int last = multiple ? 81 : 60;
        int offset = multiple ? 20 : 0;
        int spires = 0;
        int crystals = 0;
        int clouds = 0;
        int shards = 0;
        int sounds = 0;
        for (int tick = 0; tick <= last; tick++)
        {
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            Check(primary.HasCallbacks == (tick < last), $"Ice3 did not complete on pass {last}.");
            Check(primary.ImpactTargets == (tick == (multiple ? 54 : 41) ? mask : 0), "Ice3 changed contact timing or mask.");
            int fade = tick < 10 ? tick * 204 : Math.Clamp(2048 - (tick - offset - 49) * 204, 0, 2048);
            Check(primary.StageTransparency == (tick >= last - 1 ? 0 : fade), $"Ice3 changed the stage fade at {tick}.");
            int? flash = (tick - offset) switch
            {
                24 or 25 => 255,
                26 => 192,
                27 => 128,
                28 => 64,
                29 => 0,
                _ => null
            };
            Check(primary.Draws.OfType<Ff7BattlePrimaryMindblowPulseDraw>().SingleOrDefault()?.Brightness == flash, "Ice3 changed the full-screen flash.");
            foreach (Ff7BattlePrimaryPositionedSound sound in primary.PositionedSounds)
            {
                Check(sound.Point is { X: 500, Y: 0, Z: 7400 } && (multiple && tick == 0
                    ? sound is { Sound: 163, Channel: 2, PlayCached: false }
                    : tick == offset && sound is { Sound: 121, Channel: 1 } && sound.PlayCached != multiple), "Ice3 sound timing, channel or cache changed.");
                sounds++;
            }
            foreach (Ff7BattlePrimaryDraw draw in primary.Draws)
            {
                Check(draw.Owner == 5, "Ice3 lost its draw owner.");
                switch (draw)
                {
                    case Ff7BattlePrimaryIce3ModelDraw { Resource: 0 }:
                        spires++;
                        break;
                    case Ff7BattlePrimaryIce3ModelDraw { Resource: 1 }:
                        crystals++;
                        break;
                    case Ff7BattlePrimaryIce3CloudDraw ribbon:
                        clouds += ribbon.Segments * 2;
                        break;
                    case Ff7BattlePrimaryIce3ShardsDraw:
                        shards++;
                        break;
                }
            }
            if (!multiple && tick == 1)
            {
                Ff7BattlePrimaryIce3ModelDraw first = primary.Draws.OfType<Ff7BattlePrimaryIce3ModelDraw>().First();
                Check(first is { Position: { X: 500, Y: -4662, Z: 7400 }, Basis.Right: { X: 2318, Z: -960 }, Weight: 255 }, $"Ice3 changed the first spire. {first}");
            }
            if (tick == offset + 10)
            {
                primary = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(primary))!;
            }
        }
        Check(spires == (multiple ? 536 : 535) && crystals == (multiple ? 2 : 11) && clouds == (multiple ? 16908 : 0) && shards == (multiple ? 33 : 23), $"Ice3 changed its visible sequence. Spires {spires}, crystals {crystals}, cloud quads {clouds}, shards {shards}.");
        Check(sounds == (multiple ? 2 : 1), "Ice3 missed a sound.");
        Check(random.Capture().CrtSeed == (multiple ? 0xF020C4B5u : 0x7AC2B7B5u), "Ice3 changed its visual CRT stream.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
