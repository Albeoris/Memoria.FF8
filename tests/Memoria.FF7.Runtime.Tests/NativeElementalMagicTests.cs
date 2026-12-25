using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeElementalMagicTests
{
    public static void Run()
    {
        Fire2();
        Ice2();
        Bolt2();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII elemental magic. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        NativeSharedEffectTests.CheckMagic(0x1C, 0x1E, 10, 0, FireAge, CheckInstalledMesh, finish: CheckDamage);
        NativeSharedEffectTests.CheckMagic(0x1F, 0x20, 29, 25, IceAge, CheckInstalledMesh, finish: CheckDamage);
        NativeSharedEffectTests.CheckMagic(0x22, 0x22, 12, 1, BoltAge, CheckInstalledMesh, step: 2, finish: CheckDamage);
        NativeSceneEffectTests.CheckInstalled(Ff7Installation.Discover(root), 0x88, 12, 1, BoltAge, [(66, 0x1C2), (66, 0x1C4), (164, 0x255), (168, 0x252)]);
    }

    private static Ff7BattlePrimaryContext Context(Func<int>? random = null)
    {
        Vector3 Joint(int slot, int selector)
        {
            Check(slot >= 4 && selector == 0, "The target must use its first joint selector.");
            return new(500, -300, 7400);
        }
        return new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 497, random ?? (() => throw new InvalidOperationException("Unexpected CRT draw.")), JointPoint: Joint)
        {
            BaseCollisionRadius = _ => 510,
            ActorScale = _ => 3999
        };
    }

    private static void Fire2()
    {
        Ff7BattlePrimaryContext context = Context();
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleFire2(new(), 0x50, 7);
        for (int tick = 0; tick <= 24; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.ImpactTargets == (tick == 0 ? 0x50 : 0), "Fire2 must contact each target at initialization.");
            Check(state.Draws.Count == (tick == 24 ? 0 : 2), "Fire2 must produce 24 draws per target and one final removal pass.");
            for (int i = 0; i < state.Draws.Count; i++)
            {
                Ff7BattlePrimaryElementalMeshDraw mesh = (Ff7BattlePrimaryElementalMeshDraw)state.Draws[i];
                Check(mesh.Owner == 7 && mesh.Model == (2 * tick + i) % 8 && mesh.OverrideTexture == (tick is >= 8 and < 16), "Fire2 lost the shared model or texture sequence.");
                Check(mesh.Position == new Ff7BattleBraverPoint(500, 0, 7400) && mesh.Basis == new Ff7BattleSearchScopeBasis(new(7966, 0, 0), new(0, 0, 7966), new(0, -7966, 0)), "Fire2 must scale before truncating the radius and anchor at the floor.");
                if (tick is 0 or 8 or 23)
                {
                    int expected = tick == 0 ? 28 : tick == 8 ? 255 : 32;
                    Check(mesh.Weight == expected, "Fire2 lost its native brightness ramp.");
                }
            }
            if (tick == 8)
            {
                state = Restore(state);
            }
        }
        Check(!state.HasCallbacks, "Fire2 retained a callback after the removal pass.");
    }

    private static void Ice2()
    {
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleIce2(new(), 0x10);
        Ff7BattlePrimaryContext context = Context();
        int meshes = 0;
        for (int tick = 0; tick <= 34; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            meshes += state.Draws.Count;
            Check(state.ImpactTargets == (tick == 25 ? 0x10 : 0), "Ice2 must contact only at controller age 25.");
            if (tick == 1)
            {
                Ff7BattlePrimaryElementalMeshDraw first = (Ff7BattlePrimaryElementalMeshDraw)state.Draws[0];
                Check(first.Basis == new Ff7BattleSearchScopeBasis(new(2819, 259, -450), new(-62, 2636, 1125), new(516, -1097, 2598)) && first.Weight == 50, "Ice2 changed the native order of its three rotations.");
            }
            if (tick == 15)
            {
                Check(state.Draws.Single() is Ff7BattlePrimaryElementalMeshDraw { Basis.Right.X: 0, Weight: 255 }, "Ice2 must replace the shrinking models with its first growing model.");
            }
            if (tick == 17)
            {
                Check(state.Draws[0].Slot < state.Draws[1].Slot && state.Draws[0] is Ff7BattlePrimaryElementalMeshDraw { Basis.Right.X: 0 }, "Ice2 must reuse the first released slot ahead of the older model.");
                state = Restore(state);
            }
            if (tick == 33)
            {
                Check(state.Draws.Count == 3 && state.Draws.All(draw => draw is Ff7BattlePrimaryElementalMeshDraw { Weight: 52 }), "The three growing crystals must finish fading together.");
            }
        }
        Check(meshes == 96 && !state.HasCallbacks, "Ice2 did not retire after exactly 96 mesh packets.");
    }

    private static void Bolt2()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = Context(random.NextCrt);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleBolt2(new(), 0x10);
        int[] sprites = new int[4];
        int meshes = 0;
        for (int tick = 0; tick <= 27; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.ImpactTargets == (tick == 1 ? 0x10 : 0), "Bolt2 must contact each target on its second pass.");
            meshes += state.Draws.OfType<Ff7BattlePrimaryElementalMeshDraw>().Count();
            foreach (Ff7BattlePrimaryBolt2SpriteDraw sprite in state.Draws.OfType<Ff7BattlePrimaryBolt2SpriteDraw>())
            {
                Check(sprite.Radius == 510, "Bolt2 must use the unscaled radius.");
                sprites[sprite.Resource]++;
            }
            if (tick == 0)
            {
                Check(state.Draws[0] is Ff7BattlePrimaryElementalMeshDraw { Model: 4, Position: { X: -459, Y: 0, Z: 6867 } }, "The first Bolt2 shockwave must precede the spark.");
                Check(state.Draws[1] is Ff7BattlePrimaryBolt2SpriteDraw { Resource: 1, Frame: 0, Position: { X: 334, Y: -300, Z: 7069 } }, "Bolt2 spark jitter or texture selection changed.");
            }
            if (tick == 8)
            {
                Check(state.OccupiedSlotCount == 13 && state.Draws.Count == 13, "Bolt2 peak overlap lost an active child.");
                state = Restore(state);
            }
            if (tick == 27)
            {
                Check(state.Draws.Single() is Ff7BattlePrimaryElementalMeshDraw { Basis.Right.X: 11195, Weight: 32, Position: { X: 256, Y: 0, Z: 8240 } }, "Bolt2 lost the final expanding ring.");
            }
        }
        Check(!state.HasCallbacks && meshes == 88 && sprites.SequenceEqual([4, 64, 64, 16]) && random.Capture().CrtSeed == 0x2E407EC7, "Bolt2 callback lengths or CRT order changed.");
        state = Ff7BattlePrimaryEffects.ScheduleBolt2(new(), 0xD0);
        for (int tick = 0; tick <= 31; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            int expected = tick switch
            {
                1 => 0x10,
                3 => 0x40,
                5 => 0x80,
                _ => 0
            };
            Check(state.ImpactTargets == expected, "Bolt2 must skip empty target slots without introducing another delay.");
        }
        Check(!state.HasCallbacks, "Bolt2 left a staggered target active.");
    }

    private static Ff7BattlePrimaryState Restore(Ff7BattlePrimaryState state)
    {
        return JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
    }

    private static int? FireAge(Ff7BattlePrimaryState state)
    {
        return state.Slots.OfType<Ff7BattlePrimaryFire2Mesh>().FirstOrDefault()?.Age - 1;
    }

    private static int? IceAge(Ff7BattlePrimaryState state)
    {
        if (state.Slots.OfType<Ff7BattlePrimaryIce2Controller>().FirstOrDefault() is { } controller)
        {
            return controller.Age - 1;
        }
        Ff7BattlePrimaryIce2Mesh? crystal = state.Slots.OfType<Ff7BattlePrimaryIce2Mesh>().FirstOrDefault();
        return crystal?.Age + 18 - crystal?.HoldExtension;
    }

    private static int? BoltAge(Ff7BattlePrimaryState state)
    {
        return state.Slots.OfType<Ff7BattlePrimaryBolt2Controller>().Max(controller => (int?)controller.Age) - 1;
    }

    private static void CheckInstalledMesh(Ff7BattleSession battle, Ff7BattlePrimaryState primary, int age)
    {
        if (age == 0)
        {
            Check(primary.Draws.OfType<Ff7BattlePrimaryElementalMeshDraw>().Any(), "Elemental magic did not publish its first native mesh.");
        }
    }

    private static void CheckDamage(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        for (int index = 0; index < initial.Actors.Length; index++)
        {
            Ff7BattleAiActor actor = initial.Actors[index].Actor;
            if ((targets & 1 << actor.Slot) != 0)
            {
                Check(battle.Actors[index].Actor.HitPoints < actor.HitPoints, "Elemental magic did not damage its target.");
            }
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
