using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeSmokeBulletTests
{
    public static void Run()
    {
        CheckSequence();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed Smoke Bullet. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        NativeSceneEffectTests.CheckInstalled(installation, 0x7C, 138, 25, Age, [(485, 0x1D7), (620, 0x1D7), (816, 0x1D7), (947, 0x1D7)], sourcePan: true, checkResult: battle => battle.LastHit is { AttackId: 0x1D7, Damage: { Missed: false, Damage: 0 }, SuppressNumericPopup: true } && battle.Actors[0].Actor.Statuses == 0x04000004);
        NativeSceneEffectTests.CheckInstalled(installation, 0x7C, 138, 25, Age, [(812, 0x1D7)], sourcePan: true, checkResult: battle => battle.LastHit is { AttackId: 0x1D7, Damage.Missed: true } && battle.Actors[0].Actor.Statuses == 0);
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimarySmokeBulletController>().SingleOrDefault()?.Age - 1;

    private static void CheckSequence()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Vector3 Joint(int slot, int joint)
        {
            Check(slot == 4 ? joint == 9 : slot == 0 && joint == 0, "Smoke Bullet sampled the wrong joint.");
            return slot == 4 ? new(100, -800, 300) : new(1900, -350, -2000);
        }
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 999, random.NextCrt, JointPoint: Joint);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleSmokeBullet(new(), 4, 1, owner: 8);
        int sprites = 0;
        int clouds = 0;
        HashSet<int> resources = [];
        for (int tick = 0; tick <= 38; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(8) == (tick < 38) && state.ImpactTargets == (tick == 25 ? 1 : 0), $"Smoke Bullet changed owner or contact at {tick}.");
            Ff7BattlePrimarySmokeBulletSpriteDraw[] frames = state.Draws.OfType<Ff7BattlePrimarySmokeBulletSpriteDraw>().ToArray();
            Ff7BattlePrimarySmokeBulletCloudDraw[] smoke = state.Draws.OfType<Ff7BattlePrimarySmokeBulletCloudDraw>().ToArray();
            sprites += frames.Length;
            clouds += smoke.Length;
            resources.UnionWith(frames.Select(frame => frame.Resource));
            Check(smoke.Length == (tick is >= 8 and <= 27 ? 12 : 0), $"Smoke Bullet changed cloud lifetime at {tick}.");
            if (tick == 0)
            {
                Check(frames.Length == 6 && frames[0] is { Resource: 0, Frame: 0, Position: { X: 1192, Y: -530, Z: -1098 } } && frames.Select(frame => frame.Scale).SequenceEqual([6144, 9216, 7680, 6528, 3648, 2304]), "Smoke Bullet changed launch spacing or scale.");
            }
            if (tick == 7)
            {
                Check(frames[0] is { Position: { X: 2088, Y: -306, Z: -2246 }, Brightness: 200 }, "Smoke Bullet lost the final trail frame.");
            }
            if (tick == 8)
            {
                Check(frames.Length == 5 && frames[0] is { Resource: 3, Position: { X: 1641, Y: -183, Z: -1966 } } && frames[1] is { Resource: 2, Position: { X: 1400, Y: 219, Z: -2476 } }, "Smoke Bullet changed its initial splash.");
                Check(smoke[0] is { Phase: 0, Brightness: 120 } && smoke[0].RowOffset(0) == 0 && smoke[0].RowOffset(1) == 7, "Smoke Bullet changed the first wave.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 9)
            {
                Check(smoke[0] is { Phase: 256, Brightness: 114, Position: { X: 1756, Y: -486, Z: -2017 } }, "Smoke Bullet changed cloud position or phase after restore.");
            }
            if (tick == 27)
            {
                Check(smoke[0] is { Phase: 4864, Brightness: 6 }, "Smoke Bullet lost the final cloud frame.");
            }
        }
        Check(resources.SetEquals([0, 2, 3, 4, 5, 6, 7, 8]) && sprites == 497 && clouds == 240 && random.Capture().CrtSeed == 0x7874FE1D, "Smoke Bullet changed its sprite set, packet count or random sequence.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
