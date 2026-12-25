using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeBolt3Tests
{
    public static void Run()
    {
        CheckSequence(false);
        CheckSequence(true);
        NativeSharedEffectTests.CheckMagic(0x23, (ushort?)null, 70, 8, Age, CheckSingle, finish: CheckDamage, fixedPan: 64);
        NativeSharedEffectTests.CheckAll(0x23, 86, 40, Age, CheckArea, finish: CheckDamage, fixedPan: 64);
        NativeSharedEffectTests.CheckItem(0x23, 86, 40, Age, CheckArea, finish: CheckDamage, fixedPan: 64);
    }

    private static int? Age(Ff7BattlePrimaryState primary)
    {
        return primary.Slots.OfType<Ff7BattlePrimaryBolt3Controller>().SingleOrDefault()?.Age - 1;
    }

    private static void CheckSingle(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (age == 8)
        {
            Check(state.Draws.OfType<Ff7BattlePrimaryBolt3MeshDraw>().Count(draw => draw is { Resource: 1, Area: false }) == 10, "Bolt3 lost its ten stones.");
            Check(state.Draws.OfType<Ff7BattlePrimaryBolt3SpriteDraw>().Count(draw => draw.Resource == 3) == 4, "Bolt3 lost the impact spark sequence.");
        }
    }

    private static void CheckArea(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (age == 40)
        {
            Check(state.Draws.OfType<Ff7BattlePrimaryBolt3SpriteDraw>().Single() is { Area: true, Resource: 4, Mirror: true, Frame: 0, Brightness: 255 }, "Area Bolt3 changed the foreground flash at contact.");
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
                Check((actor.Actor.HitPoints < original) == ((targets & 1 << slot) != 0), $"Bolt3 did not preserve the damage mask {targets:X} at slot {slot}.");
            }
        }
    }

    private static void CheckSequence(bool area)
    {
        ushort mask = area ? (ushort)0x30 : (ushort)0x10;
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 490, random.NextCrt, JointPoint: (slot, selector) => slot is 4 or 5 && selector == 0 ? new Vector3(500, -300, 7400) : throw new InvalidOperationException())
        {
            BaseCollisionRadius = _ => 510
        };
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleBolt3(new(), mask, area, targets => area && targets == mask ? new Vector3(500, 0, 7400) : throw new InvalidOperationException(), owner: 5);
        Ff7BattleSecondaryState secondary = new();
        int last = area ? 71 : 41;
        int dust = 0;
        int[] meshes = new int[7];
        int[] sprites = new int[6];
        for (int tick = 0; tick <= last; tick++)
        {
            secondary = Ff7BattleSecondaryEffects.Advance(secondary, context.ActorPoint, context.ActorRotation, random.NextCrt);
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            foreach (Ff7BattleSecondaryCallback child in primary.SecondaryCallbacks)
            {
                secondary = Ff7BattleSecondaryEffects.ScheduleCallback(secondary, child);
            }
            dust += secondary.Dust.Count;
            Check(primary.HasCallbacks == (tick < last), $"Bolt3 did not complete on pass {last}.");
            Check(primary.ImpactTargets == (tick == (area ? 40 : 8) ? mask : 0), "Bolt3 changed contact timing or mask.");
            int opacity = Math.Clamp(Math.Min(tick + 1, (area ? 71 : 37) - tick), 0, 4) * 512;
            Check(primary.StageTransparency == opacity, "Bolt3 changed the stage fade timing.");
            foreach (Ff7BattlePrimaryDraw draw in primary.Draws)
            {
                Check(draw.Owner == 5, "Bolt3 lost its draw owner.");
                if (draw is Ff7BattlePrimaryBolt3MeshDraw mesh)
                {
                    meshes[mesh.Resource]++;
                }
                else if (draw is Ff7BattlePrimaryBolt3SpriteDraw sprite)
                {
                    sprites[sprite.Resource]++;
                }
            }
            if (tick == (area ? 7 : 5))
            {
                Ff7BattleGunDust first = secondary.Dust.First();
                Check(first is { Frame: 0, MinimumScale: 12288, MaximumScale: 12288 } && first.Position.X == (area ? -3065 : -259), "Bolt3 changed a secondary dust position, size or start tick.");
            }
            if (tick == 7)
            {
                Ff7BattlePrimaryBolt3MeshDraw rock = primary.Draws.OfType<Ff7BattlePrimaryBolt3MeshDraw>().First(draw => draw.Resource == 1);
                Check(area
                    ? rock is { Position: { X: -2384, Y: -300, Z: 6903 }, Basis.Right: { X: 8450, Y: 4081, Z: -1782 } }
                    : rock is { Position: { X: 491, Y: -395, Z: 7442 }, Basis.Right: { X: 7301, Y: -717, Z: -1209 } }, $"Bolt3 changed stone motion or spin. {rock}");
            }
            if (tick == 14)
            {
                if (area)
                {
                    Check(primary.SecondaryCallbacks.Count == 6, "Two strikes must overlap and each emit three dust children.");
                }
                else
                {
                    Check(primary.Draws.OfType<Ff7BattlePrimaryBolt3MeshDraw>().Any(draw => draw is { Resource: 4, AlternateTexture: true, UvOffset: 0, Basis.Up.Y: 3561 }), "Bolt3 lost its second texture or growing orb.");
                }
                primary = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(primary))!;
                secondary = JsonSerializer.Deserialize<Ff7BattleSecondaryState>(JsonSerializer.SerializeToUtf8Bytes(secondary))!;
            }
            if (tick == (area ? 53 : 41))
            {
                Ff7BattlePrimaryBolt3MeshDraw stone = primary.Draws.OfType<Ff7BattlePrimaryBolt3MeshDraw>().Single();
                Check(area
                    ? stone is { Position: { X: 597, Y: -523, Z: 5568 }, Basis.Right.X: -244, Weight: 63 }
                    : stone is { Position: { X: 213, Y: -427, Z: 8723 }, Basis.Right.X: 457, Weight: 31 }, $"Bolt3 changed the final bounce trajectory or fade. {stone}");
            }
        }
        Check(meshes.SequenceEqual(area ? [0, 338, 60, 0, 0, 0, 80] : new[] { 0, 221, 80, 0, 23, 16, 0 }), "Bolt3 mesh callback counts changed.");
        Check(sprites.SequenceEqual(area ? [25, 0, 0, 56, 12, 11] : new[] { 9, 0, 0, 105, 0, 0 }), "Bolt3 sprite callback counts changed.");
        Check(!secondary.HasCallbacks && dust == (area ? 600 : 384) && random.Capture().CrtSeed == (area ? 0x5E76E4E0 : 0x1850FB0A), "Bolt3 changed its secondary duration or visual CRT stream.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
