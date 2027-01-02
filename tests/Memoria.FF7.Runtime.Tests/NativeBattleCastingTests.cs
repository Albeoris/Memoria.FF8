using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;

internal static class NativeBattleCastingTests
{
    public static void Run()
    {
        Ff7BattleSecondaryState idle = new();
        Ff7BattleSecondaryState limit = Ff7BattleSecondaryEffects.ScheduleE0(idle, 1, 7);
        long idleBytes = Measure(idle, 1);
        long limitBytes = Measure(limit, 29);
        long summonBytes = Measure(Ff7BattleSecondaryEffects.ScheduleCasting(idle, 1, 7, Ff7BattleCastingKind.Summon), 31);
        Console.WriteLine($"Casting allocations per idle callback={idleBytes} B, Limit pass={limitBytes} B, Summon pass={summonBytes} B.");
        Check(idleBytes == 0, "An idle secondary callback allocated memory.");
        Exercise(Ff7BattleCastingKind.Limit, 36);
        Exercise(Ff7BattleCastingKind.Magic, 13);
        Exercise(Ff7BattleCastingKind.EnemySkill, 496);
        Exercise(Ff7BattleCastingKind.Summon, 489);
    }

    private static void Exercise(Ff7BattleCastingKind kind, ushort expectedSound)
    {
        Ff7BattleSecondaryState state = Ff7BattleSecondaryEffects.ScheduleCasting(new(), 1, 7, kind);
        int samples = 0;
        int random = 0;
        int meshes = 0;
        int sparks = 0;
        bool summon = kind == Ff7BattleCastingKind.Summon;
        for (int step = 0; step < 31; step++)
        {
            if (step == 10)
            {
                Ff7BattleSecondaryState cold = JsonSerializer.Deserialize<Ff7BattleSecondaryState>(JsonSerializer.Serialize(state))!;
                Ff7BattleSecondaryState expected = Ff7BattleSecondaryEffects.Advance(cold, Point, _ => throw new InvalidOperationException(), () => 0);
                Check(JsonSerializer.Serialize(expected) == JsonSerializer.Serialize(Advance()), "The first casting callback after restoration changed draw order, geometry or ownership.");
                state = expected;
            }
            else
            {
                state = Advance();
            }
            Check(step == 0 ? state.SoundIds is [var sound] && sound == expectedSound : state.SoundIds.Count == 0, "The casting wrapper played the wrong sound or repeated it.");
            Check(state.HasCallbacks == (step < (summon ? 29 : 27)), "Casting retained or retired a secondary callback on the wrong frame.");
            Check(state.DrawOrder.Count == state.LimitPreparations.Count + state.SummonSparks.Count, "Casting lost a draw receipt.");
            meshes += state.LimitPreparations.Count;
            sparks += state.SummonSparks.Count;
            if (step == 8)
            {
                Ff7BattleLimitPreparationDraw mesh = state.LimitPreparations[0];
                Check(mesh.Kind == kind && mesh.Frame == 8 && mesh.Position == new Ff7BattleBraverPoint(1200, -500, 1800) && mesh.Transparency == 0, "The frozen source or peak casting frame changed.");
                int scale = kind switch
                {
                    Ff7BattleCastingKind.Limit => 12288,
                    Ff7BattleCastingKind.EnemySkill => 6144,
                    _ => 8192
                };
                int[] orderedFrames = summon ? [8, 0, 4] : [8, 4, 0];
                Check(mesh.TransverseScale == scale && state.LimitPreparations.Select(packet => packet.Frame).SequenceEqual(orderedFrames), "The casting resource lost its independent matrix or the earlier slot vacated by the first spark.");
            }
            if (step == 0 && summon)
            {
                Ff7BattleSummonSpark first = state.SummonSparks.Single();
                Check(first is { Age: 0, Palette: 7, X: 0, Y: 200, Scale: 1280 } && first.CameraOffset(2512) == new Vector3(0, -200, -2000), "Summon casting lost its first palette, radius, depth or scale.");
            }
            if (step == 4 && summon)
            {
                Ff7BattleSummonSpark midpoint = state.SummonSparks[0];
                Check(midpoint.Scale == 1920 && midpoint.CameraOffset(2512) == new Vector3(400, -100, -1000), "Summon sparkle must move along the perpendicular arc with signed fixed-point displacement.");
            }
        }
        Check(samples == 1 && meshes == 64 && random == (summon ? 23 : 0) && sparks == (summon ? 184 : 0), "Casting lost its frozen joint, mesh count, CRT consumption or spark lifetime.");

        Ff7BattleSecondaryState Advance()
        {
            return Ff7BattleSecondaryEffects.Advance(state, (actor, bone, local) =>
            {
                samples++;
                return Point(actor, bone, local);
            }, _ => throw new InvalidOperationException(), () =>
            {
                random++;
                return 0;
            });
        }
    }

    private static long Measure(Ff7BattleSecondaryState start, int count)
    {
        const int repeats = 512;
        for (int pass = 0; pass < 32; pass++)
        {
            RunPass();
        }
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int pass = 0; pass < repeats; pass++)
        {
            RunPass();
        }
        return (GC.GetAllocatedBytesForCurrentThread() - before) / repeats;

        void RunPass()
        {
            Ff7BattleSecondaryState state = start;
            for (int callback = 0; callback < count; callback++)
            {
                state = Ff7BattleSecondaryEffects.Advance(state, Point, _ => throw new InvalidOperationException(), () => 0);
            }
        }
    }

    private static Vector3 Point(int actor, int bone, Vector3 offset)
    {
        Check(actor == 1 && bone == 7 && offset == Vector3.Zero, "A battle cast sampled the wrong actor or attachment.");
        return new(1200, -500, 1800);
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
