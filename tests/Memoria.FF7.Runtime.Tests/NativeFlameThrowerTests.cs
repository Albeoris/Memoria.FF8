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
        CheckStream(0x10, 1259, 40, 0x1FB40A99, blue: true);
        CheckStream(0x10, 1259, 40, 0x1FB40A99, blue: true, sourceSelector: 9);
        CheckTwinStream(0x61);
        CheckTwinStream(0x8B);
        CheckTwinStream(0x47);
        CheckDrain();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII Flame Thrower. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        NativeSharedEffectTests.CheckInstalled(8, null, 478, 30, StreamAge, CheckInstalledStream, finish: CheckDamage);
        Ff7Installation installation = Ff7Installation.Discover(root);
        NativeSceneEffectTests.CheckInstalled(installation, 0x8A, 478, 30, StreamAge, [(740, 0x2C1), (740, 0x2C2), (844, 0x321), (982, 0x3CA)], [478, 506]);
        NativeSceneEffectTests.CheckInstalled(installation, 0x60, 506, 30, StreamAge, [(652, 0x274), (671, 0x399), (701, 0x26B), (804, 0x300), (844, 0x322)], [478, 506]);
        NativeSceneEffectTests.CheckInstalled(installation, 0x83, 506, 30, StreamAge, [(740, 0x2C8), (740, 0x2C9)], [478, 506], sourceSlot: 5);
        NativeSceneEffectTests.CheckInstalled(installation, 0x61, 478, 30, StreamAge, [(740, 0x2C5)], [478, 506], observe: CheckTwinSounds);
        NativeSceneEffectTests.CheckInstalled(installation, 0x61, 478, 30, StreamAge, [(740, 0x2CC)], [478, 506], sourceSlot: 5, observe: CheckTwinSounds);
        NativeSceneEffectTests.CheckInstalled(installation, 0x8B, 478, 30, StreamAge, [(268, 0x360)], [478, 506]);
        NativeSceneEffectTests.CheckInstalled(installation, 0x47, 478, 30, StreamAge, [(468, 0x1A5)], [478, 506]);
    }

    private static void CheckTwinSounds(Ff7BattleSession battle)
    {
        ReadOnlySpan<Ff7BattleSoundReceipt> sounds = battle.PendingSoundRequests;
        for (int i = 0; i < sounds.Length; i++)
        {
            Ff7BattleSoundReceipt cue = sounds[i];
            Check(!cue.PlayCached || cue.Sound != 0, "Twin flames mistook the cache row for a sound ID.");
            if (cue.Sound == 478 && cue.ReleaseQueueBank is null)
            {
                Check(cue.PlayCached && i + 1 < sounds.Length && sounds[i + 1] is { Sound: 506, PlayCached: true } second && second.Pan == cue.Pan && second.Sequence == cue.Sequence + 1, "Twin flames lost the second cached voice or its pan.");
            }
        }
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

    private static void CheckStream(ushort mask, int expectedSprites, int end, uint finalSeed, bool blue = false, int sourceSelector = 8)
    {
        List<(int Slot, int Selector)> joints = [];
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Vector3 Joint(int slot, int selector)
        {
            joints.Add((slot, selector));
            return slot == 0 ? new(-500, -200, 6200) : new(500, -300, 7400);
        }
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 0, random.NextCrt, JointPoint: Joint);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleFlameThrower(new(), 0, mask, owner: 7, blue: blue, sourceSelector: sourceSelector);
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
            Check(state.Draws.All(draw => draw is Ff7BattlePrimaryFlameThrowerDraw { Frame: >= 0 and < 10, Owner: 7 } packet && packet.Blue == blue), "Unexpected sprite palette, owner or frame.");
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
        Check(joints.SequenceEqual(mask == 0x10 ? [(4, 0), (0, sourceSelector)] : new[] { (4, 0), (0, sourceSelector), (5, 0), (0, sourceSelector) }), "Flame Thrower must sample target then source once per target.");
    }

    private static void CheckTwinStream(byte selector)
    {
        int samples = 0;
        int random = 0;
        Vector3 Joint(int slot, int joint)
        {
            Check(selector != 0x47 && slot == 0 && joint == 8 + samples % 2, "Twin flames sampled the wrong live joint.");
            samples++;
            return new(joint == 8 ? -500 : -100, -200, 6200);
        }
        Vector3 Burner(int slot, int bone, Vector3 offset)
        {
            Check(selector == 0x47 && slot == 0 && bone == 2 && offset == new Vector3(samples % 2 == 0 ? -300 : 300, -400, -1061), "Twin Burner lost its bone-local nozzles.");
            samples++;
            return new(offset.X < 0 ? -500 : -100, -200, 6200);
        }
        Ff7BattlePrimaryContext context = new(Burner, _ => default, _ => 0, () => ++random * 97 & 32767, JointPoint: Joint);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleTwinFlame(new(), 0, 0x70, selector, new(-500, -200, 6200), new(500, 0, 7400), owner: 7);
        int sprites = 0;
        for (int tick = 0; tick <= 41; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(7) == (tick < 41) && state.ImpactTargets == (tick == 30 ? 0x70 : 0), $"Twin flames changed impact or retirement on pass {tick}.");
            Check(state.SoundReleases.Count == (tick == 30 ? 2 : 0), "Twin flames must release one pair of sounds per controller.");
            sprites += state.Draws.Count;
            if (tick == 0)
            {
                Ff7BattlePrimaryFlameThrowerStream stream = state.Slots.OfType<Ff7BattlePrimaryFlameThrowerStream>().Single();
                Check(stream.Particles.Count == 8 && stream.Particles[0] is { DeltaX: 1544, DeltaY: -299, DeltaZ: 140 } && stream.Particles[4] is { DeltaX: -128, DeltaY: -272, DeltaZ: 1409 }, $"Twin flames changed the first spread {stream.Particles[0]}, {stream.Particles[4]}.");
                Check(stream.Particles.Take(4).All(particle => !particle.Blue) && stream.Particles.Skip(4).All(particle => particle.Blue == (selector == 0x61)), "Twin flames lost their independent palettes.");
            }
            if (tick == 10)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 30)
            {
                Check(state.Draws[^1] is Ff7BattlePrimaryFlameThrowerDraw { X: 1066, Y: -896, Z: 6474, Frame: 7 } last && last.Blue == (selector == 0x61), $"Twin flames changed the last visible contact particle {state.Draws[^1]}.");
            }
        }
        Check(samples == 36 && random == 1008 && sprites == 2431, $"Twin flames consumed {samples} joints, {random} draws and submitted {sprites} sprites.");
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
