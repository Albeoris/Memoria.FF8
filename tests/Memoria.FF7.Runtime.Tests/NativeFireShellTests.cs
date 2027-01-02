using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeFireShellTests
{
    public static void Run()
    {
        CheckSequence();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed Fire Shell. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        NativeSceneEffectTests.CheckInstalled(installation, 0x3A, null, 15, Age, [(527, 0x384), (636, 0x273), (641, 0x273), (720, 0x2BA), (725, 0x2C0)], restoreWhen: battle => battle.PrimaryEffects is { } primary && Age(primary) == 12);
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryFireballController>().SingleOrDefault()?.Age - 1;

    private static void CheckSequence()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Vector3 Joint(int slot, int joint)
        {
            Check(slot == 4 ? joint == 8 : slot == 0 && joint == 0, "Fire Shell sampled the wrong joint.");
            return slot == 4 ? new(100, -800, 300) : new(1900, -350, -2000);
        }
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 999, random.NextCrt, JointPoint: Joint);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleFireShell(new(), 4, 1, owner: 8);
        Ff7BattleSecondaryState secondary = new();
        int models = 0;
        int sprites = 0;
        int bursts = 0;
        for (int tick = 0; tick < 40; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            secondary = Ff7BattleSecondaryEffects.ScheduleCallbacks(secondary, state.SecondaryCallbacks);
            secondary = Ff7BattleSecondaryEffects.Advance(secondary, (_, _, _) => throw new InvalidOperationException(), _ => default, random.NextCrt);
            Check(state.HasOwner(8) == (tick < 39) && state.ImpactTargets == (tick == 15 ? 1 : 0), $"Fire Shell changed owner or contact at {tick}.");
            Check(secondary.Billboards.All(draw => draw.Bank == Ff7BattleBillboardBank.FireShell), "Fire Shell used a different asset bank.");
            bursts += secondary.Billboards.Count;
            Ff7BattlePrimaryFireballMeshDraw[] meshes = state.Draws.OfType<Ff7BattlePrimaryFireballMeshDraw>().ToArray();
            models += meshes.Length;
            sprites += state.Draws.OfType<Ff7BattlePrimaryFireballSpriteDraw>().Count();
            Check(meshes.All(mesh => mesh.Bank == Ff7BattleBillboardBank.FireShell), "Fire Shell used a different model bank.");
            if (tick is 0 or 4 or 8)
            {
                Check(state.PositionedSounds.Single() is { Sound: 355, Actor: 4 } && meshes.Single(mesh => mesh.Model == 0) is { Position.X: 100, Basis.Right: { X: -1611, Y: 0, Z: -1263 } }, "Fire Shell changed launch timing or orientation.");
            }
            else if (tick == 14)
            {
                Check(state.PositionedSounds.Single() is { Sound: 124, Actor: 0 } && state.Slots.OfType<Ff7BattlePrimaryFireballFragment>().First() is { Position: { X: 2037, Y: -262, Z: -2011 }, Frame: 6 }, "Fire Shell changed its fragment trajectory or target sound.");
            }
            else
            {
                Check(state.PositionedSounds.Count == 0, $"Unexpected Fire Shell sound at {tick}.");
            }
            if (tick == 12)
            {
                Check(secondary.Billboards.First(draw => draw.Resource == 11) is { Position: { X: 1978, Y: -392, Z: -2038 }, Velocity: { X: 72, Y: -139, Z: 29 } }, "Fire Shell changed its burst direction.");
                secondary = JsonSerializer.Deserialize<Ff7BattleSecondaryState>(JsonSerializer.SerializeToUtf8Bytes(secondary))!;
            }
            if (tick == 13)
            {
                Check(secondary.Billboards.First(draw => draw.Resource == 11) is { Position: { X: 2050, Y: -531, Z: -2009 }, Velocity: { X: 63, Y: -122, Z: 26 } }, "Fire Shell lost signed drag after restore.");
            }
        }
        Check(models == 24 && sprites == 184 && bursts == 272 && random.Capture().CrtSeed == 0xDC67E816, "Fire Shell changed its final packet count or random state.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
