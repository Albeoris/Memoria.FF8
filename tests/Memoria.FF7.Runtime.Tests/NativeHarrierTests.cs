using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeHarrierTests
{
    public static void Run()
    {
        CheckSequence();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed Harrier. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        NativeSceneEffectTests.CheckInstalled(installation, 0x2C, 101, 15, Age, [(582, 0x246), (583, 0x246), (584, 0x246), (590, 0x246), (772, 0x2E0), (819, 0x2E0)], sourcePan: true);
        NativeSceneEffectTests.CheckInstalled(installation, 0x2C, 101, 15, Age, [(774, 0x2E0)], sourceSlot: 5, sourcePan: true);
        NativeSceneEffectTests.CheckInstalled(installation, 0x2C, 101, 15, Age, [(588, 0x246), (817, 0x2E0)], sourceSlot: 6, sourcePan: true);
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryHarrierController>().SingleOrDefault()?.Age - 1;

    private static void CheckSequence()
    {
        int primarySamples = 0;
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Vector3 Joint(int slot, int joint)
        {
            Check(slot == 4 ? joint == 6 : slot == 0 && joint == 0, "Harrier sampled the wrong joint.");
            return slot == 4 ? new(100, -800, 300) : new(1900, -350, -2000);
        }
        Vector3 Point(int slot, int joint, Vector3 offset)
        {
            primarySamples++;
            Check(slot == 0 && joint == 17 && offset == Vector3.Zero, "Harrier lost the primary target selector.");
            return Joint(slot, 0);
        }
        Ff7BattlePrimaryContext context = new(Point, _ => default, _ => 999, random.NextCrt, JointPoint: Joint, JointSelector: (slot, selector) => slot == 0 && selector == 0 ? 17 : 18);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleHarrier(new(), 4, 1, owner: 8);
        int models = 0;
        int sprites = 0;
        for (int tick = 0; tick < 40; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(8) == (tick < 39) && state.ImpactTargets == (tick == 15 ? 1 : 0), $"Harrier changed owner or contact at {tick}.");
            Ff7BattlePrimaryHarrierModelDraw[] meshes = state.Draws.OfType<Ff7BattlePrimaryHarrierModelDraw>().ToArray();
            Ff7BattlePrimaryHarrierSpriteDraw[] frames = state.Draws.OfType<Ff7BattlePrimaryHarrierSpriteDraw>().ToArray();
            models += meshes.Length;
            sprites += frames.Length;
            Ff7BattlePrimaryHarrierLaunchDraw? launch = state.Draws.OfType<Ff7BattlePrimaryHarrierLaunchDraw>().SingleOrDefault();
            Check(tick < 20 ? launch?.Frame == tick % 4 : launch is null, $"Harrier changed the muzzle cycle at {tick}.");
            if (tick == 0)
            {
                Check(meshes.Length == 6 && meshes[0] is { Model: 0, Position: { X: 115, Y: -771, Z: 74 }, Basis.Right: { X: -805, Y: 0, Z: -631 } } && meshes[1].Model == 1, $"Harrier changed the launch pair. {meshes[0]}");
            }
            if (tick == 5)
            {
                Check(frames[0] is { Resource: 3, Position: { X: 1527, Y: -114, Z: -2009 } } && frames[1] is { Resource: 4, Position: { X: 1704, Y: -48, Z: -2247 } }, "Harrier changed its first electrical impact.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 17)
            {
                Check(frames[0] is { Resource: 2, Position: { X: 1824, Y: -459, Z: -1744 } }, $"Harrier changed its final burst velocity. {frames[0]}");
            }
        }
        Check(primarySamples == 10 && models == 720 && sprites == 256 && random.Capture().CrtSeed == 0xB68E9A9E, "Harrier changed its final packet count or random sequence.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
