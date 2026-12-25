using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeFlameThrowerTests
{
    public static void Run()
    {
        CheckStream(0x10, 1259, 40, 0x1FB40A99);
        CheckStream(0x30, 2395, 30, 0x1AA0BE31);
        CheckDrain();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII Flame Thrower. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        NativeSharedEffectTests.CheckInstalled(8, null, 478, 30, StreamAge, CheckInstalledStream, finish: CheckDamage);
        NativeSceneEffectTests.CheckInstalled(Ff7Installation.Discover(root), 0x8A, 478, 30, StreamAge, [(740, 0x2C1), (740, 0x2C2), (844, 0x321), (982, 0x3CA)], [478, 506]);
    }

    private static void CheckInstalledStream(Ff7BattleSession battle, Ff7BattlePrimaryState primary, int age)
    {
        if (age == 0)
        {
            Check(primary.Draws.OfType<Ff7BattlePrimaryFlameThrowerDraw>().Count() == 4, "Flame Thrower must start with four sprites.");
        }
        if (age == 30)
        {
            Check(primary.SoundReleases.SequenceEqual([new(478, 15), new(506, 15)]), "Flame Thrower did not release its two native sound slots at impact.");
        }
    }

    private static void CheckDamage(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        int index = Array.FindIndex(initial.Actors, actor => actor.Actor.Slot == BitOperations.TrailingZeroCount(targets));
        Check(battle.Actors[index].Actor.HitPoints < initial.Actors[index].Actor.HitPoints, "Flame Thrower did not damage its target.");
    }

    private static void CheckStream(ushort mask, int expectedSprites, int end, uint finalSeed)
    {
        List<(int Slot, int Selector)> joints = [];
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Vector3 Joint(int slot, int selector)
        {
            joints.Add((slot, selector));
            return slot == 0 ? new(-500, -200, 6200) : new(500, -300, 7400);
        }
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 0, random.NextCrt, JointPoint: Joint);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleFlameThrower(new(), 0, mask, owner: 7);
        int sprites = 0;
        for (int tick = 0; tick <= end; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(7) == (tick < end), $"Flame Thrower stream retired incorrectly at {tick}.");
            Check(state.ImpactTargets == (tick == 30 ? mask : 0), $"Unexpected contact at {tick}.");
            Check(state.SoundReleases.Count == (tick == 30 ? 2 * BitOperations.PopCount(mask) : 0), $"Unexpected sound release count at {tick}.");
            if (tick == 30)
            {
                Check(state.SoundReleases[0] == new Ff7BattlePrimarySoundRelease(478, 15) && state.SoundReleases[1] == new Ff7BattlePrimarySoundRelease(506, 15), "Flame Thrower must release both sounds on bank 15.");
            }
            Check(state.Draws.All(draw => draw is Ff7BattlePrimaryFlameThrowerDraw { Frame: >= 0 and < 10, Owner: 7 }), "Unexpected sprite page, owner or frame.");
            sprites += state.Draws.Count;
            if (mask == 0x10 && tick == 0)
            {
                Check(state.OccupiedSlotCount == 2 && state.Draws.Count == 4 && state.Draws[0] is Ff7BattlePrimaryFlameThrowerDraw { Slot: 2, X: -533, Y: -166, Z: 6200, Frame: 0 }, "Flame Thrower must immediately draw the four new particles.");
            }
            if (mask == 0x10 && tick == 12)
            {
                Check(state.Draws.Count == 51 && state.Draws[0] is Ff7BattlePrimaryFlameThrowerDraw { X: 486, Y: 37, Z: 7423, Frame: 5 }, "The signed path or the first-free particle ordering changed.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (mask == 0x10 && tick == 39)
            {
                Check(state.Draws.Count == 2 && state.Draws[^1] is Ff7BattlePrimaryFlameThrowerDraw { X: 28, Y: -2296, Z: 6873, Frame: 9 }, "The final live particle must draw before removal.");
            }
        }
        Check(!state.HasCallbacks && sprites == expectedSprites && random.Capture().CrtSeed == finalSeed, $"Flame Thrower emitted {sprites} sprites, expected {expectedSprites}, seed {random.Capture().CrtSeed:X8}.");
        Check(joints.SequenceEqual(mask == 0x10 ? [(4, 0), (0, 8)] : new[] { (4, 0), (0, 8), (5, 0), (0, 8) }), "Flame Thrower must sample target then source once per target.");
    }

    private static void CheckDrain()
    {
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleTargetReactions(new(), 1, 3, 5);
        state = Ff7BattlePrimaryEffects.ScheduleTargetReactions(state, 2, 4, 6);
        Ff7BattlePrimaryCallback?[] slots = state.Slots.ToArray();
        slots[2] = new Ff7BattlePrimaryFlameThrowerStream([]) { Owner = 7 };
        state = state with { Slots = slots };
        for (int tick = 0; tick <= 4; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state);
            Check(state.HasOwner(7) == (tick < 3), "An empty stream must wait for at most two occupied primary callbacks.");
        }
        try
        {
            Ff7BattlePrimaryEffects.ScheduleFlameThrower(new(), 0, 0x70);
        }
        catch (NotSupportedException)
        {
            return;
        }
        throw new InvalidOperationException("Three simultaneous streams cannot satisfy the native release condition.");
    }

    private static int? StreamAge(Ff7BattlePrimaryState primary)
    {
        return primary.Slots.OfType<Ff7BattlePrimaryFlameThrowerStream>().FirstOrDefault()?.Age - 1;
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
