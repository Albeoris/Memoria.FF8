using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeFire3Tests
{
    public static void Run()
    {
        CheckSequence(false);
        CheckSequence(true);
        NativeSharedEffectTests.CheckMagic(0x1D, (ushort?)null, 142, 29, Age, CheckSingle, finish: CheckDamage);
        NativeSharedEffectTests.CheckAll(0x1D, 169, 57, Age, CheckArea, finish: CheckDamage);
        NativeSharedEffectTests.CheckItem(0x1F, 169, 57, Age, CheckArea, finish: CheckDamage);
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(root))
        {
            Ff7BattleExplosionMesh mesh = Ff7PcExecutableData.LoadBattleFire3Explosion(Ff7Installation.Discover(root));
            Check(mesh.Vertices.Length == 113 && mesh.Vertices[0] == new Vector3(0, 227, -909), "Fire3 lost its explosion vertex bank.");
            Check(mesh.Faces.Length == 192 && mesh.Faces.Count(face => face.Quad) == 160 && mesh.Faces.Count(face => face.Textured) == 80, "Fire3 explosion face groups changed.");
            Check(mesh.Clut == 0x3FF0 && mesh.Faces[0].A is { Index: 14, U: 140, V: 139, Red: 128 } && mesh.Faces[80].C is { Index: 112, Red: 255, Green: 255, Blue: 255 }, "Fire3 corner color, UV or palette changed.");
        }
    }

    private static int? Age(Ff7BattlePrimaryState primary)
    {
        return primary.Slots.OfType<Ff7BattlePrimaryFire3Controller>().SingleOrDefault()?.Age - 1;
    }

    private static void CheckSingle(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (age == 29)
        {
            Check(state.Draws.OfType<Ff7BattlePrimaryFire3MeshDraw>().Count(draw => !draw.Area) == 3, "Single Fire3 lost one of its flame layers on contact.");
        }
    }

    private static void CheckArea(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (age == 42)
        {
            Check(state.Draws.OfType<Ff7BattlePrimaryFire3MeshDraw>().Any(draw => draw is { Area: true, Resource: 0, Basis.Right.X: 14276, Fade: 0 }), "Area Fire3 lost the expanding fireball.");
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
                Check((actor.Actor.HitPoints < original) == ((targets & 1 << slot) != 0), $"Fire3 did not preserve the damage mask {targets:X} at slot {slot}.");
            }
        }
    }

    private static void CheckSequence(bool area)
    {
        ushort mask = area ? (ushort)0x30 : (ushort)0x10;
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 490, random.NextCrt, JointPoint: (slot, selector) => !area && slot == 4 && selector == 0 ? new Vector3(500, -300, 7400) : throw new InvalidOperationException())
        {
            BaseCollisionRadius = _ => 510,
            TargetMaskCenter = targets => area && targets == mask ? new Vector3(500, 0, 7400) : throw new InvalidOperationException()
        };
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleFire3(new(), mask, area, owner: 5);
        int last = area ? 67 : 47;
        int fadeStart = area ? 58 : 38;
        int[] meshes = new int[4];
        int particles = 0;
        int pulses = 0;
        for (int tick = 0; tick <= last; tick++)
        {
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            Check(primary.HasCallbacks == (tick < last), $"Fire3 did not complete on pass {last}.");
            Check(primary.ImpactTargets == (tick == (area ? 57 : 29) ? mask : 0), "Fire3 changed contact timing or mask.");
            int opacity = Math.Clamp(Math.Min(tick * 448, 3584 - (tick - fadeStart) * 597), 0, 3584);
            Check(primary.StageTransparency == opacity && primary.StageRed == (tick < last - 1 ? 32 : 0), "Fire3 changed its stage fade.");
            int? flash = tick switch
            {
                2 or 6 => 255,
                3 or 8 => 128,
                4 or 10 => 0,
                7 => 192,
                9 => 64,
                _ => null
            };
            Check(primary.Draws.OfType<Ff7BattlePrimaryMindblowPulseDraw>().SingleOrDefault()?.Brightness == flash, "Fire3 changed a full-screen flash.");
            foreach (Ff7BattlePrimaryDraw draw in primary.Draws)
            {
                Check(draw.Owner == 5, "Fire3 lost its draw owner.");
                if (draw is Ff7BattlePrimaryFire3MeshDraw mesh)
                {
                    meshes[mesh.Resource]++;
                }
                else if (draw is Ff7BattlePrimaryFire3LightDraw light)
                {
                    if (light.Particle)
                    {
                        particles++;
                    }
                    else
                    {
                        pulses++;
                    }
                }
            }
            if (tick == 3)
            {
                Ff7BattlePrimaryFire3LightDraw first = primary.Draws.OfType<Ff7BattlePrimaryFire3LightDraw>().First(draw => draw.Particle);
                Check(area
                    ? first is { Position: { X: -1763, Y: -4061, Z: 6822 }, Scale: 3049, Radius: 381 }
                    : first is { Position: { X: -608, Y: -1366, Z: 7989 }, Scale: 4679, Radius: 1169 }, $"Fire3 changed the first particle. {first}");
            }
            if (tick == (area ? 34 : 8))
            {
                primary = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(primary))!;
            }
            if (area && tick == 56)
            {
                Ff7BattlePrimaryFire3MeshDraw ring = primary.Draws.OfType<Ff7BattlePrimaryFire3MeshDraw>().Single(draw => draw.Resource == 3);
                Ff7BattlePrimaryFire3MeshDraw explosion = primary.Draws.OfType<Ff7BattlePrimaryFire3MeshDraw>().Single(draw => draw.Resource == 0);
                Check(ring is { Position.Y: 0, Basis.Right.X: -13480, Basis.Up.Z: 13480, Weight: 32 } && explosion is { Basis.Right.X: 18617, Position.Y: -1792, Fade: 4092 }, "Fire3 changed the ring wraparound or the explosion fade.");
            }
            if (!area && tick == 22)
            {
                Ff7BattlePrimaryFire3MeshDraw core = primary.Draws.OfType<Ff7BattlePrimaryFire3MeshDraw>().Single(draw => draw.Resource == 2);
                Check(core is { Basis.Right: { X: 3554, Z: 1627 }, Basis.Up.Y: 3911, Weight: 255 }, $"Single Fire3 changed flame spin or scale. {core}");
            }
        }
        Check(meshes.SequenceEqual(area ? [25, 0, 0, 25] : new[] { 0, 0, 30, 73 }), "Fire3 mesh callback counts changed.");
        Check(pulses == 13 && particles == (area ? 576 : 816), "Fire3 changed the number of particle frames.");
        Check(random.Capture().CrtSeed == (area ? 0x1CDF3B81 : 0x21208FB9), "Fire3 changed the visual CRT stream.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
